---
layout: doc
title: Adding Language Support
description: Implement ISyntaxContributor and register keywords, strings, custom readers and comments with the AIO Code Intelligence SDK.
permalink: /language-support/
---

# Adding Language Support

Language plugins enrich the tokeniser without touching its internals. A language contributor references `AioMcp.Plugins.CodeIntelligence.Sdk`, implements `ISyntaxContributor`, and registers the syntax rules for its language.

The tokeniser itself stays private inside the AIO Code Intelligence plugin. Contributors never receive the tokeniser or its registry.

## Reference the SDK

Add a reference to the `AioMcp.Plugins.CodeIntelligence.Sdk` package (or the project at `modules/Sdk/Source` while developing in this repository) and use the syntax namespaces:

```csharp
using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
```

## Implement `ISyntaxContributor`

`ISyntaxContributor` has one method:

```csharp
public interface ISyntaxContributor
{
    void RegisterTokenKinds(ISyntaxRegistration registration);
}
```

A complete contributor looks like this:

```csharp
using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

public sealed class JavaScriptSyntaxContributor : ISyntaxContributor
{
    public void RegisterTokenKinds(ISyntaxRegistration registration)
    {
        registration.When("function", TokenKind.KeywordFunction);
        registration.When("class", TokenKind.KeywordClass);
        registration.When("const", TokenKind.KeywordConst);
        registration.When("let", TokenKind.KeywordLet);
        registration.When("return", TokenKind.KeywordReturn);

        registration.RegisterStringType('"');
        registration.RegisterStringType('\'');
        registration.RegisterStringType('`');

        registration.RegisterLineComment("//");
        registration.RegisterBlockComment("/*", "*/");
    }
}
```

The engine/SDK supplies the `ISyntaxRegistration` instance during plugin registration. Keep `RegisterTokenKinds` deterministic and side-effect free: only register rules and do not perform I/O.

## Registration API

`ISyntaxRegistration` is the system-provided registration surface. Rules are collected into an immutable snapshot before tokenisation.

| Method | Description |
|---|---|
| `When(string keyword, TokenKind tokenKind)` | Maps an exact, case-sensitive keyword to a token kind. If the keyword appears outside strings and comments, the tokeniser emits `tokenKind`. |
| `RegisterStringType(char delimiter)` | Registers a delimiter for standard escaped string literals, for example `"`, `'` or `` ` ``. |
| `AddCustomStringReader(string prefix)` | Registers a prefixed string literal using standard escaped scanning. The final character of the prefix is the closing delimiter, for example `$"`. |
| `AddCustomStringReader(string prefix, CustomStringReader reader)` | Registers a prefixed string literal with a custom delegate that finds the exclusive end of the literal. |
| `RegisterLineComment(string prefix)` | Registers a line comment prefix such as `#`, `--` or `;`. The comment runs to the next line break. |
| `RegisterBlockComment(string open, string close)` | Registers a delimited block comment pair such as `<!--` and `-->` or `{-` and `-}`. |

Rules can be registered safely in any order. Duplicate single-character string delimiters are deduplicated; repeated keyword, custom-string and block-comment registrations replace the previous rule.

### Keywords

Register every keyword the language needs. Keywords are matched as complete identifiers using ordinal, case-sensitive comparison, so `function` only matches the identifier `function`.

Use the token kinds in `AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation.TokenKind`, for example:

- Declarations: `KeywordFunction`, `KeywordClass`, `KeywordInterface`, `KeywordStruct`, `KeywordEnum`, `KeywordRecord`, `KeywordNamespace`, `KeywordModule`, `KeywordPackage`
- Modifiers: `KeywordPublic`, `KeywordPrivate`, `KeywordProtected`, `KeywordInternal`, `KeywordStatic`, `KeywordAsync`, `KeywordAwait`, `KeywordReadonly`, `KeywordConst`
- Control flow: `KeywordIf`, `KeywordElse`, `KeywordFor`, `KeywordForeach`, `KeywordWhile`, `KeywordDo`, `KeywordSwitch`, `KeywordCase`, `KeywordReturn`, `KeywordBreak`, `KeywordContinue`, `KeywordTry`, `KeywordCatch`, `KeywordFinally`, `KeywordThrow`
- Values and types: `KeywordVoid`, `KeywordNull`, `KeywordTrue`, `KeywordFalse`, `KeywordType`, `KeywordDef`, `KeywordLambda`, `KeywordMacro`

`TokenKind.Keyword` is available as a generic keyword classification when no more specific kind fits.

### String types

`RegisterStringType(char delimiter)` is enough for languages with simple escaped strings:

```csharp
registration.RegisterStringType('"');
registration.RegisterStringType('\'');
```

The tokeniser recognises backslash escapes and ends the literal at the matching delimiter, or at a line break for non-backtick delimiters. Strings are emitted as `TokenKind.String`, except single-quoted character literals which use `TokenKind.Character`.

