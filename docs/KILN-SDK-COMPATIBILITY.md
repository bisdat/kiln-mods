# Kiln SDK compatibility CI — policy

## Purpose

The `Follow latest Kiln development release` workflow is **optional
compatibility smoke testing**, not the build or release path for normal mods.
It checks that all eight managed mods still compile/package against a new official
Kiln SDK and captures exact source, upstream tag, commit and SHA256 provenance.
It **cannot** establish in-game compatibility or replace acceptance testing.

Per-mod workflows (`build.yml`, `endless-chests.yml`, `noclip-toggle.yml`,
`base-station-magic-storage.yml`, `embervale-teleport.yml` and the other mod-specific workflows) build and test ordinary mod changes. They
remain the required CI gates for their own mod releases.

## Coverage

The SDK build matrix contains Survival QoL, Endless Chests, NoClip Toggle,
Base Station Magic Storage, Gem Forge Magic Storage, Base Cleanup, Embervale Teleport and Survivor Crafting Warehouse. The compatibility prerelease includes the Warehouse ZIP and its SDK provenance.
Enhanced Fishing Rod runs its data-only contract tests and packages its ZIP
as a workflow artifact, not an SDK-built prerelease asset. This check must
pass before publication or caching. BuildingToolsKiln and Rubble Remover are retired; archived projects remain
excluded.
The cache namespace is `kiln-sdk-verified-all9-v1-` to distinguish the
nine active projects from previous coverage. Data-only checks are not
proof of runtime or ABI compatibility.

## Why this watcher is deliberately lean

Before this change the watcher polled twice each hour (48 scheduled triggers
per day), rebuilt four mods after source SHA changes, and created a compatibility
prerelease for each changed release/source pair. These duplicated per-mod CI,
generated unnecessary build artifacts and made an unrelated upstream launcher
patch look like a mod failure.

