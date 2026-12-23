# Building AIO Code Intelligence Language Plugins

Load this skill **only when the task is to create, extend or review an AIO Code Intelligence plugin** (a language module or framework module that plugs into `aio.code-intelligence`). Do not load it for ordinary coding tasks in a project; for those, load only the language or framework skill matching the project.

## Hard rules — never violate

- **Never introduce a tokeniser, lexer, AST parser, symbol parser, grammar interpreter, source edit engine or framework parser inside a plugin.** Code Intelligence already ships and owns all of that functionality.
- **Do not copy, replace or bypass the host engine**, and do not call hidden host internals through reflection. Plugins only implement public SDK interfaces and register declarative rules, metadata, knowledge, skills and capabilities.
- Code Intelligence already provides:
  - file tokenisation (`codeintelligence.file.tokens`) with hidden, non-allocating tokeniser and syntax snapshots;
  - declarative grammar compilation, parsing and AST nodes;
  - AST/symbol search, full symbol read and context/reference discovery (`codeintelligence.symbol.search`, `.read`, `.context`);
  - targeted edits, rename with dependency lookup, parameter operations and symbol replacement (`codeintelligence.code.edit`);
  - file extension/event bridges, project profile context, plugin discovery and capability/skill runtime.
- **If the SDK does not expose something you need, stop and notify the user.** State exactly what is missing, why the public SDK cannot express it, and the smallest SDK addition you recommend. Never silently write a custom parser, lexer, editor or framework analyser as a workaround.
- **Load skills just-in-time.** For plugin authoring load this skill at the design/implementation stage; load `codeintelligence-framework-authoring` only when the plugin contributes framework knowledge, detection, standards or framework capabilities. When working in a user project load only the language/framework skills needed for the current stage and task — do not preload lots of skills for later rounds.

## SDK packages and project setup

| Package | Purpose |
|---|---|
| `AIO.Sdk` (0.0.6) | AIO MCP plugin contracts: `IAioPlugin`, `IPluginBuilder`, `ICapability`, descriptors, skills, categories, context providers, enrichers, tools and resources. |
| `AioMcp.Plugins.CodeIntelligence.Sdk` | Language and framework SDK: `ISyntaxContributor`, grammar, file-extension and event contracts, plus the framework contracts (`AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks`): `IFrameworkContributor`, knowledge/standards, detection rules, framework skills and capabilities with `builder.AddFramework(...)`. |

Typical plugin repository layout mirrors the sibling modules:

```text
AioMcp.Plugins.CodeIntelligence.<Language>.csproj
aio.plugin.json
Plugins/<Language>Plugin.cs
Syntax/<Language>SyntaxContributor.cs
Syntax/<Language>FileExtensionHandler.cs
Grammar/<Language>GrammarContributor.cs
Grammar/<Language>GrammarBuilder.cs
Capabilities/...
Skills/<Language>SkillCatalog.cs
Skills/Content/<skill-id>.md
tests/AioMcp.Plugins.CodeIntelligence.<Language>.Tests/
```

Reference `AIO.Sdk` `0.0.6` and `AioMcp.Plugins.CodeIntelligence.Sdk` (language and framework contracts, including `AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks`). Use `<GenerateDocumentationFile>true</GenerateDocumentationFile>`, embed `Skills/Content/*.md` as resources, copy `aio.plugin.json` to output and pack it under `lib/net10.0`.

`aio.plugin.json` declares `id` (for example `aio.code-intelligence.python`), `name`, `version`, `description`, `publisher`, `sdkVersion` `1.0.0`, `entryAssembly`, `entryType`, `dependencies` with `aio.code-intelligence` (minimum `>=1.2.0` for language APIs, `>=1.3.0` for framework APIs), `permissions` (`FileSystemRead`, `ProcessExecution` when running tools, `FileSystemWrite` only when writing), `contributions.categories`, `contributions.capabilities`, `contributions.skills`.

## Language SDK contracts

### `ISyntaxContributor` — `AioMcp.Plugins.CodeIntelligence.Sdk.Syntax`

```csharp
public sealed class ExampleSyntaxContributor : ISyntaxContributor
{
    public void RegisterTokenKinds(ISyntaxRegistration registration)
    {
        registration.When("fn", TokenKind.KeywordFunction);
        registration.When("struct", TokenKind.KeywordStruct);
        registration.RegisterStringType('"');
        registration.AddCustomStringReader("r\"", ReadRawString);
        registration.RegisterLineComment("//");
        registration.RegisterBlockComment("/*", "*/");
    }
}
```