Built-in defaults already include `"`, `'` and `` ` `` plus common C-style comment rules, so registering these again is harmless.

### Custom string readers

Some languages have prefixed, verbatim, raw or interpolated string forms. Register a prefix with the default reader:

```csharp
registration.RegisterStringType('"');
registration.AddCustomStringReader("$\"");
registration.AddCustomStringReader("@\"", ReadVerbatimString);
```

A `CustomStringReader` delegate receives the full source span and the index immediately after the matched prefix. It returns the exclusive end index of the literal, or an invalid index to fall back to standard escaped scanning:

```csharp
static int ReadVerbatimString(ReadOnlySpan<char> source, int contentStart)
{
    var index = contentStart;

    while (index < source.Length)
    {
        if (source[index] == '"')
        {
            // Doubled quotes are an escaped quote in a verbatim string.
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

The reader runs on the tokenisation hot path. Do not allocate, mutate the source or perform I/O inside it.

### Comments

Line comments:

```csharp
registration.RegisterLineComment("#");
registration.RegisterLineComment("--");
```

Block comments:

```csharp
registration.RegisterBlockComment("<!--", "-->");
registration.RegisterBlockComment("{-", "-}");
```

C-style `//`, `///`, `//!` line comments and `/* ... */` block comments are built in. `///` and `//!` are emitted as `TokenKind.DocumentationComment`; `/** ... */` is also recognised as documentation. Custom line comments use `TokenKind.LineComment` and custom block comments use `TokenKind.BlockComment`.

## How registration is used

During tokenisation, a single pass through the source handles rules in this order:

1. Line and block comments
2. Prefixed and single-character string literals
3. Numbers
4. Identifiers and registered keywords
5. Punctuation and operators

Because comments and strings are consumed before identifiers, keyword-like text inside a comment or string is never classified as a keyword. Registered rules are compiled into an immutable snapshot, so tokenisation does not allocate or take locks.

The language contributor contract is intentionally small. The current repository provides the contributor API and tokeniser framework; language contributor discovery and loading will be wired as language plugins are added.

Language and file plugins should also advertise the files they can handle by implementing `IFileExtensionHandler` from `AioMcp.Plugins.CodeIntelligence.Sdk.Files`. Its `GetSupportedExtensions()` method returns extension or wildcard patterns such as `.cs`, `*.csx`, `*.hpp` or `*`. A contributor implementing both interfaces is registered for both grammar parsing and file-handler matching. Edit and single-file symbol capabilities use these handlers to decide which plugin can handle a file; when none matches, they return actionable guidance instead of editing blindly. See [Editing]({{ '/editing/' | relative_url }}) for the full edit capability and handler guidance.

## Events

Language plugins subscribe to file events through `ICodeIntelligenceEventContributor` and the `ICodeIntelligenceEvents` surface supplied by the Code Intelligence core plugin. This keeps the language SDK independent of `AIO.Sdk` while the core plugin bridges events over the host's shared MCP event bus.

```csharp
using AioMcp.Plugins.CodeIntelligence.Sdk.Events;

public sealed class CSharpEditNotices : ICodeIntelligenceEventContributor
{
    public void RegisterEvents(ICodeIntelligenceEvents events)
    {
        events.On("file:csharp:edit", (file, response) =>
        {
            response.Notice("Do not swallow silent exceptions");
        });
    }
}
```

Event names follow `file:{language}:{operation}`. Language modules expose their language id through `ILanguageFileExtensionHandler`, and `CodeFileEvents.Edit("csharp")` builds the standard `file:csharp:edit` name. Handlers receive `CodeFileEvent` with path, language, operation and post-edit content; notices added with `response.Notice(...)` are attached to the capability result under `notices`. Handler failures are logged and isolated so one contributor cannot break an edit. The language plugin loader discovers and registers event contributors alongside syntax, grammar and file extension contributors.

## Testing local plugins without NuGet

Code Intelligence can load local language plugin projects without installing or publishing them to NuGet. Point `CODE_INTELLIGENCE_LOCAL_PLUGINS` at one or more plugin paths (separated by the platform path separator):

```bash
CODE_INTELLIGENCE_LOCAL_PLUGINS="../codeintelligence-csharp" \
aio-mcp --plugin ../codeintelligence/modules/AioPlugin/Source --project . 
```

The same paths can be set in project configuration for the `aio.code-intelligence` plugin:

```json
{
  "plugins": {
    "aio.code-intelligence": {
      "settings": {
        "languagePlugins": ["../codeintelligence-csharp"],
        "localPlugins": ["../codeintelligence-csharp/bin/Debug/net10.0"]
      }
    }
  }
}
```

A local path can be a plugin project directory (Code Intelligence finds the latest assembly under its `bin` folder), a build output directory, a `.csproj`, or a compiled `.dll`. Build the plugin project first. Already loaded plugin assemblies are also scanned automatically for `ISyntaxContributor`, `IGrammarContributor` and `IFileExtensionHandler` implementations.

## Testing a language contributor

Build the solution:

```bash
dotnet build CodeIntelligence.slnx
```

Run the plugin test runner:

```bash
scripts/runner.zsh --test
dotnet test CodeIntelligence.slnx
```

For interactive inspection of the plugin's capabilities, tags and responses:

```bash
scripts/runner.zsh
```

Then use `actions`, `tags list`, `schema codeintelligence.file.tokens`, `invoke` and `probe`. See [Development & Testing]({{ '/development/' | relative_url }}) for details.

Next: read [Tokenisation]({{ '/tokenisation/' | relative_url }}) for token kinds, ranges and capability responses.