On 2026-11-21, [run #156](https://github.com/bisdat/kiln-mods/actions/runs/44840812099)
failed because official Kiln `v0.2.0-dev.29.23` lacked the
`Kiln.Api`/`Kiln.Sdk` NuGet packages. [That release](https://github.com/frostdev-ops/kiln/releases/tag/v0.2.0-dev.29.23)
modified only the launcher's save editor: the developers explicitly state that
its game-side code was unchanged from dev.29.22. It was **not an SDK release**,
so neither a six-managed-mod rebuild nor a failure was warranted.

## Trigger and selection policy

| Trigger | Behaviour |
| --- | --- |
| Daily at 05:17 UTC | Light SDK resolution and cache lookup. Check all nine mods **only** when a previously unverified SDK fingerprint appears |
| PR changing shared SDK-compatibility tooling/tests | Revalidate and check all nine against newest official SDK; no GitHub prerelease |
| Push to `main` changing shared compatibility tooling/tests | Check new SDK and cache; ordinary mod updates do not start this watcher |
| Manual `workflow_dispatch` | Reuse the SDK cache by default; use `force=true` for a complete nine-project check |

The resolver selects the newest **published, version-matching SDK-bearing**
Kiln development release, not necessarily the newest launcher/runtime release.
It ignores releases that have **no** SDK packages. If the newest SDK-bearing
release has only one of the required SDK packages, lacks `SHA256SUMS`, or
uses a mutable/non-SHA release target, the workflow **fails closed** rather
than quietly accepting an older SDK. An explicit requested SDK tag must also
be complete; a requested launcher-only release does not fall back.

## SDK identity, package isolation and provenance

Before any cache lookup, the resolver downloads the selected official release's
`SHA256SUMS`. It requires exactly one well-formed SHA-256 entry for each consumed
official package: `Kiln.Sdk.<version>.nupkg` and `Kiln.Api.<version>.nupkg`.
Missing entries, malformed checksum lines and duplicate filenames (even identical
duplicates) fail closed. The release selection policy remains unchanged: the
final dev.32 release qualifies because GitHub still marks it as a prerelease.

The SDK fingerprint is SHA-256 of UTF-8 canonical JSON (`sort_keys=True`, compact
`,`/`:` separators, no trailing newline) containing:

- `schema`: `kiln-sdk-identity-v1`.
- `version`: the selected SDK version.
- `release_target`: the official immutable 40-digit release target commit.
- `official_assets_sha256`: package filenames mapped to lowercase official hashes.

The exact cache key is `kiln-sdk-verified-all9-v1-<fingerprint>`, with no fallback
or prefix restore keys. Old version-only success entries cannot satisfy it.
Reusing a version with a different commit or either package's bytes changes the
identity. Checksum line order, publication metadata and ordinary mod source
changes do not. If compatibility builds add another official package, add it to
the resolver's authoritative package list and verify it before use.

Each build resolves the selected tag again and must match the fingerprint from
the check job. It independently downloads `SHA256SUMS` again, requires the same
fingerprint, then hashes the downloaded package bytes against those entries.
It also fetches the upstream tag and verifies its commit against the release
target. Changes during the workflow fail closed rather than publishing mixed
provenance.

Every compatibility build uses fresh temporary NuGet package, HTTP and plugin
cache directories and a fresh local package feed. A temporary repository
`NuGet.Config` applies during SDK evaluation as well as restore/build: sources
are cleared, `Kiln.*` is mapped exclusively to the verified feed, other packages
can come from nuget.org, and fallback package folders are disabled. Restore is
forced; all dotnet build commands inherit the isolated cache. Build-server and
MSBuild node reuse are disabled so configuration from an earlier build cannot
survive the temporary configuration change. Both the project
SDK pin and NuGet configuration are restored on failure or success. Run only one
compatibility build at a time per checkout; CI matrix jobs use separate runners.
Nothing clears or trusts the user's global package cache. An offline regression
uses real .NET 10 restore/build with seeded same-version beta SDK/API packages
to verify that the final fixture packages are used instead. It also deliberately
inherits restrictive source mappings and a missing fallback directory: a
negative control proves that the mapping blocks restore, while the corrected
beta fixture and production isolation clear those settings and build offline.

All eight managed builds plus Enhanced Fishing Rod's data-only checks must pass.
Publication recomputes each mod's fingerprint from its provenance and requires
it to match the initial lookup, together with the exact mod source SHA and
upstream tag commit. Compatibility prerelease tags include the full fingerprint
and full source SHA: `kiln-compat-<upstream-tag>-sdk<fingerprint>-r<source-sha>`.
A previous beta candidate cannot name or suppress final-content verification.
The success marker is saved under the same fingerprint only after publication.
Manual `force=true` and tooling PRs still bypass a cache hit; PRs never publish.

The per-mod CI handles later mod-source revisions until another SDK identity
appears or an operator forces the check. These prereleases are test candidates,
**not** stable mod releases, installation instructions, or gameplay approval.

## When to remove the schedule altogether

If these prerelease candidates and early SDK-breakage warnings are not being
used, the daily poll can be removed entirely. Keep the manual dispatch and
tooling-PR checks; no existing mod package depends on scheduled compatibility
prebuilds.

## Warehouse compatibility asset

After all compatibility checks pass, publication resolves the stable Warehouse
tag for the built version and compares its Git tree with the compatibility
build commit. The inputs include the Warehouse project tree (including new
assets), its linked root LICENSE, shared build and SDK resolution scripts, and
root compiler and restore configuration, including `.globalconfig`. The shared
build dispatcher is compared across both commits with only the SDK version
in its standalone Embervale case ignored. The Warehouse README and four loose
review helpers are excluded. Changes to other mods, tests and publication logic
allow reuse. When the project gains a linked file or external build import,
update `BUILD_INPUTS` in `scripts/select-warehouse-zip.py` with that dependency.

Reuse also requires the stable provenance to identify the tag commit and the
exact verified Kiln SDK fingerprint (version, upstream commit, and official
SDK and API package hashes). Publication checks the stable SHA256SUMS entry,
manifest and native navigation references before copying the stable ZIP and
its original provenance. The compatibility release identifies the commit built
by this run. Different inputs or a different SDK keep the fresh ZIP. Invalid
evidence stops publication. Forced runs still build and test every project.
