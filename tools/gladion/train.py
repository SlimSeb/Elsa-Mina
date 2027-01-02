"""
Entry point: offline RL on human replays, and the measurements.

    python train.py offline --data data/human-v21 --size wide-medium --algo awbc
    python train.py offline-eval --ckpt checkpoints/v3/awbc-4m/offline.pt ../../src/ElsaMina.Battles/Models/GladionV1_22M \
        --data data/human-v21
    python train.py eval --ckpt checkpoints/v3/awbc-4m/offline.pt
    python train.py eval --ckpt checkpoints/v3/awbc-4m/offline.pt --vs-ckpt ../../src/ElsaMina.Battles/Models/GladionV1_22M
    python train.py eval --ckpt checkpoints/v3/awbc-4m/offline.pt --search --processes 4
    python train.py elo --ckpts a.pt b.pt --scripted heuristic maxpower random

`offline` and `offline-eval` read a human_data.py dataset (see offline.py). `eval` and `elo` play
games on one local Showdown server (see README), or --showdown-cmd starts it:
    node pokemon-showdown start --no-security
"""

from __future__ import annotations

import argparse
import json
import logging
import random
import subprocess
from pathlib import Path
from typing import Optional

import torch

import runtime
from checkpoint import load_checkpoint, save_checkpoint, seed_everything
from elo import fit_ratings, parse_anchors, round_robin_pairs
from encoder_v2 import model_encoder
from matches import SCRIPTED, MatchResult, evaluate, frozen_copy, make_kwargs
from model import (MOVE_POOLS, PRESETS, GladionTransformer, build_model, describe, pick_device, preset,
                   with_opp_heads)
from paired import TeamPairs, summarize
from players import InferenceBatcher, ModelPlayer
from runtime import ShowdownServer, peak_rss_mb
from setpriors import SetPriors

log = logging.getLogger("gladion")


