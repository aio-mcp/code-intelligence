---
layout: doc
title: Introduction
description: AIO Code Intelligence adds non-allocating lexical tokenisation and language syntax support to AIO MCP.
permalink: /
---

# AIO Code Intelligence

AIO Code Intelligence is an [AIO MCP](https://aio-mcp.github.io/core/) plugin that exposes source-file tokenisation to the model and provides a small SDK for language plugins to describe their syntax.

The tokeniser lives inside this plugin and stays hidden from plugin authors. Language plugins only register the rules they need through the SDK: keywords, string delimiters, custom string readers, line comments and block comments.

## What is included

| Package | Project | Purpose |
|---|---|---|
| `AioMcp.Plugins.CodeIntelligence` | `modules/AioPlugin/Source` | AIO MCP plugin and hidden tokeniser implementation. |
| `AioMcp.Plugins.CodeIntelligence.Sdk` | `modules/Sdk/Source` | Public contracts for `ISyntaxContributor`, `ISyntaxRegistration`, `CustomStringReader` and `TokenKind`. |

Today the plugin exposes one model-facing capability:

- **`codeintelligence.file.tokens`** — tokenises a project file with absolute character offsets, character-range support and token pagination. It is discovered through tags (`file.read`, `file.parse`, `tokens`) rather than being injected into the MCP tool list.

Tokenisation is designed to be non-allocating: source text is scanned as a `ReadOnlySpan<char>`, token rules compile into immutable snapshots, and tokens are compact 8-byte offset structs.

## Install globally

Install the plugin once into the global AIO MCP extensions directory and use it from every project:

```bash
dotnet tool install --global AIO.Core
git clone https://github.com/aio-mcp/codeintelligence.git
cd codeintelligence
./scripts/install.sh
```

The installer builds Release and runs `aio-mcp install modules/AioPlugin/Source/bin/Release/net10.0 --grant --trust` into `~/.aiomcp/extensions/`. Published NuGet builds can also be installed with `./scripts/install.sh --nuget`.

Language modules are separate global AIO plugins that depend on `aio.code-intelligence`. For example, install the [C# language module](https://github.com/aio-mcp/codeintelligence-csharp) globally with `curl -fsSL https://raw.githubusercontent.com/aio-mcp/codeintelligence-csharp/main/scripts/install.sh | bash -s -- --nuget`.

## Adding language support

Language support is contributed through `ISyntaxContributor`. A language plugin receives an `ISyntaxRegistration` surface during registration and calls methods such as:

```csharp
public sealed class PythonSyntaxContributor : ISyntaxContributor
{
    public void RegisterTokenKinds(ISyntaxRegistration registration)
    {
        registration.When("def", TokenKind.KeywordDef);
        registration.When("class", TokenKind.KeywordClass);
        registration.When("import", TokenKind.KeywordImport);
        registration.RegisterStringType('"');
        registration.RegisterStringType('\'');
        registration.RegisterLineComment("#");
    }
}
```

The full contract, examples and custom reader details are in [Adding Language Support]({{ '/language-support/' | relative_url }}).

## Quick start

Build the plugin and SDK:

```bash
dotnet build CodeIntelligence.slnx
```

Run the interactive plugin runner from this repository:

```bash
scripts/runner.zsh
```

Useful runner commands:

```text
actions
tags list
schema codeintelligence.file.tokens
invoke codeintelligence.file.tokens '{"path":"CodeIntelligence.slnx","limit":10}'
probe
```

The runner speaks MCP over stdio to `aio-mcp --this` and isolates its own temporary AIO home directory.

## Documentation

- [Adding Language Support]({{ '/language-support/' | relative_url }}) — implement `ISyntaxContributor` and register syntax rules.
- [Tokenisation]({{ '/tokenisation/' | relative_url }}) — token kinds, capability arguments, ranges and internal optimisations.
- [Grammar]({{ '/grammar/' | relative_url }}) — declarative grammar rules, AST nodes, aliases and node builders.
- [Symbols]({{ '/symbols/' | relative_url }}) — semantic node types, wildcard symbol search and full-symbol retrieval with comment context.
- [Editing]({{ '/editing/' | relative_url }}) — targeted rename/add/parameter/body edits, dependency lookup and file extension handlers.
- [Development & Testing]({{ '/development/' | relative_url }}) — build, run the plugin runner, tests and workflows.
- [AIO MCP Documentation](https://aio-mcp.github.io/core/) — the host platform, plugin loading, capabilities and installation.
