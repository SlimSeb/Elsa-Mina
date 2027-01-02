# Training on a rented GPU (vast.ai)

The datasets are built at home ([ubuntu.md](ubuntu.md), steps 1 to 3); training can run on a GPU rented
by the hour. Gladion v1.1 trained this way (Nov 28-29, 2026): two `large` AWBC runs side by side on one
RTX 3090, 8 epochs over 24.2M decisions, in 14 hours. This page is that run's procedure and what went
wrong on the way.

## How it went

| Step | Time | |
|---|---|---|
| Upload the dataset from home (4.6 GB) | about 40 min | one rsync stream gets ~1 MB/s, four together ~2 MB/s; the shards are already compressed |
| First box, an RTX 5070 Ti | abandoned | 15 minutes into training, the host cut the container to half a CPU core: the GPU fell from 95% busy to 5-30% |
| Copy to the second box, an RTX 3090 | 3 min | box to box, 28 MB/s |
| Train both runs | 12 h 55 min and 14 h 00 min | epoch 1 (plain BC) 69 and 86 min, the AWBC epochs 100 and 112 min sharing the GPU |
| Copy the checkpoints home | minutes | 0.8 GB, checksums compared |

**Two runs on one GPU.** Each held about 3 GB. Run B's last epoch, alone once run A had finished, took
80 minutes against 112 shared: sharing cost each run less than half its speed, so the pair went about
1.4 times faster than one run after the other. For scale, an AWBC epoch over these 24.2M decisions
would take about 5 hours on the GPU box's 6600 XT (12 minutes per million).

**Epochs.** The LR schedule spans the epochs asked for, and `--resume` keeps the run's own, so the
count is settled at the start. V1 peaked at epoch 5 of 6 on 13M decisions. With 1.85 times the data,
`--epochs 8`: both runs peaked at epoch 7 and were slightly worse at epoch 8.

**The CPU quota.** A container sees all the host's cores but may only use its share (cgroup v2
`cpu.max`). The 3090 box showed 48 cores and allowed 5.8. `train.py` sized PyTorch's threads from
`os.cpu_count()`, 24 threads per run: they were throttled in every 0.1 s period and the GPU waited, 59%
busy. `runtime.usable_cpus()` now reads the quota: 2 threads per run, 2.4 cores used, no throttling, the
GPU 80-100% busy. The first box's host lowered its quota while it ran, which nothing inside the
container can undo. Check both after renting and while training:

```bash
cat /sys/fs/cgroup/cpu.max                                  # 576000 100000: 5.76 cores
grep -E "nr_periods|nr_throttled" /sys/fs/cgroup/cpu.stat   # twice, a few s apart: throttled should not climb with periods
```

## Renting

- Turn on the **Secure Cloud** filter (verified datacenters) and pick a high reliability score. For
  `--amp bf16`, an NVIDIA GPU of the Ampere generation or newer. 8+ cores, 32+ GB of RAM and 20+ GB of
  disk: the dataset, ~1.2 GB of checkpoints for two runs and the Python packages (the 3090 box had 16 GB,
  enough).
- The PyTorch template has PyTorch with CUDA in `/venv/main` (2.14.1 with CUDA 13.2 ran both the 5070
  Ti, a Blackwell card, and the 3090). Its `.bashrc` activates it, so `python` only exists in interactive
  shells: elsewhere run `/venv/main/bin/python`.
- The instance's **Connect** dialog gives the SSH address (`<ip>:<port> → 22/tcp`). The IP changes when
  the instance is stopped and started again. **Destroy** deletes `/workspace` with the instance (no
  separate volume): copy everything home first.

## Upload

From home, a single rsync stalled 7 minutes in: the connection had died and rsync never noticed. Four
streams with keepalives, a timeout and retries uploaded the 4.6 GB in about 40 minutes. A retry skips
what already arrived. `chunks/` and `battles.jsonl` only serve `human_data.py`:

