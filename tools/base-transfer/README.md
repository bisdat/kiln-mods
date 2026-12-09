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
