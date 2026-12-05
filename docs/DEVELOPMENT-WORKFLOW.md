# Developing and reviewing Kiln Mods

ChatGPT Work is the preferred interface for investigation and independent review. Conduct every independent review in a session separate from implementation, whichever interface is used. Desktop Codex is the preferred implementation interface. Codex CLI is a supported fallback. The [agent instructions](../AGENTS.md) govern permissions, acceptance and publication.

## Desktop environment

On 5 December 2026, ChatGPT Desktop ran inside the existing `kiln-build` Distrobox on Bazzite. Distrobox 1.8.2.5 used Podman with the Fedora Linux 44 Toolbx image. The following versions record the verified environment on that date. Select build dependencies according to the affected mod and task.

| Tool | Verified version |
| --- | --- |
| Rust (`rustc`) | 1.100.0 |
| Cargo | 1.100.0 |
| Bun | 1.4.4 |
| .NET SDK | 10.0.113 |
| Node.js | 22.23.1 |
| Git | 2.56.1 |
| Python | 3.14.10 |

The verified desktop entry launches ChatGPT inside the container with Wayland enabled:

```ini
Exec=/usr/bin/distrobox-enter -n kiln-build -- chatgpt --ozone-platform=wayland %U
```

Re-exporting the desktop entry may overwrite the Wayland argument. Inspect the exported entry if the launcher behaviour changes.

### Checking the inherited PATH

`~/.distroboxrc` applies the PATH helper when entering `kiln-build`. The container-specific block in `~/.bashrc` also applies it for Bash. The helper at `~/.config/kiln-build/tool-path` gives the existing Rust and Cargo directory (`~/.rustup/toolchains/stable-x86_64-unknown-linux-gnu/bin`) and Bun directory (`~/Projects/.kiln-tools/npm/bin`) precedence, then keeps the first occurrence of each PATH entry. Distinct directory names may refer to the same location through symlinks.

Run this read-only check in a fresh desktop session, with its inherited PATH. The subshell returns a failure status for a wrong container, a missing or failing tool, or repeated PATH entries.

```bash
(
    set -eu
    printf 'Container: %s\n' "${CONTAINER_ID:-unset}"
    test "${CONTAINER_ID:-}" = kiln-build
    for tool in rustc cargo bun dotnet node git python3; do
        command -v "$tool"
        "$tool" --version
    done
    python3 -c 'import os, collections, sys
entries = os.environ["PATH"].split(":")
duplicates = [p for p, n in collections.Counter(entries).items() if n > 1]
print("Duplicate PATH entries:", duplicates)
sys.exit(bool(duplicates))'
)
```

### Diagnosing a stale desktop environment

On 5 December the PATH correction took effect at 08:55:04 London time. The earlier Desktop process, Codex app server and chat shell snapshot all predated it. An old shell snapshot can replay the PATH captured when it was created, even after a newly opened terminal sees the right tools.

Fully quit the application and its backend, relaunch through the verified desktop entry, and start a new chat. Compare the main Desktop and Codex app-server start times and the new chat snapshot’s creation time with the correction. Then run the check above without manually sourcing the helper. The successful Desktop Codex check observed starts at 09:14:22 and 09:14:24 and snapshot creation at 09:14:42 London time.

### Migration evidence as of 5 December 2026

Verified locally: Desktop and its Wayland launcher operated, ChatGPT Work could access local files and the terminal, and Desktop Codex executed inside `kiln-build`. In a fresh Codex session all seven tools resolved by name. Standalone local offline MCP operation and access to existing Git worktrees were also verified.

Independent ChatGPT Work review verified the post-correction Work session: it reported `CONTAINER_ID=kiln-build` and all seven tools resolved and ran by name without manually sourcing the PATH helper. Their versions matched the table above, and the check reported zero duplicate PATH entries.

The reviewer also accepted creation of this task’s isolated worktree after inspecting Git’s worktree registration, separate worktree metadata and branch creation reflog. Independent acceptance of a full desktop mod implementation, gameplay and release cycle remains outstanding.

## Development lifecycle

