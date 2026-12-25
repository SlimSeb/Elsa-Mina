import random

import numpy as np
import pytest
from baseline import TeamBuilder, fits_item
from counts import Counts, UsagePrior, team_weights
from evaluate import Scores, ask, bootstrap, measure, previous_month, without_bans
from generate import SpreadFinder, TeamGenerator, check_partial, log_softmax, parse_team
from helpers import make_dex, make_team
from predictors import ModelPredictor, Question, counter_predictor, prepare, rank_of
from splits import month_of
from stats import Usage
from test_baseline import entry
from test_tokens import SIX
from tokens import ABILITY, FIRST_MOVE, ITEM, MASK, MOVE, SPECIES, Legality, Vocab

EVERY_MOVE = ["shadowball", "trick", "recover", "makeitrain"]
TEAMS = [make_team(*SIX, item="leftovers", ability="goodasgold", tera="steel", moves=EVERY_MOVE),
         make_team("Kingambit", "Keldeo", "Porygon2", "Urshifu", "Great Tusk", "Zapdos", item="airballoon", tera="ghost",
                   ability="defiant", moves=["knockoff", "swordsdance", "surf"])]


@pytest.fixture
def dex():
    return make_dex()


@pytest.fixture
def vocab():
    return Vocab.build(TEAMS, min_count=1)


def flat(vocab):
    return lambda tokens, months, ratings: np.zeros((len(tokens), 48, vocab.size), np.float32)


def usage_of(dex, **entries):
    return Usage({"data": {"Gholdengo": entry(0.3, **entries), "Great Tusk": entry(0.1)}}, dex, "2026-11")


@pytest.mark.parametrize("per_step", [1, 4])
def test_teams_are_complete_and_follow_the_rules(dex, vocab, per_step):
    dex.species["keldeo"]["banned"] = True
    core = [{"species": "Gholdengo", "item": "leftovers", "ability": None, "tera": None, "moves": ["trick"]}]
    teams = TeamGenerator(flat(vocab), vocab, Legality(vocab, dex)).fill([core] * 20, np.random.default_rng(0),
                                                                          per_step=per_step)
    for team in teams:
        species = [slot["species"] for slot in team.slots]
        assert len(set(species)) == 6 and "Keldeo" not in species and species[0] == "Gholdengo"
        assert team.slots[0]["item"] == "leftovers" and "trick" in team.slots[0]["moves"]
        for slot in team.slots:
            assert len(slot["moves"]) == (0 if slot["species"] == "Ditto" else 4)   # Transform is not in the vocabulary
        assert team.log_likelihood < team.species_log_likelihood < 0
    assert len({tuple(slot["species"] for slot in team.slots) for team in teams}) > 10


def test_abilities_are_hidden_as_in_training(dex):
    vocab = Vocab.build(TEAMS, min_count=1)
    seen, network = [], flat(vocab)

    def spy(tokens, months, ratings):
        seen.append(tokens.reshape(-1, 6, 8)[:, :, ABILITY].copy())
        return network(tokens, months, ratings)

    slot = {"species": "Gholdengo", "item": None, "ability": "goodasgold", "tera": None, "moves": []}
    TeamGenerator(spy, vocab, Legality(vocab, dex)).fill([[slot]], np.random.default_rng(0))
    for abilities in seen:
        assert abilities[0, 0] == vocab.id(ABILITY, "goodasgold") and (abilities[0, 1:] == MASK).all()


def test_moves_and_items_never_clash(dex):
    vocab = Vocab.build([make_team(*SIX, item="choiceband", tera="steel", ability="goodasgold", moves=["trick", "recover", "knockoff", "rapidspin"]),
                         make_team("Zapdos", item="leftovers", moves=["surf", "poltergeist", "headlongrush", "swordsdance"])], 1)
    generator = TeamGenerator(flat(vocab), vocab, Legality(vocab, dex))
    slot = {"species": "Gholdengo", "item": None, "ability": None, "tera": None, "moves": []}
    for core in ({**slot, "item": "choiceband"}, {**slot, "moves": ["recover"]}):
        for team in generator.fill([[core]] * 20, np.random.default_rng(0)):
            built = team.slots[0]
            assert all(fits_item(dex, move, built["item"]) for move in built["moves"])
    assert {team.slots[0]["item"] for team in generator.fill([[{**slot, "moves": ["recover"]}]] * 5, np.random.default_rng(0))} == {"leftovers"}


def test_log_likelihood_of_a_uniform_model(dex, vocab):
    complete = [{**slot, "item": "leftovers", "ability": "x", "tera": "steel", "moves": EVERY_MOVE} for slot in TEAMS[0]["team"]]
    complete[0] = {**complete[0], "item": None}
    team, = TeamGenerator(flat(vocab), vocab, Legality(vocab, dex)).fill([complete], np.random.default_rng(0))
    assert team.log_likelihood == pytest.approx(-np.log(len(vocab.values["item"])))
    assert team.species_log_likelihood == 0


