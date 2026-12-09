# Offline base transfer

Copy a single-altar Enshrouded base into a fresh or populated world at its original coordinates. Download `transfer.py` and run it with **Python 3.14 on Linux**. The script uses the Python standard library and works offline.

## Commands

Close both worlds so their saves are stable. From the directory containing the script:

```sh
python3.14 transfer.py list
python3.14 transfer.py preview "Fresh save Manoir" Local:9
python3.14 transfer.py copy "Fresh save Manoir" Local:9 ./world8-merged.ksd
```

- **list** shows world names, Local or Steam slots, file paths, base dimensions and building-piece counts.
- **preview SOURCE TARGET** performs the transfer and verification in memory. It reports conflicts or the resulting altar and piece counts, coordinates and changed sections.
- **copy SOURCE TARGET OUTPUT** runs the same checks and writes a new file. Choose an unused output path. Back up the target slot before installing the result and check both bases after reloading in game.

Use a saved name, a one-based slot such as `Local:9` or `Steam:6`, or a file path. If more than one save matches a name or slot, the tool lists the matching paths. For a different Steam installation, place `--steam-root /path/to/Steam` before the command. Two explicit file paths work independently of Steam.

## What transfers

The tool copies the source altar, terrain, building pieces, custom names and all source entity records, including those outside the altar boundary. It retains the target world identity, existing bases, saved quest knowledge and persistent chunk data.

Supported saves use the SV2C world format, v6 terrain and the 14-section entity format. The source must have one base. Duplicate altars, overlapping terrain bounds, shared building-piece regions and conflicting custom name IDs stop the transfer. For additive transfers, each source entity container is appended in a separate numbered section. An empty target can use its first section for the incoming container. Verification compares the complete compressed containers byte-for-byte, preserving their template tables and object records. The game may consolidate sections on its next save. Gameplay acceptance requires loading and reloading the result.

## Tests

Run `python3.14 -m unittest -v test_transfer` from this directory. With the original Cristal Oscuro snapshots available, set `CRISTAL_REPLAY_DIR` to the directory containing `world3.ksd` and `world8.before.ksd` to include the gameplay-accepted output digest check. To replay an accepted transfer, use the original source and pre-transfer target snapshots:

```sh
python3.14 transfer.py copy source.ksd target-before.ksd replay.ksd
cmp replay.ksd accepted-output.ksd
```
