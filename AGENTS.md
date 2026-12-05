# Agent Instructions — Kiln Mods

## Purpose

This repository contains independently maintained mods for Enshrouded using the Kiln mod loader.

These instructions apply to both ChatGPT and Codex. Read this file at the beginning of every new development session.

## Authoritative documentation

Before undertaking development work, read:

- [Desktop development workflow and evidence handover](docs/DEVELOPMENT-WORKFLOW.md)
- [Codex CLI and Kiln worked example](docs/CODEX-KILN-WORKFLOW.md)
- [Kiln SDK compatibility](docs/KILN-SDK-COMPATIBILITY.md)
- The relevant mod's documentation and build instructions.

Repository documentation and current owner instructions take precedence over assumptions from previous conversations.

## Division of responsibilities

### ChatGPT

- Investigate issues and identify root causes.
- Review upstream Kiln changes and assess compatibility.
- Discuss requirements, architecture and acceptance criteria with the owner.
- Produce complete, copy-ready Codex implementation prompts.
- Independently review implementation diffs, automated tests and gameplay results.
- Provide corrective Codex prompts where necessary.
- Do not directly implement coding changes.

Use ChatGPT Work as the preferred interface for local repository and SDK investigation, diagnostics and independent technical review. Review the source changes, build outputs and test evidence in a session separate from implementation. Return findings to Codex for correction.

### Codex

Desktop Codex is the preferred implementation interface. Codex CLI remains supported.