def test_seed_repeats_and_temperature_zero_takes_the_best(dex, vocab):
    generator = TeamGenerator(flat(vocab), vocab, Legality(vocab, dex))
    draw = lambda seed, **options: [team.slots for team in generator.fill([[]] * 3, np.random.default_rng(seed), **options)]
    assert draw(1) == draw(1) != draw(2)
    assert draw(1, temperature=0.0) == draw(2, temperature=0.0)


def test_a_species_never_trained_on_still_gets_a_set(dex, vocab):
    core = [{"species": "Urshifu-Rapid-Strike", "item": None, "ability": None, "tera": None, "moves": []}]
    team, = TeamGenerator(flat(vocab), vocab, Legality(vocab, dex)).fill([core], np.random.default_rng(0), month="2031-05")
    assert len(team.slots[0]["moves"]) == 4 and team.slots[0]["item"]


def test_abilities_come_from_usage_not_from_what_battles_announce(dex, vocab):
    chaos = {"Kingambit": {**entry(0.3), "Abilities": {"supremeoverlord": 1000.0, "defiant": 0.1}}}
    finder = SpreadFinder(TeamBuilder(Usage({"data": chaos}, dex), {}, dex))
    core = [{"species": "Kingambit", "item": None, "ability": None, "tera": None, "moves": []}]
    team, = TeamGenerator(flat(vocab), vocab, Legality(vocab, dex)).fill([core], np.random.default_rng(0))
    assert team.slots[0]["ability"] is None
    drawn = [finder.finish(team.slots[0], random.Random(seed))["ability"] for seed in range(30)]
    assert drawn.count("Supreme Overlord") > 25
    assert finder.finish({**team.slots[0], "ability": "defiant"}, random.Random(0))["ability"] == "Defiant"


def test_log_softmax_with_nothing_allowed():
    result = log_softmax(np.array([[0.0, 0.0, -np.inf], [-np.inf] * 3]))
    assert result[0][:2] == pytest.approx(np.log([0.5, 0.5])) and (result[1] == -np.inf).all()


def test_usage_prior_raises_what_battles_hide(dex, vocab):
    counts = Counts.of([make_team("Gholdengo", item="airballoon")] * 90 + [make_team("Gholdengo", item="leftovers")] * 10)
    prior = UsagePrior(vocab, counts, usage_of(dex, items={"airballoon": 100.0, "leftovers": 900.0}))
    items = dict(zip(vocab.values["item"], prior.details("Gholdengo")[ITEM]))
    assert items["leftovers"] > 1 and items["airballoon"] < -1
    assert not prior.details("Ditto")[ITEM].any()       # not in the usage: left alone
    index = vocab.values["species"].index
    assert prior.species[index("Great Tusk")] > 0 > prior.species[index("Gholdengo")]     # 0% then 10%, 100% then 30%


def test_repeated_teams_count_less():
    assert team_weights([TEAMS[0]] * 4 + [TEAMS[1]]) == pytest.approx([0.5] * 4 + [1.0])


def test_counter_uses_the_known_moves():
    teams = [make_team("Gholdengo", item="leftovers", moves=["recover"])] * 6 + [
        make_team("Gholdengo", item="choicescarf", moves=["trick"])] * 4
    counts = Counts.of(teams)
    best = lambda moves: max(scores := counts.scores("Gholdengo", ITEM, moves), key=scores.get)
    assert (best([]), best(["trick"])) == ("leftovers", "choicescarf")
    assert "trick" not in counts.scores("Gholdengo", MOVE, ["trick"])
    assert counts.scores("Never seen", ITEM)


def test_shares_round_trip():
    counts = Counts.from_shares(Counts.of(TEAMS).shares())
    assert counts.values[ITEM]["Gholdengo"] == {"leftovers": 1} and counts.overall[ITEM]["airballoon"] == 1


def test_spread_of_the_closest_analysis(dex):
    analyses = {"Scarf": {"moves": ["Trick", "Shadow Ball", "Make It Rain", "Recover"], "item": "Choice Scarf",
                          "nature": "Timid", "evs": {"spa": 252, "spe": 252}},
                "Bulky": {"moves": ["Trick", "Shadow Ball", "Make It Rain", "Recover"], "item": "Leftovers",
                          "nature": "Timid", "evs": {"hp": 252, "def": 252}}}
    finder = SpreadFinder(TeamBuilder(usage_of(dex), {"Gholdengo": analyses}, dex))
    slot = {"species": "Gholdengo", "item": "leftovers", "ability": "goodasgold", "tera": "steel", "moves": EVERY_MOVE}
    assert finder.finish(slot, random.Random(0))["evs"]["hp"] == 252
    assert finder.finish({**slot, "item": "choicescarf"}, random.Random(0))["evs"]["spe"] == 252
    other = finder.finish({**slot, "moves": ["surf"]}, random.Random(0))     # shares no move: usage's spread
    assert (other["nature"], other["evs"]["spa"]) == ("Timid", 252)
    unused = finder.finish({**slot, "species": "Keldeo", "ability": "justified", "moves": ["knockoff"]}, random.Random(0))
    assert (unused["nature"], unused["evs"]["atk"]) == ("Jolly", 252)