`ISyntaxRegistration` methods: `When(keyword, TokenKind)`, `RegisterStringType(char)`, `AddCustomStringReader(prefix)`, `AddCustomStringReader(prefix, CustomStringReader)`, `RegisterLineComment(prefix)`, `RegisterBlockComment(open, close)`. A `CustomStringReader` receives the full source and the offset after the prefix and returns the exclusive end offset; it runs on the tokenisation hot path so it must not allocate, mutate or perform I/O. Return an out-of-range value or `-1` to fall back to standard escaped scanning. Never construct tokens or write a lexer — only register rules.

### `IGrammarContributor` — `AioMcp.Plugins.CodeIntelligence.Sdk.Grammar`

Implement `RegisterGrammar(IGrammarEngine engine)` and register declarative rules with `static Grammar.*` and `Token.*` combinators:

- composition: `Sequence`, `Choice`, `Optional`, `ZeroOrMore`, `OneOrMore`, `Repeat`, `SeparatedList`, `Between`, `Not`, `Lookahead`, `Recursive`;
- tokens: `Token.Exact(TokenKind)`, `Token.Text(text)`, `Token.Character(char)`, `Token.AnyToken()`;
- captures and AST nodes: `.As("name")` captures an alias in the enclosing node's `fields`; `.Node(AstNodeType.Function, "Function", (context, fields) => new AstNode(...))` builds a semantic node; `AstParserContext` exposes `Start`, `End`, `Text`, `Children`, `TokenKind`; `AstNodeType` values include Document, Module, Class, Struct, Enum, Trait, Function, Method, Constructor, Property, Field, Variable, Constant, Parameter, Macro, TypeAlias and more;
- child nodes built by nested rules flow into `context.Children`; aliases are exposed in `fields`; return `null` from a builder to reject a match and backtrack.

Keep the grammar declarative. Do not write a recursive-descent parser or post-process tokens outside these combinators.

### `IFileExtensionHandler` / `ILanguageFileExtensionHandler` — `AioMcp.Plugins.CodeIntelligence.Sdk.Files`

```csharp
public sealed class ExampleFileHandler : ILanguageFileExtensionHandler
{
    public string LanguageId => "example";
    public IReadOnlyList<string> GetSupportedExtensions() => [".ex", ".exi"];
}
```

Patterns may be extensions (`.cs`), wildcard names (`*.csx`) or `*`. The language id is used in event names and must be stable. A public class may implement both `IGrammarContributor` and `IFileExtensionHandler`; the loader registers both.

### Events — `AioMcp.Plugins.CodeIntelligence.Sdk.Events`

Implement `ICodeIntelligenceEventContributor.RegisterEvents(ICodeIntelligenceEvents events)`, subscribe with `events.On("file:{language}:edit", (file, response) => ...)` and add notices via `response.Notice(...)` for post-edit hints. Event contributors are discovered from public parameterless classes in loaded/local plugin assemblies.

### Discovery/loading

Keep contributors `public` with a parameterless constructor. Code Intelligence scans already loaded AIO plugin assemblies automatically and can load local development plugins from `CODE_INTELLIGENCE_LOCAL_PLUGINS` (path-separator separated) or `plugins["aio.code-intelligence"].settings.languagePlugins` in `aio.config`. A path can be a plugin project directory (latest DLL under `bin`), build-output directory, `.csproj` or `.dll`. Build the plugin before loading it.

## AIO plugin entry and registration (`AIO.Sdk`)

```csharp
public sealed class ExamplePlugin : IAioPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        var skills = ExampleSkillCatalog.DescribeAll();
        builder
            .AddCategory(new TaskCategoryDescriptor
            {
                Id = "software.example-engineering",
                Name = "Example Engineering",
                Description = "Example language guidance and tooling.",
                Tags = ["example", "engineering"],
                Capabilities =
                [
                    "codeintelligence.file.tokens",
                    "codeintelligence.symbol.search",
                    "codeintelligence.symbol.read",
                    "codeintelligence.symbol.context",
                    "codeintelligence.code.edit",
                    ExampleProjectInspectCapability.CapabilityId
                ],
                Skills = skills.Select(skill => skill.Id).ToList(),
                Examples = ["Review an Example project", "Plan tests for an Example module"]
            })
            .AddCapability<ExampleProjectInspectCapability>();

        foreach (var skill in skills)
        {
            builder.AddSkill(skill);
        }
    }
}
```

`IPluginBuilder` methods: `AddCapability(descriptor, handler)` / `AddCapability<T>()`, `AddSkill(SkillDescriptor)` / `AddSkill<T>()`, `AddCategory(TaskCategoryDescriptor)` / `AddCategory<T>()`, `AddContextProvider`, `AddEnricher`, `AddTool`, `AddResource`, `AddFileHandler`, `AddFileType`. Capability handlers are `Task<CapabilityResult> (CapabilityInvocation invocation, CancellationToken cancellationToken)`.

