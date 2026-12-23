<div align="center">

<img src="https://raw.githubusercontent.com/aio-mcp/code-intelligence/main/docs/assets/images/logo.svg" width="400" alt="AIO Code Intelligence" />

### Language-aware code intelligence for AIO MCP

[![Build](https://github.com/aio-mcp/code-intelligence/actions/workflows/ci.yml/badge.svg)](https://github.com/aio-mcp/code-intelligence/actions/workflows/ci.yml)
[![NuGet Plugin](https://img.shields.io/nuget/v/AioMcp.Plugins.CodeIntelligence?label=AioMcp.Plugins.CodeIntelligence&logo=nuget&color=004880)](https://www.nuget.org/packages/AioMcp.Plugins.CodeIntelligence)
[![NuGet SDK](https://img.shields.io/nuget/v/AioMcp.Plugins.CodeIntelligence.Sdk?label=AioMcp.Plugins.CodeIntelligence.Sdk&logo=nuget&color=004880)](https://www.nuget.org/packages/AioMcp.Plugins.CodeIntelligence.Sdk)
[![Docs](https://img.shields.io/badge/docs-aio--mcp.github.io%2Fcode--intelligence-0f766e?logo=readthedocs&logoColor=white)](https://aio-mcp.github.io/code-intelligence/)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)

[Documentation](https://aio-mcp.github.io/code-intelligence/) · [Adding Language Support](https://aio-mcp.github.io/code-intelligence/language-support/) · [Tokenisation](https://aio-mcp.github.io/code-intelligence/tokenisation/) · [Grammar](https://aio-mcp.github.io/code-intelligence/grammar/) · [Symbols](https://aio-mcp.github.io/code-intelligence/symbols/) · [Editing](https://aio-mcp.github.io/code-intelligence/editing/) · [Development](https://aio-mcp.github.io/code-intelligence/development/) · [AIO MCP](https://aio-mcp.github.io/core/)

</div>

---

AIO Code Intelligence is an [AIO MCP](https://aio-mcp.github.io/core/) plugin that exposes non-allocating lexical tokenisation of project source files to the model and provides a small SDK for language plugins to describe their syntax.

The tokeniser lives inside the plugin and stays hidden from plugin authors. Language support is contributed through the public SDK by registering keywords, string delimiters, custom string readers, line comments and block comments.

## Packages

| Package | Type | Description |
|---|---|---|
| [**AioMcp.Plugins.CodeIntelligence**](https://www.nuget.org/packages/AioMcp.Plugins.CodeIntelligence) | AIO MCP plugin | The code intelligence plugin: tokenisation capability, hidden tokeniser, syntax rule snapshots and range/pagination support. |
| [**AioMcp.Plugins.CodeIntelligence.Sdk**](https://www.nuget.org/packages/AioMcp.Plugins.CodeIntelligence.Sdk) | Library | Public contracts for language plugins: `ISyntaxContributor`, `ISyntaxRegistration`, `CustomStringReader` and `TokenKind`. |
| [**AioMcp.Plugins.CodeIntelligence.Framework.Sdk**](https://www.nuget.org/packages/AioMcp.Plugins.CodeIntelligence.Framework.Sdk) | Library | Public contracts for framework plugins: `IFrameworkContributor`, framework knowledge/engineering standards, detection rules, skills and capabilities registered through `builder.AddFramework(...)`. |

Language plugins reference the SDK while building:

```bash
dotnet add package AioMcp.Plugins.CodeIntelligence.Sdk
```

## Install globally

Install the plugin once as a global AIO MCP plugin and use it from every project — no project-level package reference or scripts are required:

```bash
dotnet tool install --global AIO.Core

aio-mcp install nuget:AioMcp.Plugins.CodeIntelligence@1.2.0 --grant --trust
```

The `aio-mcp` CLI downloads the NuGet package, resolves its dependencies and installs the payload into `~/.aiomcp/extensions/aio.code-intelligence/`. The plugin is loaded automatically for every project.

Language modules such as [AIO Code Intelligence — C#](https://github.com/aio-mcp/codeintelligence-csharp) are separate global AIO plugins that depend on `aio.code-intelligence`:

```bash
aio-mcp install nuget:AioMcp.Plugins.CodeIntelligence.CSharp@1.1.0 --grant --trust
```

## What it does

- **Non-allocating tokeniser** — scans `ReadOnlySpan<char>` source into compact 8-byte tokens without heap allocations on the hot path.
- **String and comment aware** — strings, line comments, block comments and documentation comments are consumed before identifiers, so keyword-like text inside them is never keywordised.
- **Language support SDK** — plugins register exact keywords to `TokenKind` values, string delimiters, custom prefixed string readers, comment rules, declarative grammar rules and file extension handlers.
- **Framework SDK** — framework plugins implement `IFrameworkContributor` to contribute detection rules, framework knowledge and engineering standards, skills and capabilities (for example React component creation); `builder.AddFramework(contributor)` publishes the framework category, skills and capabilities, while project profiles and `codeintelligence.framework.knowledge` surface detected frameworks, standards and recommended skills.
- **LLM plugin-authoring guidance** — `codeintelligence.plugin.authoring` plus the just-in-time `codeintelligence-plugin-authoring` and `codeintelligence-framework-authoring` skills explain the complete public API and testing workflow, and enforce that plugins never introduce custom tokenisers, lexers, AST parsers, edit engines or framework parsers; missing SDK functionality must be reported to the user.
- **Broad syntax support** — standard strings, template/backtick strings, verbatim/raw/prefixed strings, custom block comments and custom string-reader delegates.
- **Range and pagination** — models can request character ranges and token pages with absolute file offsets, and narrow follow-up calls using returned token positions.
- **Authoritative coding ownership** — declares CodeIntelligence as the primary coding interface through capability/category metadata and a `codeintelligence.project.profile` context provider that supplies ownership guidance plus the detected language/technology stack (frameworks, runtime/SDK versions, build systems, project files and conventions) to AIO MCP workflow gates.
- **Tag-based capability discovery** — exposed as the tagged capability `codeintelligence.file.tokens` (`file.read`, `file.parse`, `tokens`) rather than adding another standalone MCP tool to the list.
- **No plugin-to-tokeniser leakage** — the tokeniser, keyword registry and syntax snapshots are internal; plugins only implement SDK interfaces.

## Adding language support

Implement `ISyntaxContributor` and register rules through the system-provided `ISyntaxRegistration`:

```csharp
using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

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
        registration.RegisterBlockComment("'''", "'''");
    }
}
```

Custom readers handle prefixed string forms:

```csharp
registration.RegisterStringType('"');
registration.AddCustomStringReader("$\"");
registration.AddCustomStringReader("@\"", ReadVerbatimString);

static int ReadVerbatimString(ReadOnlySpan<char> source, int contentStart)
{
    var index = contentStart;
    while (index < source.Length)
    {
        if (source[index] == '"')
        {
            if (index + 1 < source.Length && source[index + 1] == '"')
            {
                index += 2;
                continue;
            }

            return index + 1;
        }

        index++;
    }

    return index;
}
```

See the [Adding Language Support guide](https://aio-mcp.github.io/code-intelligence/language-support/) for the full registration API, token kinds, custom reader contract and testing workflow.

## Tokenisation capability

Capability id: `codeintelligence.file.tokens`

Tags: `file.read`, `file.parse`, `tokens`

Arguments:

| Argument | Type | Description |
|---|---|---|
| `path` | string, required | Project-relative path or absolute path inside the project root. |
| `start` | integer, optional | Inclusive character offset where tokenisation starts. |
| `end` | integer, optional | Exclusive character offset where tokenisation ends. |
| `offset` | integer, optional | Zero-based token index to start returning from. |
| `limit` | integer, optional | Maximum tokens to return. Defaults to `500`, max `2000`. |

The capability returns tokens with `kind`, absolute `start`, absolute `end` and `text`, plus range, total/returned counts and `hasMore`.

See the [Tokenisation reference](https://aio-mcp.github.io/code-intelligence/tokenisation/) for full metadata, token kinds, validation error codes and internal optimisations.

## Symbol capabilities

Grammar contributors classify AST declarations with `AstNodeType` (functions, methods, procedures, classes, interfaces, structs, enums, records and more). Two tagged capabilities use those node types:

- **`codeintelligence.symbol.search`** — wildcard/substring symbol search filtered by kind and project path; requires at least one narrowing filter (`query`, `kind` or `path`).
- **`codeintelligence.symbol.read`** — full source retrieval for a function, method, procedure, class or other symbol, automatically including a directly preceding comment block as context.
- **`codeintelligence.code.edit`** — targeted edits: rename symbols with project dependency lookup, add methods, inspect/add/edit/rename/delete parameters, and replace full symbol blocks with optional comment context. Requires a registered `IFileExtensionHandler` matching the target file; otherwise it returns guidance and asks whether to create one.

See the [Editing guide](https://aio-mcp.github.io/code-intelligence/editing/) for edit operations and `IFileExtensionHandler` patterns.

See the [Symbols guide](https://aio-mcp.github.io/code-intelligence/symbols/) for arguments, result shapes and grammar-authoring conventions.

## Local language plugins

Language plugins can be tested locally without publishing them to NuGet. Point Code Intelligence at a local project/output directory via `CODE_INTELLIGENCE_LOCAL_PLUGINS` or `plugins["aio.code-intelligence"].settings.languagePlugins`. Paths may be a project directory, build output, `.csproj` or DLL. See the [Adding Language Support guide](https://aio-mcp.github.io/code-intelligence/language-support/) for details.

## Develop and test

Build the solution:

```bash
dotnet build CodeIntelligence.slnx
```

Run the tests:

```bash
dotnet test CodeIntelligence.slnx
```

Run the interactive plugin runner from the repository root:

```bash
scripts/runner.zsh
```

Useful interactive commands:

```text
actions                 List this plugin's capabilities, tools, file types and categories
tags list               List tags advertised by this plugin
tags find <text>        Search plugin tags
schema <id>             Show full metadata and input schema for an action
invoke <id> [json]      Invoke any plugin capability, tool or file handler
invoke-all [json]       Invoke every action discovered for this plugin
probe                   Run every response scenario for the tokenisation capability
```

Run the runner's scripted self-tests directly:

```bash
scripts/runner.zsh --test
```

The runner launches `aio-mcp --this` from the repository root and speaks MCP over stdio like a client/LLM. Set `AIO_MCP` to point at a specific CLI binary if needed:

```bash
AIO_MCP="/path/to/aio-mcp" scripts/runner.zsh
```

Dev CLI commands are also available directly:

```bash
aio-mcp --this list-actions
aio-mcp --this list-actions --tag file.parse
aio-mcp --this call-action codeintelligence.file.tokens '{"path":"CodeIntelligence.slnx"}'
```

See the [Development & Testing guide](https://aio-mcp.github.io/code-intelligence/development/) for the runner, test project and GitHub workflows.

## Repository layout

| Path | Purpose |
|---|---|
| `modules/AioPlugin/Source` | AIO MCP plugin entry point, tokenisation capability and hidden tokeniser. |
| `modules/Sdk/Source` | Public language-support SDK contracts and `TokenKind`. |
| `scripts/runner.zsh` | Interactive MCP runner and self-test script. |
| `tests/` | xUnit test wrapper for the runner self-tests. |
| `docs/` | Jekyll documentation site. |
| `.github/workflows/` | CI, GitHub Pages and NuGet publishing workflows. |

## Documentation

- [Introduction](https://aio-mcp.github.io/code-intelligence/)
- [Adding Language Support](https://aio-mcp.github.io/code-intelligence/language-support/)
- [Tokenisation](https://aio-mcp.github.io/code-intelligence/tokenisation/)
- [Grammar](https://aio-mcp.github.io/code-intelligence/grammar/)
- [Symbols](https://aio-mcp.github.io/code-intelligence/symbols/)
- [Editing](https://aio-mcp.github.io/code-intelligence/editing/)
- [Development & Testing](https://aio-mcp.github.io/code-intelligence/development/)
- [AIO MCP Documentation](https://aio-mcp.github.io/core/)

## Contributing

Issues and pull requests are welcome. Language support should generally be contributed as language plugins using the SDK contracts; changes here should keep the tokeniser, SDK and core plugin small and domain-agnostic.