```bash
cd tools/gladion
export VPORT=<port> VHOST=root@<ip> D=data/<dataset> R=<dataset>
SSH="ssh -p $VPORT -o ServerAliveInterval=15 -o ServerAliveCountMax=4"
ssh -p $VPORT $VHOST mkdir -p /workspace/Elsa-Mina/tools/gladion/data
(cd ../.. && rsync -aR -e "$SSH" --exclude replays --exclude data --exclude checkpoints --exclude runs \
    --exclude export --exclude showdown-versions --exclude pokemon-showdown --exclude .venv \
    --exclude __pycache__ tools/gladion src/ElsaMina.Battles/Models $VHOST:/workspace/Elsa-Mina/)
LISTS=$(mktemp -d)
find $D -type f ! -path "$D/chunks/*" ! -name battles.jsonl | split -n r/4 - $LISTS/part.
for part in $LISTS/part.*; do
  ( until rsync -a --partial --timeout=60 -e "$SSH" --files-from=$part . $VHOST:/workspace/Elsa-Mina/tools/gladion/; do
      sleep 5; done ) &
done; wait
ssh -p $VPORT $VHOST 'cd /workspace/Elsa-Mina/tools/gladion && /venv/main/bin/pip install -r requirements.txt'
```

## Train

SSH logs into vast's tmux session, `ssh_tmux`. Its `.bashrc` changes to `/workspace` in every new shell,
so `tmux new-window -c` does not set the folder: `cd` in the command instead. A terminal may swallow
`Ctrl+b` (VS Code's takes it for its sidebar), so this starts both runs from home without it:

```bash
ssh -p $VPORT $VHOST "G=/workspace/Elsa-Mina/tools/gladion D=$D R=$R"'
A="python train.py offline --data $D --size large --algo awbc --epochs 8 --seed 1 --amp bf16 --device cuda:0"
tmux new-session -d -s ssh_tmux -n runA 2>/dev/null || tmux new-window -d -t ssh_tmux -n runA
tmux new-window -d -t ssh_tmux -n runB; tmux set -g mouse on; sleep 3
tmux send-keys -t ssh_tmux:runA "cd $G && $A --ckpt-dir checkpoints/$R/awbc-large --run $R-awbc-large" Enter
tmux send-keys -t ssh_tmux:runB "cd $G && $A --opp-heads --move-pool meanmax --ckpt-dir checkpoints/$R/awbc-large-oppmm --run $R-awbc-large-oppmm" Enter'
```

With the mouse on, clicking a window's name in tmux's status bar switches to it. The logs print one line
per epoch and nothing in between. To watch them from home:

```bash
watch -n 30 "ssh -p $VPORT $VHOST 'nvidia-smi --query-gpu=utilization.gpu,memory.used --format=csv,noheader; tail -qn 2 /workspace/Elsa-Mina/tools/gladion/runs/*/train.log' 2>/dev/null | cut -c1-150"
```

To stop a run, send it `Ctrl+C` (`tmux send-keys -t ssh_tmux:runA C-c`). `pkill -f "python train.py"`
sent through ssh also matches the shell running it, and kills the ssh session: anchor the pattern,
`pkill -f "^python train.py"`.

## Back up, copy home, check

A loop at home copies the checkpoints every 30 minutes. rsync reports a missing folder until the first
epoch ends:

```bash
while true; do rsync -a -e "ssh -p $VPORT" $VHOST:/workspace/Elsa-Mina/tools/gladion/checkpoints/$R checkpoints/ && date; sleep 1800; done
```

At the end, copy `checkpoints/$R` and `runs/` home and compare checksums (`md5sum` on both sides)
before destroying the box. The host has root on the machine, and the checkpoints are pickles that
`checkpoint.py` loads with `weights_only=False`, which would run any code a tampered file holds. Before
loading them, list what they import without unpickling them. A Gladion checkpoint imports only
`collections.OrderedDict`, `torch.FloatStorage` and `torch._utils._rebuild_tensor_v2`:

```bash
python -I - checkpoints/$R/*/*.pt <<'EOF'
import io, pickletools, sys, zipfile
for path in sys.argv[1:]:
    archive, found, strings = zipfile.ZipFile(path), set(), []
    for name in (entry for entry in archive.namelist() if entry.endswith(".pkl")):
        for opcode, argument, _ in pickletools.genops(io.BytesIO(archive.read(name))):
            if opcode.name in ("SHORT_BINUNICODE", "BINUNICODE", "BINUNICODE8"):
                strings.append(argument)
            elif opcode.name == "GLOBAL":
                found.add(argument.replace(" ", "."))
            elif opcode.name == "STACK_GLOBAL":
                found.add(f"{strings[-2]}.{strings[-1]}")
    print(path, sorted(found))
EOF
```

The box only needs the code, the models and the dataset: never put credentials on it (a GitHub login,
the bot's `config.json`, cloud keys).

## Gladion v1.2's memory ablation

Step A of Gladion v1.2 ([results.md](results.md#gladion-v12-memory-dec-2026-in-progress) has the arms and
the bar): five `wide-medium` runs on 50k battles of `human-v21-20261128`, the same subset for all, then
the comparison on the test battles. Rent and upload as above, from a checkout of the branch with the memory
code (the upload copies the working tree), with:

```bash
export VPORT=<port> VHOST=root@<ip> D=data/human-v21-20261128 R=human-v21-20261128
```

**Check that the dataset regroups into whole battles** (every trajectory contiguous, in step order, in one
chunk folder; it reads two columns, a few minutes). It also gives the trajectory lengths that chose K = 64:

```bash
ssh -p $VPORT $VHOST "cd /workspace/Elsa-Mina/tools/gladion && /venv/main/bin/python - $D" <<'EOF'
import sys
import numpy as np
from dataset import ShardDataset
for split in ("train", "val", "test"):
    lengths = ShardDataset(f"{sys.argv[1]}/{split}", val_frac=0.0).trajectory_lengths()
    print(f"{split}: {len(lengths)} sides, decisions per side median {np.median(lengths):.0f}, p99 "
          f"{np.percentile(lengths, 99):.0f}, max {lengths.max()}; beyond 64: "
          f"{np.maximum(lengths - 64, 0).sum() / lengths.sum():.2%}")
EOF
```

A `ValueError` there stops the ablation: the dataset would need rebuilding.

**First wave**: A0, A1 and A2 with seed 1, side by side. Each run takes half the CPU quota's threads
(`runtime.usable_cpus()`): check throttling with the `cpu.stat` commands above once they run, and if it
climbs, stop one (`Ctrl+C`) and run it after the others.

```bash
ssh -p $VPORT $VHOST "G=/workspace/Elsa-Mina/tools/gladion D=$D"'
A="python train.py offline --data $D --size wide-medium --move-pool meanmax --opp-heads --algo awbc --epochs 8 --amp bf16 --device cuda:0 --train-battles 50000 --subset-seed 0"
tmux new-session -d -s ssh_tmux -n a0 2>/dev/null || tmux new-window -d -t ssh_tmux -n a0
tmux new-window -d -t ssh_tmux -n a1s1; tmux new-window -d -t ssh_tmux -n a2s1; tmux set -g mouse on; sleep 3
tmux send-keys -t ssh_tmux:a0 "cd $G && $A --seed 1 --batch-by row --ckpt-dir checkpoints/v12a/a0 --run v12a-a0" Enter
tmux send-keys -t ssh_tmux:a1s1 "cd $G && $A --seed 1 --batch-by battle --ckpt-dir checkpoints/v12a/a1s1 --run v12a-a1s1" Enter
tmux send-keys -t ssh_tmux:a2s1 "cd $G && $A --seed 1 --memory 64 --ckpt-dir checkpoints/v12a/a2s1 --run v12a-a2s1" Enter'
```

Each log's first lines must name the same subset (`training on N of M battles: K chunk folders drawn with
seed 0`). **Second wave**, once the first is done: A1 and A2 with seed 2.

```bash
ssh -p $VPORT $VHOST "G=/workspace/Elsa-Mina/tools/gladion D=$D"'
A="python train.py offline --data $D --size wide-medium --move-pool meanmax --opp-heads --algo awbc --epochs 8 --amp bf16 --device cuda:0 --train-battles 50000 --subset-seed 0"
tmux new-window -d -t ssh_tmux -n a1s2; tmux new-window -d -t ssh_tmux -n a2s2; sleep 3
tmux send-keys -t ssh_tmux:a1s2 "cd $G && $A --seed 2 --batch-by battle --ckpt-dir checkpoints/v12a/a1s2 --run v12a-a1s2" Enter
tmux send-keys -t ssh_tmux:a2s2 "cd $G && $A --seed 2 --memory 64 --ckpt-dir checkpoints/v12a/a2s2 --run v12a-a2s2" Enter'
```

**Compare**, once all five are done: the bar's contrast (A2's seeds minus A1's), then every arm against
A1 with seed 1 (A0's cost of batching by battle, each arm's seed gap). Both print A2's metrics with an
empty cache and with the cache emptied once per battle too:

```bash
ssh -p $VPORT $VHOST "G=/workspace/Elsa-Mina/tools/gladion D=$D"'
C=checkpoints/v12a; E="python train.py offline-eval --data $D --device cuda:0"
tmux new-window -d -t ssh_tmux -n eval; sleep 3
tmux send-keys -t ssh_tmux:eval "cd $G && mkdir -p runs/v12a && $E --ckpt $C/a1s1/offline.pt $C/a1s2/offline.pt $C/a2s1/offline.pt $C/a2s2/offline.pt --contrast -0.5 -0.5 0.5 0.5 --out runs/v12a/contrast.json && $E --ckpt $C/a1s1/offline.pt $C/a0/offline.pt $C/a1s2/offline.pt $C/a2s1/offline.pt $C/a2s2/offline.pt --paired --out runs/v12a/paired.json" Enter'
```

Then copy `checkpoints/v12a` (about 0.4 GB) and `runs/` home, compare checksums and check the checkpoints'
imports as above, before destroying the box:

```bash
rsync -a -e "ssh -p $VPORT" $VHOST:/workspace/Elsa-Mina/tools/gladion/checkpoints/v12a checkpoints/
rsync -a -e "ssh -p $VPORT" $VHOST:/workspace/Elsa-Mina/tools/gladion/runs/ runs/
```

Time, an estimate before any run: each run reads 2.7M training decisions an epoch, a ninth of v1.1's,
with a model a fifth of `large`'s, and scores the whole validation split every epoch; about 1.5 hours a
run alone, 4 to 5 hours of box time for both waves and the comparison, plus the upload. The first `epoch
1/8` lines give the real pace.

## Moving to another box

When a box goes bad, the new one can copy everything from the old one instead of from home: 4.8 GB took
3 minutes. Stop the old box's runs first, so the copy gets its CPU. Then give the new box a key the old
one accepts, copy, and remove the key:

```bash
export OLD_PORT=<port> OLD_IP=<ip> NEW_PORT=<port> NEW_IP=<ip>
ssh -p $NEW_PORT root@$NEW_IP 'ssh-keygen -q -t ed25519 -N "" -C box-to-box -f ~/.ssh/id_ed25519 && cat ~/.ssh/id_ed25519.pub' \
    | ssh -p $OLD_PORT root@$OLD_IP '(echo; cat) >> ~/.ssh/authorized_keys'
ssh -p $NEW_PORT root@$NEW_IP "rsync -a -e 'ssh -p $OLD_PORT -o StrictHostKeyChecking=accept-new' \
    --exclude runs --exclude checkpoints root@$OLD_IP:/workspace/Elsa-Mina /workspace/"
ssh -p $OLD_PORT root@$OLD_IP 'sed -i "/ box-to-box$/d" ~/.ssh/authorized_keys'
ssh -p $NEW_PORT root@$NEW_IP 'rm ~/.ssh/id_ed25519 ~/.ssh/id_ed25519.pub'
```

The `echo` matters: vast writes `authorized_keys` without a final newline, so a key appended straight
after it lands in the previous key's comment and is ignored.