`CapabilityDescriptor`: `Id`, `Name`, `Description`, `Tags`, `Categories`, `Inputs`, `Outputs`, `Permissions` (`AioPermission.FileSystemRead/FileSystemWrite/ProcessExecution`), `InputSchema`/`OutputSchema` (JSON Schema via `JsonNode.Parse`), `Skills` (recommended skill ids), `Requires`, `OptionalRequires`. Always return structured failures via `CapabilityResult.Fail(message, errorCode)` for invalid arguments, missing files, unsupported paths or missing tools; never throw for user errors. Use `invocation.Services.Project.ResolvePath(...)` to enforce project-root boundaries and handle cancellation.

`SkillDescriptor`: `Id`, `Name`, `Description` (say exactly when to load it), `Instructions` (full markdown guidance), `Version`, `Categories`, `FileTypes`, `Examples`, `WorkflowGuidance`, `Prerequisites`, `RequiredCapabilities`, `RecommendedCapabilities`, `Dependencies`, `References`. Embed each skill as its own markdown resource and load it individually so agents can pull only the skill needed. Write skill descriptions, workflow guidance and capability `Skills` metadata so agents load skills **just-in-time at the stage they are needed**, not all at once.

## Workflow for adding a language plugin

1. Research the target language's lexical rules and declarations. Search and load only relevant skills for the current stage.
2. Inspect an existing module (for example `codeintelligence-python` or `codeintelligence-typescript`) with Code Intelligence `symbol.search`/`symbol.read` to match conventions; never copy parsers.
3. Create the project/manifest and implement `ISyntaxContributor`, declarative `IGrammarContributor` rules and `IFileExtensionHandler`.
4. Add language capabilities (project inspection, structured diagnostics) only when the language has a real toolchain/manifest; if a required tool is unavailable return a clear `tool_missing` failure.
5. Add focused engineering skills with precise `Description`/`WorkflowGuidance`, then register category, capabilities and skills in the plugin entry point.
6. Add xUnit tests and end-to-end fixtures as described below.
7. Run build, tests, formatting, packing and a local plugin smoke test.

## Testing everything (required)

- **Unit tests:** assert descriptor metadata (`Describe()` id/name/tags/schema), registration (`new PluginBuilder()` + plugin `Configure` registers expected category/capabilities/skills), skill metadata (non-empty description, embedded content, `## ` sections, examples, workflow guidance, categories include language id and file type `.ex`), syntax registration recorder for keywords/strings/comments.
- **Grammar/symbol tests:** create temp fixture files, invoke real `SearchSymbolsCapability`, `ReadSymbolCapability`, `SymbolContextCapability`; assert declarations, qualified names, comments and references.
- **Edit tests:** invoke real `EditCodeCapability` to rename with cross-file dependency lookup, add/edit/delete parameters and replace functions; assert file contents.
- **Tooling tests:** project inspection against temporary manifest fixtures; diagnostics parsing with a fake executable script for deterministic JSON/stderr cases plus a conditional real-tool test that returns early when the tool is missing.
- **End-to-end test:** create a multi-file project, search/read/edit through Code Intelligence, then compile/run with the real toolchain when available and assert output.
- **Test plumbing:** implement a small `TestPluginContext : IPluginContext` wrapping an `IProjectContext` rooted at a temp directory (`RootPath`, `ResolvePath` rejecting outside-root paths, `HasPermission => true`), serialize invocation arguments with `JsonDocument.Parse`.
- **Commands:** `dotnet restore`, `dotnet build -c Release`, `dotnet test -c Release`, `dotnet pack -c Release --no-build --output artifacts/packages`, `dotnet format <csproj> --verify-no-changes`. Fix warnings rather than suppressing broadly.
- **MCP smoke tests:** from the plugin repo root run `aio-mcp --this --project . list-actions`, `aio-mcp --this --project . call-capability <id> '<json>'`, and the repo's `scripts/runner.zsh --test` if present. Install/load locally with `CODE_INTELLIGENCE_LOCAL_PLUGINS="../your-plugin"` and `aio-mcp --plugin ../codeintelligence/modules/AioPlugin/Source --project ./sample`. Do not publish to NuGet or create releases unless the user asks.

## Validation checklist

- No tokeniser, lexer, parser, AST builder, symbol parser or edit engine code was added; only SDK contracts/declarative rules/metadata/capabilities/skills.
- Any missing SDK functionality was reported to the user instead of bypassing the SDK.
- Manifest ids, entry assembly/type, capabilities, categories and skills match the code.
- Capabilities have valid JSON schemas, least permissions and structured error codes; skills say when to load and support just-in-time loading.
- Build, tests, formatter, pack and MCP smoke checks pass with evidence.
