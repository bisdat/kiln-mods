# Offline base transfer

Copy one Enshrouded base into a fresh or populated world at its original coordinates. Download `transfer.py` and run it with **Python 3.14 on Linux**. The script uses the Python standard library and works offline.

## Commands

Close both worlds so their saves are stable. From the directory containing the script:

```sh
python3.14 transfer.py list
python3.14 transfer.py altars Eryndal
python3.14 transfer.py preview Eryndal Local:9 --altar base04
python3.14 transfer.py copy Eryndal Local:9 ./world8-merged.ksd --altar base04
```

- **list** shows world names, Local or Steam slots, file paths, base dimensions and building-piece counts.
- **altars SOURCE** lists each base slot, saved altar name, full altar ID and voxel bounds. Pass the slot or ID to `--altar`. The ID stays with the altar if the game reorders the slots.
- **preview SOURCE TARGET** performs the transfer and verification in memory. It reports conflicts or the resulting altar and piece counts, coordinates and changed sections.
- **copy SOURCE TARGET OUTPUT** runs the same checks and writes a new file. Choose an unused output path. Back up the target slot before installing the result and check both bases after reloading in game.

Use a saved name, a one-based slot such as `Local:9` or `Steam:6`, or a file path. If more than one save matches a name or slot, the tool lists the matching paths. For a different Steam installation, place `--steam-root /path/to/Steam` before the command. Two explicit file paths work independently of Steam.

## What transfers

With `--altar`, the tool copies the selected altar by ID and its complete terrain block at the original coordinates. It copies furnishings, storage and other saved entities whose positions fall inside the selected bounds, and building pieces whose boxes intersect those bounds. It carries over names referenced by the selected records. Each copied entity keeps its original bytes and template table, including when several altars share an entity container or cell.

Selection supports v6 terrain, SBV2 building pieces and v24 entity containers. It stops on unsupported record layouts, overlapping source altar bounds, or a piece spanning two bases. A target that already contains the altar, overlaps its terrain, shares a building-piece region or has a conflicting custom name ID also stops the transfer.

Without `--altar`, a single-base source retains the original whole-source behavior, including entities outside its boundary. A multi-base source requires an explicit selection. Both modes preserve target world identity, existing bases, saved quest knowledge and persistent chunks. The game may consolidate entity containers when it saves.

## Tests

Run `python3.14 -m unittest -v test_transfer` from this directory. With the original Cristal Oscuro snapshots available, set `CRISTAL_REPLAY_DIR` to the directory containing `world3.ksd` and `world8.before.ksd` to include the gameplay-accepted output digest check and the selective Manoir extraction from a consolidated two-altar save. To replay an accepted transfer, use the original source and pre-transfer target snapshots:

```sh
python3.14 transfer.py copy source.ksd target-before.ksd replay.ksd
cmp replay.ksd accepted-output.ksd
```
