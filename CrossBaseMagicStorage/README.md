# Cross-Base Magic Storage

Import the 0.1.2 package into the Kiln profile that hosts the world. Use Kiln dev.32.35 (API 0.2.54) or compatible newer. Joining players need Kiln for native menu counts. The host runs the mod.

Magic Chests in Flame Altar bases automatically supply player, workbench and survivor crafting, construction materials and production-station fill. This also lets you use the linked stock while outside a base. Kiln handles counts, payment and deduplication with local stock. Ordinary chests, station outputs and loot deposits retain their usual behavior.

Version 0.1.1 filters each link to live recipe inputs, their ingredient-category options, and voxel placement materials. This keeps unrelated stored items out of Kiln's 1,024-item-type crafting snapshot. The log reports the filter size and voxel catalog status. If more than 1,024 eligible types are present, Kiln can still fall back to local menu counts.

Each scan reads the game's current crafting-stock list. Bases with a Kiln membership record share only with their owner and members. Bases without a membership record share across the hosted world, subject to Kiln's inventory access checks. Links last for the session. The mod refreshes them every five seconds after the previous scan finishes and retries temporarily unavailable containers. Kiln can only use chests it exposes and accepts as initialized. The mod logs active versus desired player-chest links and a sample refusal if registration fails.

Version 0.1.1 passed in-game testing at the workbench and several crafting stations. Version 0.1.2 also enables the separate Kiln source option for Flame Altar and Flame upgrades. In-game acceptance on 10 December 2026 confirmed the Altar displayed the required materials and deducted them from the remote Magic Chest. To repeat the check, keep a required upgrade material only in a remote Magic Chest, open the upgrade screen and verify the available count. After an intended upgrade, verify the remote stack decreased by the listed cost.

## Gameplay check

With other cross-base crafting providers and Creative Mode disabled, put a known quantity of one recipe ingredient in a Magic Chest at base A. At a distant base B, with none of that ingredient in the backpack or local stock, open a workbench or survivor recipe. Verify the displayed count, craft once and check the exact deduction at A. Repeat after restarting directly at B without visiting A first. Check one ordinary chest as a negative control. For building or station fill, repeat with a block placement or a single fill.

## Build

Run `bash scripts/build.sh CrossBaseMagicStorage` from the repository root with .NET 10. The script verifies the pinned official SDK and writes the launcher ZIP under `bin/Release/`. Run `dotnet run --project tests/cross-base-magic-storage` for the simulated registration lifecycle checks.