def setup(args, run_dir: Optional[Path] = None) -> torch.device:
    runtime.setup_logging(run_dir / "train.log" if run_dir else None)
    torch.set_num_threads(max(1, runtime.usable_cpus() // 2))
    try:
        device = pick_device(args.device)
    except ValueError as e:
        raise SystemExit(f"--device: {e}")
    runtime.configure_cuda(device)
    return device


def load_policy(path):
    """A checkpoint, or a released model's folder (src/ElsaMina.Battles/Models/<name>: its
    gladion.onnx and encoder), as a policy that plays and evaluates like a model."""
    from offline import OnnxPolicy, is_onnx_folder
    return OnnxPolicy(path) if is_onnx_folder(path) else build_model(load_checkpoint(path))


def describe_policy(model) -> str:
    return model.describe() if hasattr(model, "session") else describe(model)


def server_for(args, run_dir: Optional[Path]) -> ShowdownServer:
    server = ShowdownServer(args.showdown_cmd, args.showdown_cwd, port=args.showdown_port,
                            log_path=(run_dir / "showdown.log") if run_dir else None)
    if not server.ensure_up():
        raise SystemExit("no Showdown server")
    return server


def eval_vs(model, infer_device, n: int, concurrency: int, opponent: str = "heuristic",
            no_tera_before: int = 0, pairs: Optional[TeamPairs] = None,
            search: Optional["SearchSetup"] = None, stall_timeout: float = 180.0,
            battle_seconds: float = 10.0) -> MatchResult:
    opp_cls = SCRIPTED[opponent]
    batcher = InferenceBatcher(frozen_copy(model, infer_device), infer_device,
                               max_batch=concurrency * 2)
    return evaluate(batcher, lambda: opp_cls(**make_kwargs(concurrency)), n, concurrency, stall_timeout,
                    no_tera_before=no_tera_before, pairs=pairs,
                    player=search.player(batcher, concurrency) if search else None, battle_seconds=battle_seconds)


def head_to_head(model, other, infer_device, n: int, concurrency: int, no_tera_before: int = 0,
                 pairs: Optional[TeamPairs] = None, search: Optional["SearchSetup"] = None,
                 vs_search: Optional["SearchSetup"] = None, stall_timeout: float = 180.0,
                 battle_seconds: float = 10.0) -> MatchResult:
    """Greedy `model` (with `search`: searching) vs greedy `other` (with `vs_search`:
    searching), `model`'s results."""
    batcher, other_batcher = (InferenceBatcher(frozen_copy(m, infer_device), infer_device,
                                               max_batch=concurrency * 2) for m in (model, other))
    if vs_search:
        make_other = lambda: vs_search.player(other_batcher, concurrency)
    else:
        make_other = lambda: ModelPlayer(other_batcher, **make_kwargs(concurrency))
    return evaluate(batcher, make_other, n, concurrency, stall_timeout, no_tera_before=no_tera_before, pairs=pairs,
                    player=search.player(batcher, concurrency) if search else None, battle_seconds=battle_seconds)


# The deep search's settings (`--search-engine mcts`, deep_search.py): option -> SearchConfig field
DEEP_SETTINGS = {"search_engine": "engine", "search_mcts_ms": "mcts_ms", "search_mcts_iterations": "mcts_iterations",
                 "search_mcts_determinizations": "mcts_determinizations", "search_mcts_threads": "mcts_threads",
                 "search_mcts_tera_penalty": "mcts_tera_penalty", "search_combine": "combine",
                 "search_deep_weight": "deep_weight", "search_tie_margin": "tie_margin"}
DEEP_SPEC = (*DEEP_SETTINGS, "search_mcts_binary", "search_mcts_workers")


def _getter(settings):
    return settings.get if isinstance(settings, dict) else lambda key: getattr(settings, key, None)


def with_deep(config, settings):
    """`config` with the deep search's settings of `settings` (args or a spec dict) that are set."""
    get = _getter(settings)
    for option, field in DEEP_SETTINGS.items():
        if get(option) is not None:
            setattr(config, field, get(option))
    return config


def search_config(settings, depth: int, deep: bool = True):
    """The SearchConfig of `--search-*` settings (args or an eval spec dict), `depth` deep; with
    `deep`, the deep search's settings too (else the one-turn search alone)."""
    from search import SearchConfig
    get = _getter(settings)
    config = SearchConfig(top_k=get("search_top_k"), min_prob=get("search_min_prob"),
                          determinizations=get("search_determinizations"), samples=get("search_samples"),
                          faint_reward=get("search_faint_reward"), depth=depth)
    return with_deep(config, settings) if deep else config


def engine_pool(config, settings):
    """The gladion-mcts processes of a deep search (None for the one-turn search alone)."""
    if config.engine != "mcts":
        return None
    from deep_search import ENGINE_BINARY, EnginePool
    get = _getter(settings)
    return EnginePool(get("search_mcts_binary") or ENGINE_BINARY, get("search_mcts_workers") or 1)


def searching_player(batcher, sims, engines, config, **kwargs):
    """A SearchPlayer, or a DeepSearchPlayer when `engines` are given."""
    if engines is None:
        from search import SearchPlayer
        return SearchPlayer(batcher, sims, config, **kwargs)
    from deep_search import DeepSearchPlayer
    return DeepSearchPlayer(batcher, sims, engines, config, **kwargs)


class SearchSetup:
    """`--search`: the --ckpt player searches one turn ahead (search.py), with `--search-engine
    mcts` the deep search too (deep_search.py); `--vs-search-depth`: the --vs-ckpt player too,
    with the one-turn search alone (`deep` False)."""

    def __init__(self, args, depth: Optional[int] = None, deep: bool = True):
        from search import SimPool
        self.config = search_config(args, args.search_depth if depth is None else depth, deep)
        self.sims = SimPool(args.showdown_cwd, args.search_workers)
        self.engines = engine_pool(self.config, args)
        self.players = []

    def player(self, batcher, concurrency: int):
        player = searching_player(batcher, self.sims, self.engines, self.config, **make_kwargs(concurrency))
        self.players.append(player)
        return player

    def describe(self) -> str:
        return "; ".join(p.stats.describe() for p in self.players)

    def close(self) -> None:
        self.sims.close()
        if self.engines is not None:
            self.engines.close()


def team_pairs(args, battles: int) -> Optional[TeamPairs]:
    """The team pairs of a paired evaluation (`battles` games, two per pair), or None
    for `--unpaired` or when the teams can't be generated (no Node or Showdown clone)."""
    if args.unpaired:
        return None
    seed = args.team_seed if args.team_seed is not None else (args.seed or 0)
    try:
        return TeamPairs.generate(max(1, battles // 2), seed, args.showdown_cwd)
    except (OSError, subprocess.CalledProcessError) as exc:
        log.warning("paired teams unavailable (%s): independent random battles instead", exc)
        return None


# --------------------------------------------------------------------------
# Offline RL on human replays (offline.py, data from human_data.py)
# --------------------------------------------------------------------------
def offline_model(args, data) -> GladionTransformer:
    """--init's model, or a new --size model reading the dataset's observation (its encoder
    flags and set priors), checked against the dataset's layout."""
    flags = {k: v for k, v in (data.meta.get("model_flags") or {}).items()}
    if args.init:
        model = build_model(load_checkpoint(args.init))
        if args.move_pool is not None and args.move_pool != model.cfg.move_pool:
            raise SystemExit(f"--move-pool {args.move_pool}: {args.init} pools its moves with "
                             f"{model.cfg.move_pool!r}, and --move-pool only shapes new models")
        if args.memory is not None and args.memory != model.cfg.memory:
            raise SystemExit(f"--memory {args.memory}: {args.init} has memory {model.cfg.memory}, and "
                             f"--memory only shapes new models")
        if args.opp_heads:
            model = with_opp_heads(model)
    else:
        cfg = preset(args.size, dropout=args.dropout, value_bins=args.value_bins,
                     move_tokens=args.move_tokens or None, typed_ffn=args.typed_ffn or None,
                     move_pool=args.move_pool, opp_heads=args.opp_heads or None,
                     memory=args.memory or None, **flags)
        model = GladionTransformer(cfg)
        if data.meta.get("set_priors"):
            model.priors = SetPriors.from_dict(data.meta["set_priors"])
    if model_encoder(model).layout != data.obs_layout:
        raise SystemExit(f"{args.data} holds observations of another encoder than the model's "
                         f"(dataset flags {flags}): rebuild it with human_data.py --encoder-from")
    theirs = data.meta.get("set_priors")
    if theirs and model.priors is not None and SetPriors.from_dict(theirs).sha256 != model.priors.sha256:
        log.warning("[offline] the dataset was encoded with other set priors than the model's: "
                    "the model takes the dataset's, those it now learns to read")
        model.priors = SetPriors.from_dict(theirs)
    return model


def opp_report(model, split, device):
    """The opponent heads' metrics on a split (offline.opp_metrics), or None when the model has no
    heads or the split no targets."""
    from offline import has_opp_heads, has_opp_targets, opp_metrics
    return opp_metrics(model, split, device) if has_opp_heads(model) and has_opp_targets(split) else None


def memory_mode_metrics(model, split, device, min_rating: int) -> dict:
    """A model with memory on a split with an empty cache at every decision, and with its cache
    emptied at one random decision per battle (offline.eval_batches); {} without memory."""
    from memory import memory_window
    from offline import offline_metrics
    if not memory_window(model):
        return {}
    return {mode: offline_metrics(model, split, device, min_rating, memory_mode=mode)
            for mode in ("empty", "reset")}


def cmd_offline(args) -> None:
    from offline import (ALGOS, HumanData, OfflineConfig, describe_metrics, describe_opp_metrics,
                         offline_metrics, offline_train)
    resumed = load_checkpoint(args.resume) if args.resume else None
    if resumed is not None and not (resumed.get("offline") or {}).get("config"):
        raise SystemExit(f"{args.resume} is not a checkpoint of train.py offline")
    out = Path(args.ckpt_dir or (Path(args.resume).parent if resumed else f"checkpoints/human-{args.algo}"))
    device = setup(args, Path("runs") / (args.run or out.name))
    seed_everything(args.seed or 0)
    data = HumanData(args.data)
    if resumed:
        # The run's own model and settings: the command line's training options are not used
        saved = resumed["offline"]
        if Path(saved["data"]).resolve() != Path(args.data).resolve():
            log.warning("[offline] %s was trained on %s, not %s", args.resume, saved["data"], args.data)
        model = build_model(resumed).to(device)
        cfg = OfflineConfig(**{k: v for k, v in saved["config"].items()
                               if k in OfflineConfig.__dataclass_fields__})
        if cfg.algo not in ALGOS:
            raise SystemExit(f"{args.resume} was trained with --algo {cfg.algo}, which is gone: "
                             f"start a new run with one of {', '.join(ALGOS)}")
    else:
        model = offline_model(args, data).to(device)
        cfg = OfflineConfig(algo=args.algo, weight=args.weight, beta=args.beta, max_weight=args.max_weight,
                            warmup_epochs=args.warmup_epochs, gamma=data.meta.get("gamma", 0.995),
                            lam=args.gae_lambda, vf_coef=args.vf_coef,
                            value_ce_norm=args.value_ce_norm == "log-bins", epochs=args.epochs,
                            minibatch=args.minibatch, lr=args.lr, lr_min_ratio=args.lr_min_ratio,
                            warmup_steps=args.warmup_steps, patience=args.patience,
                            min_rating=args.min_rating, train_min_rating=args.train_min_rating,
                            opp_coef=args.opp_coef if model.cfg.opp_heads else 0.0,
                            batch_by=args.batch_by or ("battle" if model.cfg.memory else "row"),
                            memory_trunc=args.memory_trunc, buffer_folders=args.buffer_folders,
                            train_battles=args.train_battles or 0, subset_seed=args.subset_seed)
    if cfg.train_battles:
        subset = data.restrict_train(cfg.train_battles, cfg.subset_seed)
        log.info("[offline] training on %d of %d battles: %d chunk folders drawn with seed %d",
                 subset["battles"], subset["of"], len(subset["folders"]), cfg.subset_seed)
    log.info("[offline] model: %s on %s; data %s: %s", describe(model), device, args.data,
             {k: len(v) for k, v in data.splits.items()})
    runtime.warn_slow_amp(args.amp, device)

    def save(path, m, optimizer, **extra):
        save_checkpoint(path, m, optimizer, **extra)

    result = offline_train(model, data, cfg, device, out, save, seed=args.seed or 0, log=log.info,
                           resume={**resumed["offline"], "opt": resumed.get("opt")} if resumed else None,
                           amp=args.amp)
    best = build_model(load_checkpoint(out / "offline.pt")).to(device)
    metrics = offline_metrics(best, data["test"], device, args.min_rating)
    log.info("[offline] test battles, best epoch (%d):\n%s", result["best_epoch"], describe_metrics(metrics))
    opp = opp_report(best, data["test"], device)
    if opp is not None:
        metrics["opp"] = opp
        log.info("[offline] opponent heads, test battles:\n%s", describe_opp_metrics(opp))
    modes = memory_mode_metrics(best, data["test"], device, args.min_rating)
    if modes:
        metrics["memory_modes"] = modes
        for mode, m in modes.items():
            log.info("[offline] test battles, memory %s:\n%s", mode, describe_metrics(m))
    (out / "offline_metrics.json").write_text(json.dumps({**result, "test": metrics, "args": {
        k: v for k, v in vars(args).items() if k != "fn"}}, indent=1, default=str))
    log.info("[offline] wrote %s; peak RSS %.0f MB", out / "offline_metrics.json", peak_rss_mb() or -1)


def cmd_offline_eval(args) -> None:
    from offline import (HumanData, bootstrap_contrast, describe_contrast, describe_metrics, describe_opp_metrics,
                         metrics_of, predict)
    from encoder_v2 import model_encoder as encoder_of
    if args.contrast is not None and len(args.contrast) != len(args.ckpt):
        raise SystemExit(f"--contrast needs one weight per --ckpt ({len(args.ckpt)})")
    device = setup(args)
    data = HumanData(args.data)
    results, preds = {}, {}
    from offline import OnnxPolicy, is_onnx_folder
    for path in args.ckpt:
        model = OnnxPolicy(path, threads=4) if is_onnx_folder(path) else load_policy(path)
        on = torch.device("cpu") if hasattr(model, "session") else device
        model = model.to(on)
        if encoder_of(model).layout != data.obs_layout:
            print(f"{path}: reads another observation than {args.data}: skipped")
            continue
        p = predict(model, data[args.split], on)
        if args.paired or args.contrast is not None:
            preds[str(path)] = p
        metrics = metrics_of(p, args.min_rating)
        results[str(path)] = metrics
        print(f"{path} ({describe_policy(model)}), {args.split} battles:\n{describe_metrics(metrics)}")
        opp = opp_report(model, data[args.split], on)
        if opp is not None:
            metrics["opp"] = opp
            print(describe_opp_metrics(opp))
        modes = memory_mode_metrics(model, data[args.split], on, args.min_rating)
        if modes:
            metrics["memory_modes"] = modes
            for mode, m in modes.items():
                print(f"  memory {mode}:\n{describe_metrics(m)}")
    comparisons = []
    if (args.paired or args.contrast is not None) and len(preds) < len(args.ckpt):
        raise SystemExit("--paired and --contrast need every --ckpt measured on this dataset")
    names = [str(path) for path in args.ckpt]
    if args.contrast is not None:
        comparisons.append((names, args.contrast))
    elif args.paired:
        comparisons += [([names[0], name], [-1.0, 1.0]) for name in names[1:]]
    for members, weights in comparisons:
        c = bootstrap_contrast([preds[n] for n in members], weights, args.min_rating, n_boot=args.boot)
        c["models"] = members
        results.setdefault("contrasts", []).append(c)
        print(f"{args.split} battles, compared:\n{describe_contrast(c, members)}")
    if args.out:
        Path(args.out).parent.mkdir(parents=True, exist_ok=True)
        Path(args.out).write_text(json.dumps(results, indent=1))
        print(f"wrote {args.out}")


# --------------------------------------------------------------------------
# Games: eval and elo
# --------------------------------------------------------------------------
EVAL_SPEC = ("ckpt", "vs_ckpt", "opponent", "infer_device", "concurrency", "no_tera_before",
             "stall_timeout", "search", "search_top_k", "search_min_prob", "search_determinizations",
             "search_samples", "search_workers", "search_faint_reward", "search_depth", "vs_search_depth",
             "showdown_cwd", "battle_seconds", *DEEP_SPEC)


def _eval_worker(spec: dict) -> dict:
    """One process of `eval --processes`: its share of the team pairs."""
    import random as _random
    from poke_env import AccountConfiguration
    from matches import run_match
    logging.basicConfig(level=logging.WARNING)
    torch.set_num_threads(1)
    infer = torch.device(spec["infer_device"] or "cpu")
    tag = f"{spec['tag']}{spec['worker']}"
    account = lambda side: AccountConfiguration(f"Ev{tag}{side}", None)
    kwargs = lambda side: dict(account_configuration=account(side), **make_kwargs(spec["concurrency"]))
    model = load_policy(spec["ckpt"])
    batcher = InferenceBatcher(frozen_copy(model, infer), infer, max_batch=spec["concurrency"] * 2)
    pools, searchers = [], []

    def searching(searcher_batcher, depth: int, side: str, deep: bool = True):
        from search import SimPool
        config = search_config(spec, depth, deep)
        sims, engines = SimPool(spec["showdown_cwd"], spec["search_workers"]), engine_pool(config, spec)
        pools.extend(pool for pool in (sims, engines) if pool is not None)
        searchers.append(searching_player(searcher_batcher, sims, engines, config, **kwargs(side)))
        searchers[-1]._seed = iter(range(_random.randrange(1 << 20), 1 << 30))
        return searchers[-1]

    if spec["search"]:
        player = searching(batcher, spec["search_depth"], "A")
    else:
        player = ModelPlayer(batcher, no_tera_before=spec["no_tera_before"], **kwargs("A"))
    if spec["vs_ckpt"]:
        other = load_policy(spec["vs_ckpt"])
        other_batcher = InferenceBatcher(frozen_copy(other, infer), infer, max_batch=spec["concurrency"] * 2)
        if spec["vs_search_depth"]:
            opponent = searching(other_batcher, spec["vs_search_depth"], "B", deep=False)
        else:
            opponent = ModelPlayer(other_batcher, **kwargs("B"))
    else:
        opponent = SCRIPTED[spec["opponent"]](**kwargs("B"))
    result = run_match(player, opponent, 0, spec["stall_timeout"], None,
                       TeamPairs(spec["first"], spec["second"]), "evaluation", spec["battle_seconds"])
    for pool in pools:
        pool.close()
    return {"scores": result.paired.scores, "games": result.games, "ties": result.ties,
            "misplaced": result.paired.misplaced,
            "search": " | ".join(p.stats.describe() for p in searchers)}


def eval_in_processes(args, pairs: TeamPairs) -> None:
    """`eval --processes P`: P processes play a share of the team pairs each, on the same
    server; the pair scores are pooled."""
    import multiprocessing
    from concurrent.futures import ProcessPoolExecutor
    n, workers = len(pairs), args.processes
    spec = {k: getattr(args, k) for k in EVAL_SPEC}
    spec["tag"] = random.randrange(1000, 10000)
    bounds = [(n * i // workers, n * (i + 1) // workers) for i in range(workers)]
    with ProcessPoolExecutor(workers, mp_context=multiprocessing.get_context("spawn")) as pool:
        outs = list(pool.map(_eval_worker, [
            {**spec, "worker": i, "first": pairs.first[a:b], "second": pairs.second[a:b]}
            for i, (a, b) in enumerate(bounds)]))
    result = summarize([s for o in outs for s in o["scores"]], sum(o["games"] for o in outs),
                       sum(o["ties"] for o in outs), sum(o["misplaced"] for o in outs))
    label = vs_label(args) if args.vs_ckpt else args.opponent
    print(f"win rate{with_search(args)} vs {label}: {result.describe()} ({workers} processes)")
    for o in outs:
        if o["search"]:
            print(f"search: {o['search']}")


def cmd_eval(args) -> None:
    setup(args)
    if args.processes > 1:
        server = server_for(args, None)
        pairs = team_pairs(args, args.battles)
        if pairs is None:
            raise SystemExit("--processes plays paired teams: they could not be generated")
        eval_in_processes(args, pairs)
        server.stop()
        return
    infer = torch.device(args.infer_device or "cpu")
    model = load_policy(args.ckpt)
    log.info("%s: %s", args.ckpt, describe_policy(model))
    server = server_for(args, None)
    pairs = team_pairs(args, args.battles)
    search = SearchSetup(args) if args.search else None
    vs_search = SearchSetup(args, args.vs_search_depth, deep=False) if args.vs_ckpt and args.vs_search_depth else None
    if args.vs_ckpt:
        other = load_policy(args.vs_ckpt)
        log.info("%s: %s", args.vs_ckpt, describe_policy(other))
        result = head_to_head(model, other, infer, args.battles, args.concurrency,
                              args.no_tera_before, pairs, search, vs_search, args.stall_timeout, args.battle_seconds)
        label = vs_label(args)
    else:
        result = eval_vs(model, infer, args.battles, args.concurrency, args.opponent,
                         args.no_tera_before, pairs, search, args.stall_timeout, args.battle_seconds)
        label = args.opponent
    server.stop()
    restricted = f" (no tera before turn {args.no_tera_before})" if args.no_tera_before else ""
    print(f"win rate{with_search(args)}{restricted} vs {label}: {result.describe()}")
    for setup_ in (search, vs_search):
        if setup_:
            print(f"search: {setup_.describe()}")
            setup_.close()


def with_search(args) -> str:
    if not args.search:
        return ""
    text = " with search" + (f" (depth {args.search_depth})" if args.search_depth > 1 else "")
    if args.search_engine == "mcts":
        budget = (f"{args.search_mcts_iterations} iterations" if args.search_mcts_iterations
                  else f"{args.search_mcts_ms} ms")
        combine = (f"tiebreak {args.search_tie_margin}" if args.search_combine == "tiebreak"
                   else f"blend w={args.search_deep_weight}")
        text += f" + deep ({args.search_mcts_determinizations} x {budget}, {combine})"
    return text


def vs_label(args) -> str:
    if args.vs_search_depth:
        return f"{args.vs_ckpt} (searching, depth {args.vs_search_depth})"
    return f"{args.vs_ckpt} (greedy)"


def _matchup_worker(spec: dict) -> dict:
    """One match of `elo`: two players ("ckpt", path) or ("scripted", name), on the
    match's team pairs, in this process or one of `--processes`."""
    from poke_env import AccountConfiguration
    from matches import run_match
    torch.set_num_threads(1)
    infer = torch.device(spec["infer_device"] or "cpu")

    sims = []

    def player(kind: str, what: str, side: str):
        kwargs = dict(account_configuration=AccountConfiguration(f"Elo{spec['tag']}{spec['index']}{side}", None),
                      **make_kwargs(spec["concurrency"]))
        if kind == "scripted":
            return SCRIPTED[what](**kwargs)
        model = load_policy(what)
        batcher = InferenceBatcher(frozen_copy(model, infer), infer, max_batch=spec["concurrency"] * 2)
        if kind == "search":
            from search import SearchConfig, SimPool
            config = with_deep(SearchConfig(faint_reward=spec["search_faint_reward"]), spec)
            pool, engines = SimPool(spec["showdown_cwd"], spec["search_workers"]), engine_pool(config, spec)
            sims.extend(p for p in (pool, engines) if p is not None)
            return searching_player(batcher, pool, engines, config, **kwargs)
        return ModelPlayer(batcher, **kwargs)

    pairs = TeamPairs(spec["first"], spec["second"]) if spec["first"] else None
    result = run_match(player(*spec["a"], "A"), player(*spec["b"], "B"), spec["battles"],
                       spec["stall_timeout"], None, pairs, "match", spec["battle_seconds"])
    for pool in sims:
        pool.close()
    return {"score": result.score, "games": result.games, "ties": result.ties,
            "describe": result.describe()}


def cmd_elo(args) -> None:
    """Round-robin between checkpoints and scripted players, rated by maximum
    likelihood with the scripted players as anchors."""
    setup(args)
    players = {}
    for path in args.ckpts:
        name = Path(path).stem if sum(Path(p).stem == Path(path).stem for p in args.ckpts) == 1 \
            else str(path)
        name = Path(path).name if Path(path).is_dir() else name   # a released model's folder
        log.info("%s: %s", name, describe_policy(load_policy(path)))
        players[name] = ("ckpt", path)
    suffix = "+deep" if args.search_engine == "mcts" else "+search"
    for path in args.search_ckpts:
        players[f"{Path(path).stem}{suffix}"] = ("search", path)
    for name in args.scripted:
        players[name] = ("scripted", name)
    anchors = {k: v for k, v in parse_anchors(args.anchors).items() if k in players}
    server = server_for(args, None)
    pairs = team_pairs(args, args.battles)   # every match plays the same team pairs
    matchups = round_robin_pairs(players)
    tag = random.randrange(1000, 10000)
    specs = [{"a": players[a], "b": players[b], "index": i, "tag": tag, "battles": args.battles,
              "infer_device": args.infer_device,
              "concurrency": args.concurrency, "stall_timeout": args.stall_timeout,
              "battle_seconds": args.battle_seconds,
              "showdown_cwd": args.showdown_cwd, "search_workers": args.search_workers,
              "search_faint_reward": args.search_faint_reward, **{k: getattr(args, k) for k in DEEP_SPEC},
              "first": pairs.first if pairs else None, "second": pairs.second if pairs else None}
             for i, (a, b) in enumerate(matchups)]
    if args.processes > 1:
        import multiprocessing
        from concurrent.futures import ProcessPoolExecutor
        pool = ProcessPoolExecutor(args.processes, mp_context=multiprocessing.get_context("spawn"))
        outcomes = pool.map(_matchup_worker, specs)
    else:
        pool, outcomes = None, map(_matchup_worker, specs)
    results = {}
    for (a, b), out in zip(matchups, outcomes):   # in order, as they finish
        results[(a, b)] = (out["score"], out["games"])
        print(f"{a} vs {b}: {out['describe']}", flush=True)
    if pool is not None:
        pool.shutdown()
    server.stop()
    ratings = fit_ratings(results, anchors)
    print(f"\nratings (anchors {anchors or 'none: centred on 0'}):")
    for name, r in sorted(ratings.items(), key=lambda kv: -kv[1]):
        print(f"  {name:30s} {r:7.1f}{'  (anchor)' if name in anchors else ''}")
    if args.out:
        Path(args.out).write_text(json.dumps({
            "anchors": anchors, "ratings": ratings,
            "results": [{"a": a, "b": b, "score_a": s, "games": n} for (a, b), (s, n)
                        in results.items()]}, indent=1))
        print(f"wrote {args.out}")


def build_parser() -> argparse.ArgumentParser:
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)

    def common(p):
        p.add_argument("--device", default="auto",
                       help="training / inference device: auto (the GPU if PyTorch sees one, else the "
                            "CPU), cuda, cuda:N or cpu")
        p.add_argument("--seed", type=int, default=None)

    def games(p):
        """The options of the commands that play games (eval, elo)."""
        p.add_argument("--infer-device", default=None,
                       help="inference device of the players, in every --processes worker (default cpu)")
        p.add_argument("--concurrency", type=int, default=32, help="concurrent battles per seat pair")
        p.add_argument("--stall-timeout", type=float, default=180.0,
                       help="end a match if no battle finishes for this long (s)")
        p.add_argument("--battle-seconds", type=float, default=10.0,
                       help="end a match after this many seconds per battle it plays (at least 10 minutes); "
                            "the deep search needs about 120 / --search-mcts-workers")
        p.add_argument("--showdown-cmd", default=None,
                       help='(re)start the server when it is down, e.g. '
                            '"node pokemon-showdown start --no-security"')
        p.add_argument("--showdown-cwd", default="pokemon-showdown")
        p.add_argument("--showdown-port", type=int, default=8000)
        p.add_argument("--unpaired", action="store_true",
                       help="independent random battles instead of paired teams "
                            "(each team pair played twice, swapped; see paired.py)")
        p.add_argument("--team-seed", type=int, default=None,
                       help="seed of the paired teams (default --seed, else 0)")

    def deep(p):
        """The deep search's options (deep_search.py), for the players that search (eval --search,
        elo --search-ckpts)."""
        p.add_argument("--search-engine", default="showdown", choices=["showdown", "mcts"],
                       help="mcts: add poke-engine's MCTS to the one-turn search (deep_search.py; "
                            "--vs-ckpt keeps the one-turn search alone)")
        p.add_argument("--search-mcts-ms", type=int, default=500, help="MCTS time per determinization (ms)")
        p.add_argument("--search-mcts-iterations", type=int, default=0,
                       help="> 0: MCTS iterations per determinization instead of --search-mcts-ms")
        p.add_argument("--search-mcts-determinizations", type=int, default=4,
                       help="guesses of the opponent's sets MCTS searches (the first ones are the "
                            "one-turn search's)")
        p.add_argument("--search-mcts-threads", type=int, default=1,
                       help="determinizations searched at once (the bot's host has one core)")
        p.add_argument("--search-mcts-workers", type=int, default=1, help="gladion-mcts processes per player")
        p.add_argument("--search-mcts-binary", default=None,
                       help="gladion-mcts (default tools/gladion/mcts/target/release/gladion-mcts)")
        p.add_argument("--search-mcts-tera-penalty", type=float, default=0.0,
                       help="evaluation points a side loses once it terastallized (poke-engine's own: 75)")
        p.add_argument("--search-combine", default="tiebreak", choices=["tiebreak", "blend"],
                       help="tiebreak: MCTS decides, the one-turn score breaks ties; blend: a weighted sum")
        p.add_argument("--search-deep-weight", type=float, default=0.5, help="blend: the deep score's weight")
        p.add_argument("--search-tie-margin", type=float, default=0.02,
                       help="tiebreak: deep scores (on the value's [-1, 1] scale) this close are tied")

    p = sub.add_parser("offline", help="offline RL on human replays (human_data.py): bc or "
                                        "advantage-weighted bc")
    common(p)
    p.add_argument("--data", required=True, help="a human_data.py dataset (train/, val/, test/)")
    p.add_argument("--init", default=None, help="start from this checkpoint (else a new --size model "
                                                "reading the dataset's observation)")
    p.add_argument("--resume", default=None,
                   help="continue a stopped run after its last finished epoch, with its own model and "
                        "settings (its offline_last.pt; --ckpt-dir defaults to its folder)")
    p.add_argument("--ckpt-dir", default=None, help="default checkpoints/human-<algo>")
    p.add_argument("--size", default="wide-medium", choices=list(PRESETS))
    p.add_argument("--dropout", type=float, default=None)
    p.add_argument("--value-bins", type=int, default=None)
    p.add_argument("--move-tokens", action="store_true",
                   help="one token per (Pokémon, move slot); the move head reads our active's move "
                        "tokens after the transformer")
    p.add_argument("--typed-ffn", action="store_true",
                   help="one feed-forward block per token type in every layer")
    p.add_argument("--move-pool", default=None, choices=list(MOVE_POOLS),
                   help="how a new model's Pokémon tokens read their known moves: concat (in slot "
                        "order, Gladion v1's; the default) or meanmax (their mean and max, whatever the order). "
                        "With --init, only the checkpoint's own")
    p.add_argument("--opp-heads", action="store_true",
                   help="training-only heads predicting the opponent's choice and real sets (a new "
                        "model, or added to --init's); the dataset needs human_data.py's opponent targets")
    p.add_argument("--opp-coef", type=float, default=0.5,
                   help="x the opponent heads' loss, for a model that has them (0: not trained)")
    p.add_argument("--memory", type=int, default=None,
                   help="Gladion v1.2: a new model attends to the field token of the battle's last N "
                        "decisions (memory.py; default 0, none). With --init, only the checkpoint's own")
    p.add_argument("--memory-trunc", type=float, default=0.25,
                   help="memory: the share of battles cut at a random decision, from which they only "
                        "see what came after (as after a restart)")
    p.add_argument("--batch-by", default=None, choices=["row", "battle"],
                   help="row: shuffled rows (the default without memory); battle: minibatches of whole "
                        "battles of about --minibatch rows (the default and the only choice with memory)")
    p.add_argument("--buffer-folders", type=int, default=4,
                   help="--batch-by battle: chunk folders shuffled together")
    p.add_argument("--train-battles", type=int, default=None,
                   help="train on about this many battles: whole chunk folders drawn with --subset-seed "
                        "(validation and test stay whole)")
    p.add_argument("--subset-seed", type=int, default=0)
    p.add_argument("--run", default=None, help="name under runs/ (train.log; default the ckpt dir's)")
    p.add_argument("--algo", default="bc", choices=["bc", "awbc"],
                   help="bc: imitate the human choices; awbc: weight them by w(A), A by GAE with the "
                        "value head")
    p.add_argument("--weight", default="exp", choices=["exp", "binary"],
                   help="awbc: min(exp(A / std / beta), --max-weight), or 1[A > 0]")
    p.add_argument("--beta", type=float, default=1.0)
    p.add_argument("--max-weight", type=float, default=20.0)
    p.add_argument("--warmup-epochs", type=int, default=1,
                   help="awbc: plain BC epochs first, while the critic learns")
    p.add_argument("--gae-lambda", type=float, default=0.95)
    p.add_argument("--vf-coef", type=float, default=0.5)
    p.add_argument("--value-ce-norm", default="log-bins", choices=["log-bins", "none"],
                   help="divide the two-hot value cross-entropy by log(bins) (~1 at init, like the "
                        "scalar head's MSE); none = the raw cross-entropy")
    p.add_argument("--epochs", type=int, default=10)
    p.add_argument("--minibatch", type=int, default=512)
    p.add_argument("--amp", default="off", choices=["off", "bf16"],
                   help="bf16: the training forward passes in bfloat16 autocast (NVIDIA Ampere or "
                        "newer); losses, weights and validation stay float32. Also applies to --resume")
    p.add_argument("--lr", type=float, default=3e-4, help="peak LR (cosine to --lr-min-ratio)")
    p.add_argument("--lr-min-ratio", type=float, default=0.1)
    p.add_argument("--warmup-steps", type=int, default=200)
    p.add_argument("--patience", type=int, default=2,
                   help="stop after this many epochs without a better validation NLL")
    p.add_argument("--min-rating", type=int, default=1700, help="the metrics' strong players")
    p.add_argument("--train-min-rating", type=int, default=0,
                   help="train the actor on the choices of players rated this or more only")
    p.set_defaults(fn=cmd_offline)

    p = sub.add_parser("offline-eval", help="top-1 / NLL of human choices and value AUC, "
                                             "calibration on a human_data.py split")
    common(p)
    p.add_argument("--ckpt", nargs="+", required=True,
                   help="checkpoints or released model folders (src/ElsaMina.Battles/Models/...)")
    p.add_argument("--data", required=True)
    p.add_argument("--split", default="test", choices=["train", "val", "test"])
    p.add_argument("--min-rating", type=int, default=1700)
    p.add_argument("--out", default=None, help="write the metrics to this JSON file")
    p.add_argument("--paired", action="store_true",
                   help="also compare each --ckpt with the first on the same battles: the differences in top-1, "
                        "NLL and value AUC with 95%% intervals from resampling whole battles")
    p.add_argument("--contrast", type=float, nargs="+", default=None,
                   help="instead, one weighted sum of the models, a weight per --ckpt (e.g. -0.5 -0.5 0.5 0.5: "
                        "the mean of the last two minus the mean of the first two), with its 95%% interval")
    p.add_argument("--boot", type=int, default=1000, help="--paired / --contrast: bootstrap resamples")
    p.set_defaults(fn=cmd_offline_eval)

    p = sub.add_parser("eval", help="greedy win rate on paired teams (with a 95%% interval)")
    common(p)
    games(p)
    p.add_argument("--ckpt", required=True, help="a checkpoint or a released model folder")
    p.add_argument("--battles", type=int, default=1000)
    p.add_argument("--opponent", default="heuristic", choices=["heuristic", "random", "maxpower"])
    p.add_argument("--vs-ckpt", default=None,
                   help="play another checkpoint or released model folder instead (both greedy)")
    p.add_argument("--processes", type=int, default=1,
                   help="play the team pairs in this many processes (each one CPU core's worth "
                        "of poke-env and inference) and pool their results")
    p.add_argument("--search", action="store_true",
                   help="--ckpt searches one turn ahead on Showdown's simulator (search.py)")
    p.add_argument("--search-top-k", type=int, default=3, help="our candidate actions per search")
    p.add_argument("--search-min-prob", type=float, default=0.0,
                   help="...that the policy gives at least this probability (the first one always)")
    p.add_argument("--search-determinizations", type=int, default=2,
                   help="guesses of the opponent's sets per search")
    p.add_argument("--search-samples", type=int, default=1,
                   help="simulated turns per pair of actions and guess")
    p.add_argument("--search-workers", type=int, default=2, help="Node simulator processes")
    p.add_argument("--search-faint-reward", type=float, default=0.1,
                   help="the faint reward of the returns the model's value learned, added to each "
                        "simulated turn's value")
    p.add_argument("--search-depth", type=int, default=1, choices=[1, 2],
                   help="2: one more decision after the opponent's likeliest replies (search.py)")
    p.add_argument("--vs-search-depth", type=int, default=0, choices=[0, 1, 2],
                   help="--vs-ckpt searches too, this deep, with the other --search-* settings "
                        "(0: it plays its model alone), e.g. depth 2 vs depth 1")
    p.add_argument("--no-tera-before", type=int, default=0,
                   help="--ckpt never terastallizes before this turn (poke-env battle.turn); "
                        "with --vs-ckpt the same checkpoint, measures early tera")
    deep(p)
    p.set_defaults(fn=cmd_eval)

    p = sub.add_parser("elo", help="round-robin between checkpoints and scripted players")
    common(p)
    games(p)
    p.add_argument("--ckpts", nargs="*", default=[])
    p.add_argument("--scripted", nargs="*", default=["heuristic", "maxpower", "random"],
                   choices=list(SCRIPTED))
    p.add_argument("--battles", type=int, default=200, help="battles per pair")
    p.add_argument("--anchors", default=None,
                   help="fixed ratings, e.g. random=0 (default: elo.ANCHORS, for the scripted "
                        "players taking part)")
    p.add_argument("--out", default=None, help="write the results and ratings to this JSON file")
    p.add_argument("--processes", type=int, default=1,
                   help="play this many matches at once, one process each")
    p.add_argument("--search-ckpts", nargs="*", default=[],
                   help="checkpoints that also play with search (search.py), as <name>+search "
                        "(with --search-engine mcts the deep search, as <name>+deep)")
    p.add_argument("--search-workers", type=int, default=2, help="Node simulator processes per search player")
    p.add_argument("--search-faint-reward", type=float, default=0.1,
                   help="the faint reward of the returns the searching models' value learned")
    deep(p)
    p.set_defaults(fn=cmd_elo)
    return ap


def main() -> None:
    args = build_parser().parse_args()
    args.fn(args)


if __name__ == "__main__":
    main()