1. ChatGPT investigates the requirement or defect, preferably using ChatGPT Work to inspect sources, SDK evidence and diagnostics. Agree architecture and acceptance criteria with the owner and prepare implementation instructions.
2. The owner approves the requirements and scope. Return material changes to the owner for a decision.
3. Codex checks repository and remote state, records the agreed base commit and creates a dedicated branch for every implementation task. Use an isolated worktree unless the owner explicitly approves an exception for that task. Verify the task worktree path, branch and status before launching Codex there for implementation. Preserve other checkouts and uncommitted work.
4. Codex implements the approved changes. Run the affected mod’s documented build, automated tests and packaging checks inside `kiln-build`. Record the evidence below.
5. In the independent review session, inspect the worktree, diff and evidence. Record findings against the requirements.
6. Codex corrects findings and repeats affected checks. Return the updated diff, evidence and any replacement ZIP to the reviewer.
7. Where gameplay is affected, the owner imports the candidate ZIP and exercises the agreed scenarios. Record results, untested cases and the hash of the accepted ZIP.
8. The owner authorises submission after applicable acceptance. Documentation-only changes normally skip gameplay testing and retain independent review and submission authorisation.
9. Codex performs the authorised commit, push and PR operations. Leave maintainer edits disabled on PRs to the owner’s repository where the option applies.
10. In the independent review session, inspect the actual PR diff and CI results. Resolve findings and repeat affected review and acceptance if the candidate changes.
11. With explicit owner authorisation, merge, tag and release. Publish the exact approved and gameplay-tested artifacts. If a tag workflow rebuilds a ZIP, confirm it can deliver the approved bytes before triggering publication. Escalate a mismatch to the owner.
12. Download the published assets and compare their SHA-256 hashes with the approved checksums. Record the result before reporting publication as verified.

Each write to an upstream or third-party repository needs specific owner authorisation.

## Implementation handover

Give the independent reviewer enough information to open the worktree, inspect the change and identify the exact candidate the owner will test.

| Evidence | What to include |
| --- | --- |
| Task and authority | Approved scope, acceptance criteria and any owner-approved changes. |
| Git state | Worktree path, branch, base commit, implementation commit when available, changed files and working tree status. Supply the actual diff, including new files. |
| SDK and API | Target SDK and mod API version, source of API and capability evidence, checked guards and any version discrepancies. |
| Tests | Commands, results, regression coverage, failures and untested cases. |
| Build (when run) | Build command, result and log location. |
| Package (when produced) | Package provenance, absolute ZIP path, verified contents, integrity check result and SHA-256 checksum. |
| Acceptance | Gameplay setup, steps and expected outcomes, known limitations, unresolved risks and owner results when available. |

Mark evidence that does not apply or could not be obtained. For a documentation change, give the reviewer the link and formatting checks and the complete documentation diff.

## Selecting and verifying the SDK

Managed mods target different Kiln releases and mod API versions because their features and tested runtime support differ. Read the affected project’s pin, manifest and build instructions first.

- **Maintenance.** Build against the existing pin. Keep other mods on their own pins.
- **Feature or upgrade.** Identify the selected SDK and minimum mod API before implementation. Obtain owner authorisation for a pin change and document the API or capability that requires it.
- **Latest-SDK compatibility.** Use the repository’s [compatibility CI policy](KILN-SDK-COMPATIBILITY.md) for SDK selection, isolation and provenance. A successful smoke test establishes compilation and packaging for that target. Gameplay acceptance and ordinary release checks remain separate.

Keep the hosted `kiln` MCP connector for general knowledge and API discovery. For exact-target checks, point a task-specific stdio client at the installed version’s executable and arguments. For example, with `KILN_SDK_VERSION` set to the selected version, the standalone server command is:

```bash
"${HOME}/.local/opt/kiln-sdk/${KILN_SDK_VERSION:?set the selected SDK version}/kiln" mcp --offline
```

This uses the versioned installation for the task without requiring a permanently registered `kiln-local` connector. Query `kiln_status` and `kiln_api` through the client. Check the bundle and mod API identity, exact signatures, minimum API and capability guards against the compilation target. Compare with build logs and package provenance where available. Verify runtime capability availability separately.

If the matching offline MCP is unavailable, record the missing bundle and use equivalent local evidence such as the selected SDK’s reference assemblies and XML documentation. If the target SDK itself is unavailable, record which compilation or compatibility claims remain unverified. Keep the chosen target explicit throughout the handover.

The [CLI worked example](CODEX-KILN-WORKFLOW.md) illustrates versioned tool setup and a mod-specific build. Follow the affected mod’s own procedures for implementation.
