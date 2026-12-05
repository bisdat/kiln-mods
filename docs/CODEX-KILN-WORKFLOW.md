# Codex CLI and Kiln MCP worked example

For current desktop setup, task-specific SDK selection and approval gates, follow the [development workflow](DEVELOPMENT-WORKFLOW.md). The CLI remains available as a fallback.

Validated with Survival QoL v0.2.5 (PR #84), Kiln dev.31.31 / API 0.2.28 and Codex CLI 0.172.0 on Bazzite/Proton. All 12 gameplay acceptance checks passed. Treat these versions as a worked example, not a permanent pin for every mod.

## Historical one-time setup

The following commands record the original setup. Use the existing verified tools for routine work. Installation or reconfiguration requires owner authorisation.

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

Use the [task-specific offline MCP procedure](DEVELOPMENT-WORKFLOW.md#selecting-and-verifying-the-sdk) with the installed bundle. Local dev.31.31 advertised 22 tools in this example. Its documentation and catalogue queries passed. Runtime capability availability still requires verification.

## Start a CLI session

Enter `kiln-build` before launching the CLI.

For investigation:

```bash
codex --sandbox read-only
```

For every implementation task, use a dedicated branch. An exception to worktree isolation requires an explicit owner decision for that task. Follow the [CLI launch instructions](../AGENTS.md#starting-codex-cli-fallback) to verify the task worktree path, branch and status, then launch Codex there.

Use `/status` and `/permissions` to inspect the session. Preserve unrelated work. Do not reset or clean a dirty tree.

Keep the existing sandbox and approval settings. Request scoped access for a blocked write. The shared home directory makes broad access particularly sensitive.

## Survival QoL build and package example

1. Run relevant contract tests and compilation/lint checks. For Survival QoL:
   ```bash
   python3 -m unittest discover -s tests/survival-qol -p 'test_*.py' -v
   dotnet run --project tests/survival-qol/DepletionMathTests/DepletionMathTests.csproj -c Release
   bash scripts/build.sh SurvivalQoL
   git diff --check
   ```
   Use each other mod's own documented build path. TestKit limitations must be reported, not hidden by invented APIs.
2. Produce the installable ZIP in `~/Downloads`. Survival QoL builds under `bin/Release`; for the worked example:
   ```bash
   cp bin/Release/survival-qol-0.2.5.zip "$HOME/Downloads/"
   unzip -t "$HOME/Downloads/survival-qol-0.2.5.zip"
   sha256sum "$HOME/Downloads/survival-qol-0.2.5.zip"
   ```
   Use the actual project version. Verify DLL/manifest contents and exclude Kiln runtime assemblies. Report the absolute ZIP path, hash, branch, files changed, build/test results and limitations.

Hand the verified package to the reviewer and owner using the [development lifecycle](DEVELOPMENT-WORKFLOW.md#development-lifecycle). For this example, the owner imports the ZIP into Kiln Library and selects its version in the active profile. A matching Survival QoL tag triggers its packaging/release workflow. Check the planned asset source and checksum before authorising the tag.

## References

- [Kiln MCP guide](https://github.com/frostdev-ops/kiln/blob/v0.2.0-dev.31.31/docs/kiln/modding/mcp.md)
- [Codex configuration reference](https://developers.openai.com/codex/config-reference)
- [Codex command rules](https://developers.openai.com/codex/rules)
- [SDK compatibility](KILN-SDK-COMPATIBILITY.md)