def test_forced_item_and_tera_come_from_the_dex(dex):
    dex.species["gholdengo"].update(requiredItems=["airballoon"], requiredTera="steel")
    slot = {"species": "Gholdengo", "item": None, "ability": None, "tera": None, "moves": ["surf"]}
    built = SpreadFinder(TeamBuilder(usage_of(dex), {}, dex)).finish(slot, random.Random(0))
    assert (built["item"], built["teraType"]) == ("Air Balloon", "Steel")


def test_partial_team_from_text(dex):
    team = parse_team("Goldie (Gholdengo) @ Air Balloon\nAbility: Good as Gold\nTera Type: Steel\n- Trick\n\nGreat Tusk (M)", dex)
    assert team[0] == {"species": "Gholdengo", "item": "airballoon", "ability": "goodasgold", "tera": "steel", "moves": ["trick"]}
    assert [slot["species"] for slot in parse_team("gholdengo, great tusk", dex)] == ["Gholdengo", "Great Tusk"]
    with pytest.raises(ValueError):
        parse_team("Missingno", dex)
    dex.species["zapdos"]["banned"] = True
    for text in ("Ditto, Ditto", "Zapdos", "Ditto\n- Trick"):
        with pytest.raises(ValueError):
            check_partial(parse_team(text, dex), dex)


def test_every_predictor_answers_the_same_questions(dex, vocab):
    teams = prepare(TEAMS, vocab, dex, month_of)
    tasks = ask(teams, Legality(vocab, dex, bans=False))
    assert len(tasks["species"]["all"]) == 12 and len(tasks["item"]["all"]) == 2
    assert len(tasks["ability"]["all"]) == 1            # Gholdengo's is forced
    for given in tasks.values():
        for names, everything in zip(given["names"], given["all"]):
            assert names.targets == everything.targets and (names.hidden | ~everything.hidden).all()
    network = lambda tokens, months, ratings, slots: np.tile(np.arange(vocab.size, dtype=float), (len(tokens), 1))
    model = ModelPredictor(network, vocab, Legality(vocab, dex, bans=False))
    last = vocab.values["item"][-1]
    hidden = np.zeros((6, 8), bool)
    hidden[0][ITEM] = True
    assert model.ranks(teams, [Question(0, 0, ITEM, hidden, [last, "never seen"])]) == [[1.0, float("inf")]]
    hidden = np.zeros((6, 8), bool)
    hidden[0][SPECIES] = True       # a visible teammate is no candidate
    assert model.ranks(teams, [Question(0, 0, SPECIES, hidden, ["Great Tusk"])]) == [[float("inf")]]
    counter = counter_predictor(Counts.of(TEAMS))
    hidden = np.zeros((6, 8), bool)
    hidden[0][FIRST_MOVE] = True
    assert counter.ranks(teams, [Question(0, 0, MOVE, hidden, ["shadowball"])]) == [[1.0]]


def test_a_tie_is_not_a_hit():
    assert [rank_of({"a": 2, "b": 1, "c": 1}, name) for name in "abcd"] == [1, 2.5, 2.5, float("inf")]


def test_intervals_resample_teams():
    questions = [Question(team, 0, ITEM, np.zeros((6, 8), bool), ["x"]) for team in (0, 0, 0, 1)]
    good, bad = (Scores(questions, [[rank]] * 4, 2) for rank in (1.0, 9.0))
    everyone = np.ones(2, bool)
    resamples = bootstrap(2, everyone)
    assert (resamples.sum(1) == 2).all()
    assert measure(good, "top1", everyone, resamples) == {"value": 1.0, "low": 1.0, "high": 1.0, "n": 4}
    assert measure(good, "top1", everyone, resamples, bad)["low"] == 1.0
    first = np.array([True, False])
    assert measure(good, "top1", first, bootstrap(2, first))["n"] == 3


def test_scoring_the_past_ignores_todays_bans(dex):
    dex.species["zapdos"]["banned"] = True
    assert not without_bans(dex).species["zapdos"]["banned"] and dex.species["zapdos"]["banned"]
    assert (previous_month("2026-01"), previous_month("2026-11")) == ("2025-12", "2026-10")
