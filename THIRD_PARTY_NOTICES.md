# Third-party notices

The repository-root [MIT license](LICENSE) applies to original code, scripts,
modifications, configuration and documentation contributed to **kiln-mods**
where the contributor holds the rights. It does **not** relicense material
owned by third parties.

## Building Tools (upstream native mod)

- Upstream project: https://github.com/AleksanderWojtal-CC/Enshrouded-BuildingTools
- Copyright (c) 2026 Aleksander Wojtal.
- License: MIT, as published by the upstream author.

The original Building Tools C++ source is **not** part of this repository.
The retired BuildingToolsKiln adapter obtained the author's official
release and preserved its unchanged DLL, licence and credits in the
historical distributed packages. The adapter's independently authored scripts
remain covered by this repository's MIT licence. The original native package
is now distributed directly by its author; see [migration instructions](docs/BUILDINGTOOLS-KILN-ADAPTER.md).

## Endless Chests original catalogue

`EndlessChests/defaults/endless-chests.defaults.ini` includes a catalogue
of chest groups and item entries originating from the Endless Chests mod,
attributed to **HipShot808**. It has been reorganised and adapted for the
Kiln implementation. The repository's MIT grant covers our original
changes but **does not assert ownership of or grant new permissions over**
any protected third-party contents of that catalogue. Please consult the
original author and applicable licensing terms before redistributing it
independently.

The Kiln-native C# implementation is separately authored and covered by
our repository MIT licence.

## ShroudLink Gemforge reference

- Reference: https://github.com/bjck/shroudlink
- Original author: bjck; project licence MIT.
- ShroudLink's Gemforge proximity-loan design was reviewed as prior art for the rejected v0.1.x prototype. The production Gem Forge Magic Storage mod uses Kiln-native gem-source and payment APIs with no proximity-loan mechanism. No ShroudLink source code, binaries, framework or addon are copied into this repository.

## Embervale Teleport and Kiln MapActionsSample

- Original Embervale Teleport by **GreeneyeDS**. The upstream MIT notice reads
  Copyright (c) 2026 Greeneye0. The world-map hold and cancellation behavior
  informed the managed prototype. No original binaries are distributed.
  [Original source and licence](https://github.com/Greeneye0/embervale-teleport-enshrouded)
- The **Kiln MapActionsSample** informed map action registration and
  host-side terrain resolution. Its MIT notice reads Copyright (c) 2026
  Kiln contributors.
  [Sample source](https://github.com/frostdev-ops/kiln/tree/v0.2.0-dev.32.6/mods/samples/MapActionsSample)

The [mod's bundled notices](EmbervaleTeleport/THIRD_PARTY_LICENSES.txt)
contain both complete MIT notices.

## Kiln and Enshrouded

Kiln and Enshrouded, their APIs, game data and assets remain subject to
their respective owners' licences and terms. The MIT licence here does not
grant rights to those projects.
