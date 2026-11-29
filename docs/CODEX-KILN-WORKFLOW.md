# Local development: Distrobox + Codex + Kiln MCP

Validated with Survival QoL v0.2.5 (PR #84), Kiln dev.31.31 / API 0.2.28 and Codex CLI 0.172.0 on Bazzite/Proton. All 12 gameplay acceptance checks passed. Treat these versions as a worked example, not a permanent pin for every mod.

## Environment and one-time setup

From the Bazzite host:

```bash
distrobox enter kiln-build
```

Run the remaining commands inside that container. Use the existing .NET 10 SDK, Node/npm, Python 3, git and curl. The shared home directory makes the source and test ZIPs available on the host. Do not use the container as a security boundary: it shares the user's files.

```bash
mkdir -p "$HOME/Projects" "$HOME/Downloads"
git clone https://github.com/bisdat/kiln-mods.git "$HOME/Projects/kiln-mods"
# If already cloned, do not clone again.
npm install --global --prefix "$HOME/.local" @openai/codex@latest
export PATH="$HOME/.local/bin:$PATH"
codex --version
dotnet --version
```

Add the PATH export to the interactive shell startup file if needed. Sign into Codex with your ChatGPT account on first launch. Never commit authentication files.

### Install the versioned Kiln MCP tools

Choose the official release matching the intended SDK; this example uses dev.31.31. Download the CLI and data bundle, verify both, and install without touching the game:

```bash
(
set -euo pipefail
VERSION=0.2.0-dev.31.31
SDK="$HOME/.local/opt/kiln-sdk/$VERSION"
BASE="https://github.com/frostdev-ops/kiln/releases/download/v$VERSION"
mkdir -p "$SDK"
cd "$SDK"
curl -fL --retry 3 "$BASE/SHA256SUMS" -o SHA256SUMS
for file in "kiln-$VERSION-linux-x86_64" "kiln-mcp-data-$VERSION.zip"; do
    curl -fL --retry 3 "$BASE/$file" -o "$file"
    awk -v f="$file" '$2 == f || $2 == "*" f {print}' SHA256SUMS > .checksum
    test -s .checksum
    sha256sum -c .checksum
done
rm .checksum
install -m 755 "kiln-$VERSION-linux-x86_64" kiln
./kiln --version
)
```

The MCP bundle supplies documentation, not the managed build dependencies. The repository build scripts acquire the required official SDK/API packages separately and verify their checksums; do not bypass missing checksum entries. No upstream Kiln rebuild is needed for the isolated Survival QoL build.

Register the local stdio server:

```bash
SDK="$HOME/.local/opt/kiln-sdk/0.2.0-dev.31.31"
codex mcp add kiln -- "$SDK/kiln" mcp --offline
codex mcp list
```

If an entry already exists, inspect it and remove/re-add it when changing SDK versions (`codex mcp remove kiln`). Check the server's reported bundle version and API via `kiln_status` and `kiln_api`. Local dev.31.31 advertised 22 tools. The documentation and catalogue queries passed; capability reference data does not establish actual runtime capability availability.

## Start a session

Always start at the local repository, not the SDK folder.

```bash
distrobox enter kiln-build
cd "$HOME/Projects/kiln-mods"
git status --short --branch
# If clean and ready to start new work:
git switch main
git pull --ff-only
```

For investigation:

```bash
codex --sandbox read-only
```

For implementation:

```bash
codex --sandbox workspace-write --add-dir "$HOME/Downloads"
```

Use `/status` and `/permissions` to inspect the session. Preserve unrelated work, and create a dedicated feature branch for each change. Do not reset or clean a dirty tree.

## Persistent approval settings

Edit the existing user-level `~/.codex/config.toml` (or the equivalent under CODEX_HOME), retaining the MCP entry and other settings. To suppress shell escalation prompts while retaining sandboxing:

```toml
approval_policy = "never"
sandbox_mode = "workspace-write"

[sandbox_workspace_write]
writable_roots = ["/home/clive/Downloads"]
network_access = true
```

Replace the example path with the absolute path to your Downloads directory. Merge keys into existing tables rather than duplicating them. Network access is useful for SDK/NuGet restore and Git fetch but is broader permission; leave it false if not needed. Restart Codex. Session equivalent: `codex --sandbox workspace-write --ask-for-approval never --add-dir "$HOME/Downloads"` (network access still follows config). Never means no escalation prompts, not automatic approval: blocked operations remain blocked, including protected Git metadata or external writes depending on the sandbox. Use the terminal yourself for blocked operations, or keep approval_policy = "on-request" and allow specific command prefixes instead.

For narrow persistent exceptions, select the persistent allow option when Codex offers it, or edit `~/.codex/rules/default.rules`:

```python
prefix_rule(pattern=["git", "status"], decision="allow")
prefix_rule(pattern=["git", "log"], decision="allow")
prefix_rule(pattern=["git", "diff"], decision="allow")
```

These matching commands can run outside the sandbox without prompting. Review each suggested prefix. Do not broadly allow ["git"], force pushes, destructive resets, or arbitrary shell wrappers. Rules and approval settings are user-local, not committed. Connected GitHub/MCP tools may have separate approvals. Avoid danger-full-access or bypassing both approvals and sandbox; Distrobox shares the host home directory.

## Development loop

1. Discuss requirements and acceptance criteria with ChatGPT. Give Codex the agreed task and restrictions; require Kiln MCP lookups for exact APIs and capability guards.
2. Codex inspects existing code, creates a feature branch, implements the change, updates docs/tests and runs isolated builds. Keep other mods' SDK pins unchanged unless explicitly required.
3. Run relevant contract tests and compilation/lint checks. For Survival QoL:
   ```bash
   python3 -m unittest discover -s tests/survival-qol -p 'test_*.py' -v
   dotnet run --project tests/survival-qol/DepletionMathTests/DepletionMathTests.csproj -c Release
   bash scripts/build.sh SurvivalQoL
   git diff --check
   ```
   Use each other mod's own documented build path. TestKit limitations must be reported, not hidden by invented APIs.
4. Produce the installable ZIP in `~/Downloads`. Survival QoL builds under `bin/Release`; for the worked example:
   ```bash
   cp bin/Release/survival-qol-0.2.5.zip "$HOME/Downloads/"
   unzip -t "$HOME/Downloads/survival-qol-0.2.5.zip"
   sha256sum "$HOME/Downloads/survival-qol-0.2.5.zip"
   ```
   Use the actual project version. Verify DLL/manifest contents and exclude Kiln runtime assemblies. Report the absolute ZIP path, hash, branch, files changed, build/test results and limitations.
5. The owner imports the ZIP into Kiln Library, selects the new version in the active profile and performs gameplay acceptance. No automatic game launch, active-profile deployment or save edits.
6. Once accepted, commit/push to our repository and open a PR only when authorised. Record actual PASS/FAIL results and untested scenarios. Independent review and CI precede merge, tag and release. A matching Survival QoL tag triggers its packaging/release workflow. Do not claim publication until verified.

## Standing agent restrictions

Read upstream Kiln and third-party repositories as needed, but never comment, open issues/PRs, push or otherwise write there without explicit owner approval. Never push to our own repository, merge, tag or publish without authorisation either. Preserve existing local changes; do not alter world saves, active profiles or unrelated mods. Prefer isolated builds in kiln-build. Ask before material changes in scope. Do not claim gameplay PASS from automated tests.

## References

- [Kiln MCP guide](https://github.com/frostdev-ops/kiln/blob/v0.2.0-dev.31.31/docs/kiln/modding/mcp.md)
- [Codex configuration reference](https://developers.openai.com/codex/config-reference)
- [Codex command rules](https://developers.openai.com/codex/rules)
- [SDK compatibility](KILN-SDK-COMPATIBILITY.md)