- Perform all code implementation and associated documentation and test changes.
- Inspect the repository and existing implementation before making changes.
- Follow the [mandatory development workflow](#mandatory-development-workflow) for Kiln-dependent work.
- Create a dedicated branch for every implementation task. Use an isolated worktree unless the owner explicitly approves an exception for that task. Preserve existing local work.
- Perform isolated builds, automated tests and package verification.
- Report implementation results, limitations and unresolved issues. Prepare GitHub submissions when authorised.

### Repository owner

- Approve requirements and material scope changes.
- Perform in-game acceptance testing.
- Authorise repository publication, merges, tags and releases.
- Authorise any interaction that writes to upstream or third-party repositories.

## Development environment

- Host: Bazzite Linux.
- Build container: existing Distrobox `kiln-build`.
- Local repository: `~/Projects/kiln-mods`.
- Temporary files and test packages: `~/Downloads`.
- Managed build environment: .NET 10 SDK.
- Versioned Kiln SDK tools: `~/.local/opt/kiln-sdk/`.
- API documentation: official Kiln references below and the local, offline Kiln MCP server for version-specific checks.

Run all local development builds inside the existing `kiln-build` Distrobox. Use the verified toolchain and the affected mod’s documented procedures. Host OS changes and tool installation, upgrades or replacement require owner authorisation. Do not recreate the container, reinstall dependencies or rebuild upstream Kiln unnecessarily.

Verify the current SDK and MCP versions when relevant. Historical versions in documentation are worked examples, not permanent pins.

Do not change unrelated mods' SDK pins.

### Starting Codex CLI (fallback)

From the host:

```bash
distrobox enter kiln-build
```

For investigation:

```bash
codex --sandbox read-only
```

For implementation, set `TASK_WORKTREE` to the absolute path of the dedicated task worktree inside `kiln-build`. Enter it and inspect the worktree root, current branch and local changes:

```bash
cd -- "${TASK_WORKTREE:?set the task worktree path}" &&
    git rev-parse --show-toplevel &&
    git status --short --branch
```

Confirm the printed root and branch match the assigned task and account for any local changes. Once confirmed, launch the CLI from that same shell and directory:

```bash
codex --sandbox workspace-write --add-dir "$HOME/Downloads"
```

Request access scoped to the task when a write is blocked. Preserve the sandbox and approval settings. Distrobox shares the host home directory and is not a security boundary.

## Development lifecycle

Follow the [development lifecycle](docs/DEVELOPMENT-WORKFLOW.md#development-lifecycle). Agree requirements and acceptance criteria with the owner before implementation. Before owner gameplay acceptance, follow the [independent review requirements](#independent-review) for the worktree. Codex corrects findings and provides updated evidence for review.

For gameplay changes, owner acceptance of the installable ZIP and explicit submission authorisation precede commit, push and PR creation. Documentation-only work normally requires review and submission authorisation without gameplay testing. Independently review the actual PR changes and CI results, and resolve findings before an authorised merge, tag or release. Publish the exact approved, gameplay-tested artifacts and verify downloaded release assets against the approved SHA-256 checksums.

Do not skip acceptance or review stages. Report any stage that cannot be completed.

## Official Kiln development references

The official Kiln agent skill is installed at `~/.codex/skills/kiln-modding/SKILL.md`. Supporting documentation is available under `~/.codex/skills/kiln-modding/references/`.

- [Official Kiln agent skill](https://frostdev.io/kiln/agents)
- [Official Kiln MCP server](https://frostdev.io/kiln/mcp)

### Mandatory development workflow

For all Kiln-dependent development, compatibility investigations and API reviews:

1. Read and apply the official kiln-modding skill.
2. Use the hosted official Kiln MCP for general knowledge and API discovery when available.
3. Verify exact API signatures, supported features, capability guards and minimum supported API versions. Do not invent APIs, signatures or capabilities.
4. Consult official examples, thread-safety requirements and lifecycle contracts.
5. Review relevant release notes and known limitations. Report unsupported functionality and TestKit limitations explicitly.
6. Cross-check documentation and MCP findings against the project's pinned SDK and installed runtime.
7. Prefer supported public Kiln APIs over private game mechanisms and internal implementation details.
8. Distinguish static source evidence, automated tests and actual gameplay verification.

### Version compatibility

Select the SDK per task. Maintain an existing mod on its pin unless an authorised change requires an upgrade. Identify the selected SDK for each new feature or compatibility investigation. Verify APIs and capability guards with the matching offline MCP or equivalent local SDK evidence. Where available, compare the MCP bundle identity, compilation SDK and package provenance. Report an unavailable target SDK or matching MCP and the resulting evidence gap. Never silently substitute a version or upgrade mods collectively.

Do not assume that an API documented by the latest skill or MCP server exists in the project's pinned SDK. Documentation describing a capability does not establish its runtime availability.

The pinned SDK, runtime capability checks and verified game-build compatibility remain authoritative for implementation and packaging. Report any discrepancy between documentation, SDK and runtime behaviour.

Use official Kiln SDK packages matching the intended API and verify downloaded packages against official checksums. For the local, offline MCP server, verify the bundle and API versions using `kiln_status` and `kiln_api`.

### Tooling and restrictions

- Use the existing `kiln-build` Distrobox described under [Development environment](#development-environment).
- Verify that the skill and official MCP server are accessible before beginning substantial Kiln API investigations. If either is unavailable, report the limitation and use verified pinned documentation and source instead.
- Do not automatically install, update or reconfigure tooling without approval.
- Do not use MCP deployment or hot-reload operations without explicit authorisation.
- Do not use MCP-generated API requests to submit upstream issues automatically. The [upstream and third-party repository restrictions](#upstream-and-third-party-repositories) apply to all such requests.

The official skill supplements the instructions in AGENTS.md, including independent review, gameplay acceptance, repository restrictions and release-authorisation requirements.

## Implementation and packaging requirements

Keep changes focused on the agreed scope. Preserve existing behaviour unless a change is explicitly required.

Use the affected mod's documented build and test procedures. Run `git diff --check` and produce and verify the installable ZIP in `~/Downloads` for package changes. Prefer isolated builds over full repository or upstream builds.

For each implementation, report:

- Worktree path, branch, base commit, implementation commit when available, changed files and working tree status.
- Implementation summary.
- Relevant Kiln API and capability findings.
- Automated test and build results.
- Known limitations and untested scenarios.
- If the task produces a package, report the absolute ZIP path, verified contents, integrity check result and SHA-256 checksum.

Do not package Kiln runtime assemblies within mod ZIPs.

Do not claim gameplay PASS based on compilation or automated tests.

## Repository and safety restrictions

- Preserve existing local changes and unrelated work.
- Do not reset or clean a dirty working tree.
- Do not perform destructive Git operations.
- Do not broaden the agreed implementation scope without approval.
- Do not modify unrelated mods or tooling.
- Do not commit credentials or authentication files.
- Do not modify world saves.
- Do not automatically deploy mods to active Kiln profiles.
- Do not automatically launch Enshrouded.
- Do not commit, push or open PRs without authorisation at the appropriate development stage.
- Leave maintainer edits disabled on PRs to the owner’s kiln-mods repository wherever the option applies.
- Do not merge, tag or publish releases without explicit authorisation.

### Upstream and third-party repositories

Upstream Kiln and all third-party repositories are strictly read-only unless the owner explicitly authorises a specific write operation.

Without that authorisation, never:

- Post comments.
- Create or modify issues.
- Create or modify pull requests.
- Push commits or branches.
- Modify repository settings.

Approval to modify this repository does not constitute approval to modify upstream repositories.

## Independent review

ChatGPT Work is the preferred interface for independent review. Whichever interface the reviewer uses, conduct worktree and PR reviews in a session separate from implementation. Inspect the implementation worktree and actual Git diff. Use the handover to locate SDK evidence, regression tests, build logs, package provenance, ZIP contents, integrity results and SHA-256 checksums where available.

Review:

- Compliance with agreed requirements.
- API correctness and compatibility.
- Correctness of runtime capability guards.
- Regression risks and unintended changes.
- Test coverage and actual test results.
- Package contents and release readiness.
- Outstanding limitations and gameplay acceptance results.

Where corrections are necessary, provide another focused Codex prompt.

## Session continuity

At the beginning of a new session:

1. Read this file and the referenced documentation.
2. Establish the current repository, branch, release and relevant SDK state.
3. Review outstanding PRs or issues relevant to the task.
4. Do not assume historical version numbers or unresolved issues are still current.
5. Continue using the documented division of responsibilities.

The repository is the authoritative source of project state. Conversation history is supplementary.

## Final reporting

Clearly distinguish verified facts, assumptions, limitations and untested behaviour.

Never claim that a change was implemented, tested, merged or published unless there is evidence confirming that outcome.
