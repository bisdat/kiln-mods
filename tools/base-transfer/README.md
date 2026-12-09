# Offline base transfer

Copy a single-altar Enshrouded world’s base into a separate world at the same coordinates. Run on Linux with Python 3.14 and a local Flameforger checkout. The command uses Flameforger’s save readers directly. It runs offline without the game, a mod loader, or the companion app. The tested reader revision is [fc2f923](https://github.com/TobasFR/flameforger/tree/fc2f9234ee8344bb14b12b8c7cc229d4505df1c1).

From this directory, with both worlds closed:

```sh
python3.14 transfer.py --flameforger-tools /path/to/flameforger/tools \
  /path/to/source.ksd /path/to/target.ksd /path/to/new-output.ksd
```

The output must be a new path. Back up the target slot before installing the output in its place. In game, check both altars, fast travel, save and reload.

The tool copies the source terrain block, altar, all source entity records (including entities outside the altar bounds), building pieces and custom names. Existing target base blocks, world identity, quest knowledge and persistent chunk data are retained. For a first base in an empty entity container it preserves the source entity container intact. For an addition it combines the entity groups and remaps incoming template indices. Entity record boundaries in the external parser are inferred. A successful file check alone cannot establish in-game compatibility.

Supported inputs use SV2C worlds with v6 terrain zones and the 14-section entity format. The tool rejects multiple source bases, duplicate altar IDs, overlapping base bounds, shared snapping regions and conflicting custom string IDs. It does not relocate bases or import source quest progress.

## World discovery and preview

From this directory, define a shorthand with your local reader path:

```sh
base_transfer() { python3.14 transfer.py --flameforger-tools /path/to/flameforger/tools "$@"; }
base_transfer list
base_transfer --dry-run "Fresh save Manoir" Local:9
```

Select a world by its exact saved name (case-insensitive), a one-based slot such as `Local:9` or `Steam:6`, or its full path. Duplicate names or slots list all matching paths and require a more specific selection. Discovery defaults to `~/.local/share/Steam`. Use `--steam-root DIR` for a different installation. Explicit paths also support backups outside the game directories.

Preview computes and verifies the same transfer as a write, entirely in memory. It displays the source and target, base dimensions, piece counts and the first conflict encountered. On success the report includes the resulting altar and piece counts, added base ID and bounds, changed sections, and incoming entity template checks. For the Manoir example, a TEST save already containing Manoir reports a duplicate altar. Supply a new output path and omit `--dry-run` to write a separate save.

Verification compares terrain blocks, building-piece records and quest knowledge with the inputs. It checks existing entity records, incoming record payloads and their resolved template IDs using the reader's inferred input record boundaries. In-game acceptance still requires loading and reloading the world.

## Regression checks

Run the synthetic suite from this directory:

```sh
FLAMEFORGER_TOOLS=/path/to/flameforger/tools python3.14 -m unittest -v test_transfer
```

Replay a known-good transfer with the exact source and **pre-transfer** target snapshots. The expected file is the accepted transfer output captured before the game resaved it:

```sh
replay_dir=$(mktemp -d)
base_transfer /path/to/source.ksd /path/to/target-before.ksd "$replay_dir/result.ksd" &&
  cmp "$replay_dir/result.ksd" /path/to/accepted-output.ksd
```

Run this for both an empty target and an additive transfer. A successful `cmp` is silent.
