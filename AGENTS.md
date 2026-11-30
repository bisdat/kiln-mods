# Agent Instructions — Kiln Mods

## Purpose

This repository contains independently maintained mods for Enshrouded using the Kiln mod loader.

These instructions apply to both ChatGPT and Codex. Read this file at the beginning of every new development session.

## Authoritative documentation

Before undertaking development work, read:

- [Codex and Kiln development workflow](docs/CODEX-KILN-WORKFLOW.md)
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

### Codex

- Perform all code implementation and associated documentation and test changes.
- Inspect the repository and existing implementation before making changes.
- Consult Kiln MCP for exact API signatures, supported features and capability guards.
- Create dedicated feature branches.
- Perform isolated builds, automated tests and package verification.
- Report implementation results, limitations and unresolved issues.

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
- API documentation: local, offline Kiln MCP server.

Reuse the existing environment. Do not recreate the container, reinstall dependencies or rebuild upstream Kiln unnecessarily.

Verify the current SDK and MCP versions when relevant. Historical versions in documentation are worked examples, not permanent pins.

Do not change unrelated mods' SDK pins.

### Starting Codex

From the host:

```bash
distrobox enter kiln-build
cd "$HOME/Projects/kiln-mods"
git status --short --branch
```

For investigation:

```bash
codex --sandbox read-only
```

For implementation:

```bash
codex --sandbox workspace-write --add-dir "$HOME/Downloads"
```

Follow the documented sandbox and approval configuration. Distrobox shares the host home directory and is not a security boundary.

## Development lifecycle

1. Investigate the requirement or defect.
2. Agree the proposed solution and acceptance criteria.
3. ChatGPT prepares the Codex implementation prompt.
4. Codex verifies repository state and creates a dedicated feature branch.
5. Codex consults Kiln MCP, implements changes and updates relevant documentation and tests.
6. Codex runs isolated builds, automated tests and `git diff --check`.
7. Codex produces and verifies an installable mod ZIP in `~/Downloads`.
8. The owner imports the package and performs gameplay acceptance testing.
9. Following acceptance and explicit authorisation, commit, push and open a PR.
10. ChatGPT independently reviews the actual implementation and CI results.
11. Resolve outstanding findings before an authorised merge, tag and release.
12. Verify successful publication.

Do not skip acceptance or review stages. Report any stage that cannot be completed.

## Kiln API and compatibility

- Use official Kiln SDK packages matching the intended API.
- Verify downloaded packages against official checksums.
- Consult Kiln MCP for exact API signatures and capability guards.
- Verify MCP bundle and API versions using `kiln_status` and `kiln_api`.
- Do not invent APIs, signatures or capabilities.
- Documentation describing a capability does not establish its runtime availability.
- Report unsupported functionality and TestKit limitations explicitly.
- Prefer established public APIs over internal implementation details.

## Implementation and packaging requirements

Keep changes focused on the agreed scope. Preserve existing behaviour unless a change is explicitly required.

Use the affected mod's documented build and test procedures. Prefer isolated builds over full repository or upstream builds.

For each implementation, report:

- Feature branch and files changed.
- Implementation summary.
- Relevant Kiln API and capability findings.
- Automated test and build results.
- Known limitations and untested scenarios.
- Absolute path to the installable ZIP.
- ZIP integrity verification and SHA-256 checksum.
- Package contents verification.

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

ChatGPT reviews actual implementation evidence, not merely Codex's summary.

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
