---
layout: doc
title: Development & Testing
description: Build the code intelligence plugin, run the interactive MCP runner, execute tests and understand the GitHub workflows.
permalink: /development/
---

# Development & Testing

## Build

The repository contains the plugin, SDK and tests in one solution:

```bash
dotnet restore CodeIntelligence.slnx
dotnet build CodeIntelligence.slnx
```

Run the test suite:

```bash
dotnet test CodeIntelligence.slnx
```

The test project invokes the zsh MCP runner's `--test` mode so the plugin is exercised through the same JSON-RPC flow an MCP/LLM client uses.

## Interactive plugin runner

The single runner script in `scripts/` launches `aio-mcp --this` from the repository root and talks MCP over stdio:

```bash
scripts/runner.zsh
```

Interactive commands:

```text
actions                 List this plugin's capabilities, tools, file types and categories
tags list               List tags advertised by this plugin with counts and actions
tags find <text>        Search this plugin's tags
info                    Show plugin loading/lifecycle detail
schema <id>             Show full metadata and input schema for an action
invoke <id> [json]      Invoke any plugin capability, tool or file handler
invoke-all [json]       Invoke every action discovered for this plugin
probe                   Run every response scenario for the tokenisation capability
refresh                 Rebuild the plugin action catalog
```

The runner also exposes LLM-style discovery commands (`tools`, `search`, `tags <tag>`, `capability`, `skills`, `categories`, `file-types`, `plugin`, `raw`) and supports piping commands or pasting raw JSON-RPC request objects.

Useful options:

```bash
scripts/runner.zsh --test          # run scripted self-tests
scripts/runner.zsh --raw           # print full MCP result envelopes
scripts/runner.zsh --home <dir>    # use a specific AIO home
AIO_MCP="/path/to/aio-mcp" scripts/runner.zsh
```

The runner's `probe` command exercises the tokenisation capability across full tokenisation, range slices, ranged pagination, limit clamping, empty files/ranges, missing paths/files, outside-project paths and invalid argument shapes.

## Global plugin install

Install the built plugin globally into `~/.aiomcp/extensions/` with the helper script:

```bash
./scripts/install.sh
```

The script builds Release and runs `aio-mcp install modules/AioPlugin/Source/bin/Release/net10.0 --grant --trust`. Install from a published NuGet package with `./scripts/install.sh --nuget` (or `--nuget <version>`); the script downloads the package, extracts `lib/net10.0` and invokes `aio-mcp install`. This works with the current `aio-mcp` CLI, which does not yet resolve the `<code>nuget:</code>` reference prefix itself.

To install from any machine without cloning:

```bash
curl -fsSL https://raw.githubusercontent.com/aio-mcp/codeintelligence/main/scripts/install.sh | bash -s -- --nuget
```

The plugin package places `aio.plugin.json` next to the assembly under `lib/net10.0` in the NuGet package. The install can be verified with `get_platform_status` through an MCP client or by inspecting plugin diagnostics in `~/.aiomcp/logs/aio.log`.

## Local language plugins

To load a local language plugin project into Code Intelligence without publishing it to NuGet, set `CODE_INTELLIGENCE_LOCAL_PLUGINS` to the project, build-output folder, `.csproj` or DLL path:

```bash
CODE_INTELLIGENCE_LOCAL_PLUGINS="../codeintelligence-csharp" \
aio-mcp --plugin ./modules/AioPlugin/Source --project ./sample-project
```

Or configure `plugins["aio.code-intelligence"].settings.languagePlugins` in `aio.config`. See [Adding Language Support]({{ '/language-support/' | relative_url }}) for details.

## Direct CLI development commands

You can also drive the plugin directly through the AIO MCP CLI:

```bash
aio-mcp --this list-actions
aio-mcp --this list-actions --tag file.parse
aio-mcp --this list-actions --full
aio-mcp --this list-capabilities --tag file.read
aio-mcp --this call-action codeintelligence.file.tokens '{"path":"CodeIntelligence.slnx"}'
aio-mcp --this call-capability codeintelligence.file.tokens '{"path":"CodeIntelligence.slnx"}'
```

`aio-mcp --this` (or `--dev`) loads the current directory as a development plugin without installing it into `~/.aiomcp/extensions/`. Development plugins take precedence over installed plugins with the same identifier.

## Repository layout

| Path | Purpose |
|---|---|
| `modules/AioPlugin/Source` | AIO plugin entry point, capability and hidden tokeniser internals. |
| `modules/Sdk/Source` | Public syntax contribution contracts and `TokenKind`. |
| `scripts/runner.zsh` | Interactive MCP runner and self-test script. |
| `tests/AioMcp.Plugins.CodeIntelligence.Tests` | xUnit test wrapper around the runner. |
| `docs/` | Jekyll documentation site published to GitHub Pages. |
| `.github/workflows` | CI, Pages deployment and NuGet publishing workflows. |

## GitHub workflows

- **CI** (`.github/workflows/ci.yml`) restores, builds and packs `CodeIntelligence.slnx` in Release on pushes to `main` and pull requests.
- **Deploy Documentation** (`.github/workflows/pages.yml`) builds the Jekyll site from `docs/` and deploys it to GitHub Pages on changes to `docs/**` or the workflow.
- **Publish NuGet Packages** (`.github/workflows/publish-nuget.yml`) runs on GitHub releases, derives the package version from the release tag (for example `v1.2.0`), packs `CodeIntelligence.slnx` and publishes the `.nupkg` files to nuget.org through NuGet trusted publishing.

## Adding language contributors

See [Adding Language Support]({{ '/language-support/' | relative_url }}) for the `ISyntaxContributor` contract, registration methods and custom string reader guidance.
