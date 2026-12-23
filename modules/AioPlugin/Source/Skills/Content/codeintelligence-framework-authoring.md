# Building AIO Code Intelligence Framework Plugins

Load this skill **only when authoring, modifying or reviewing a framework plugin** that contributes framework knowledge, engineering standards, detection rules, skills or capabilities to AIO Code Intelligence (for example React, Angular, Django, Spring or ASP.NET Core). For ordinary framework coding tasks load the framework's own engineering skill instead; load that skill only when working on that framework.

## Hard rules

- **Do not write framework parsers, JSX/template parsers, AST analysers, source tokenisers or edit engines inside a framework plugin.** Code Intelligence already supplies tokenisation, declarative grammar parsing, symbol search/read/context, targeted edits and project profiling.
- Contribute only declarative detection rules, framework knowledge/standards, skills and capabilities through `AioMcp.Plugins.CodeIntelligence.Sdk` (`AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks`) and `AIO.Sdk`.
- If the Framework SDK or Code Intelligence does not expose something you need, **stop and notify the user** with the missing functionality and why a public SDK extension is required. Never bypass it with a custom parser or hidden internal calls.
- Load framework skills just-in-time: register skills with descriptions/workflow guidance that say exactly when to load them; do not preload many framework skills. Authoring agents should load only this skill while implementing the framework plugin.

## Framework SDK (`AioMcp.Plugins.CodeIntelligence.Sdk` — `Frameworks` namespace)

Reference `AioMcp.Plugins.CodeIntelligence.Sdk` (it brings `AIO.Sdk` and exposes these contracts in `AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks`) and add a public parameterless contributor class:

```csharp
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks;

public sealed class ReactFrameworkContributor : IFrameworkContributor
{
    public FrameworkDescriptor Describe() => new()
    {
        Id = "react",
        Name = "React",
        Description = "Component-based UI library for JavaScript and TypeScript projects.",
        Ecosystem = "javascript",
        Languages = ["typescript", "javascript"],
        Tags = ["ui", "components", "hooks"],
        CategoryId = "software.react-engineering",
        RecommendedSkills = ["react-engineering"],
        Examples = ["Create a typed React component", "Review React hooks and state boundaries"]
    };

    public FrameworkDetectionRules GetDetectionRules() => new()
    {
        Packages = ["react", "react-dom", "next"],
        FileExtensions = [".tsx", ".jsx"],
        Files = ["vite.config.ts"],
        ImportMarkers = ["from \"react\"", "from 'react'"]
    };

    public IReadOnlyList<FrameworkKnowledge> GetKnowledge() =>
    [
        new FrameworkKnowledge
        {
            Id = "component-standards",
            Kind = FrameworkKnowledgeKind.Standard,
            Title = "React component standards",
            Summary = "Use function components with explicit typed props and keep components pure.",
            Content = "## Rules\n- Prefer function components and hooks over class components.\n- Keep components focused and lift shared state deliberately.\n- Do not mutate props or state directly.\n## Validation\n- Type-check props, test rendering and interactions, and run the project's lint/build/tests.",
            Tags = ["components", "props", "hooks"],
            References = [new FrameworkReference("React documentation", "https://react.dev/")]
        }
    ];

    public IReadOnlyList<SkillDescriptor> GetSkills() =>
    [
        new SkillDescriptor
        {
            Id = "react-engineering",
            Name = "React Engineering",
            Description = "React component, hooks, state and testing guidance. Load only when working on React code.",
            Instructions = "# React Engineering\n\n## Core guidance\n...\n\n## Validation\n- Run type checks, tests and build.",
            Categories = ["react", "framework"],
            FileTypes = [".tsx", ".jsx"],
            Examples = ["Create a React component", "Review hook dependencies"],
            WorkflowGuidance = ["Load just-in-time when the task touches React code."]
        }
    ];

    public IReadOnlyList<FrameworkCapability> GetCapabilities() =>
    [
        new FrameworkCapability(
            new CapabilityDescriptor
            {
                Id = "codeintelligence.react.component.create",
                Name = "Create React Component",
                Description = "Creates a typed React function component file following repository conventions.",
                Tags = ["react", "component", "scaffold", "code.generate"],
                Categories = ["react", "codeintelligence"],
                Inputs = ["project"],
                Outputs = ["files"],
                Permissions = [AioPermission.FileSystemRead, AioPermission.FileSystemWrite],
                Skills = ["react-engineering"],
                InputSchema = System.Text.Json.Nodes.JsonNode.Parse("""
                    {"type":"object","properties":{"name":{"type":"string"},"path":{"type":"string"}},"required":["name"],"additionalProperties":false}
                    """),
                OutputSchema = System.Text.Json.Nodes.JsonNode.Parse("""
                    {"type":"object","properties":{"path":{"type":"string"},"componentName":{"type":"string"}}}
                    """)
            },
            CreateComponentAsync);
    }

    private static Task<CapabilityResult> CreateComponentAsync(CapabilityInvocation invocation, CancellationToken cancellationToken)
    {
        // Validate arguments, resolve paths with invocation.Services.Project.ResolvePath,
        // generate deterministic source text from validated inputs and write the file only when granted.
        // Never parse framework source here; use Code Intelligence capabilities for inspection/edits.
        return Task.FromResult(CapabilityResult.Ok(new System.Text.Json.Nodes.JsonObject
        {
            ["path"] = "src/components/Example.tsx",
            ["componentName"] = "Example"
        }));
    }
}
```

### Contracts

- `IFrameworkContributor`:
  - `FrameworkDescriptor Describe()` (required) — stable `Id`, `Name`, `Description`, `Ecosystem`, optional `Languages`, `Tags`, `Version`, `Website`, `CategoryId`, `CategoryName`, `Examples`, `RecommendedSkills`, `Related`.
  - `FrameworkDetectionRules GetDetectionRules()` — any matching signal detects the framework: `Packages` (package.json deps, NuGet PackageReference/FrameworkReference, Python requirements/pyproject/Pipfile, Cargo dependencies, Go modules, Maven artifact/groupId, Gradle coordinates), `Files` (exact names or wildcard relative paths), `FileExtensions` (e.g. `.tsx`), `ImportMarkers` (literal snippets in source files). Only list signals that genuinely identify the framework to avoid false positives.
  - `IReadOnlyList<FrameworkKnowledge> GetKnowledge()` — focused items with `Id`, `Kind` (`Guidance`, `Standard`, `Guideline`, `Pattern`, `Recipe`, `Checklist`, `Reference`), `Title`, `Summary`, markdown `Content`, `Tags`, `References` (`FrameworkReference(Title, Url, Description)`). Put validation criteria in `Content`.
  - `IReadOnlyList<SkillDescriptor> GetSkills()` — focused skills with clear just-in-time descriptions/workflow guidance. If empty and knowledge exists, `AddFramework` synthesizes a `{framework-id}-engineering` skill from the knowledge; custom skills give finer control.
  - `IReadOnlyList<FrameworkCapability> GetCapabilities()` — `new FrameworkCapability(CapabilityDescriptor, CapabilityHandler)` entries such as component creation, scaffolding or framework-specific validation. Capabilities must use least permissions, JSON schemas, structured failures and `invocation.Services.Project` path checks.

### Publish with `AddFramework`

```csharp
public sealed class ReactPlugin : IAioPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        builder.AddFramework(new ReactFrameworkContributor());
    }
}
```

`builder.AddFramework(contributor)` (extension in `AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks`) registers:
- the framework category (id `CategoryId` or `software.{id}-engineering`) with framework tags, core Code Intelligence capabilities + contributed capability ids, skills, related recommended skills and examples;
- every contributed `SkillDescriptor` (or the synthesized knowledge skill);
- every `FrameworkCapability`, attaching the framework skill ids to capabilities that do not declare `Skills` so capability discovery recommends the right skill.

Manifest/package setup: `aio.plugin.json` depends on `aio.code-intelligence` `>=1.3.0`; `contributions.categories` includes the framework category id; `capabilities` lists every contributed capability id; `skills` lists every skill id. Add the repo's tests/runner/pack pattern.

### Host integration already provided

- The Code Intelligence plugin loader discovers public `IFrameworkContributor` classes from loaded/local plugin assemblies.
- Project context (`codeintelligence.project.profile`) merges detected framework ids into `languageStack.frameworks`, adds `languageStack.frameworkContributions` (id, ecosystem, skills, capabilities, knowledge/standard counts) and `languageStack.recommendedSkills`, and tells agents to load skills just-in-time.
- `codeintelligence.framework.knowledge` returns registered framework descriptors, detection rules, knowledge/standards and capability/skill ids, filterable by `framework`, `kind`, `tag` and `query`, and reports `detectedFrameworks` for the current project.

## Testing framework plugins

- **Metadata tests:** assert descriptor id/name/ecosystem/tags; knowledge items have unique ids, non-empty title/summary/content and valid kinds; skills have rich descriptions, just-in-time guidance and `## ` sections; capabilities have ids, schemas, permissions and handlers.
- **Registration tests:** use `new PluginBuilder()` and `builder.AddFramework(contributor)`, then assert category id/tags/capabilities/skills, registered skills (including synthesized default skill when `GetSkills` is empty) and registered capability ids. Assert capabilities receive skill ids when they omitted `Skills`.
- **Capability tests:** invoke contributed capabilities with `CapabilityInvocation` + a temp-rooted `IPluginContext`; cover success, invalid arguments, paths escaping the project root and missing prerequisites.
- **Detection/profile tests:** create temp fixture projects (`package.json` with framework dependency, `.csproj` PackageReference, source marker, config file), register the contributor (`LanguagePluginLoader` in tests uses reflection; for unit tests call the internal runtime via a host test or the framework knowledge capability after local plugin registration) and assert `codeintelligence.framework.knowledge` reports `detectedFrameworks` and `languageStack.frameworkContributions` appears in project profile context.
- **Commands:** `dotnet build CodeIntelligence.slnx -c Release`, `dotnet test CodeIntelligence.slnx -c Release`, `dotnet format <csproj> --verify-no-changes`, `dotnet pack ...`, `aio-mcp --this --project . list-actions` / `call-capability codeintelligence.framework.knowledge '{"framework":"react"}'`, and local plugin loading with `CODE_INTELLIGENCE_LOCAL_PLUGINS="../your-framework-plugin"`.

## Validation checklist

- No custom tokeniser/parser/AST/analyser/generator parser was added; only SDK metadata, knowledge, detection rules, skills and capabilities.
- Missing SDK functionality, if any, was reported to the user instead of bypassing.
- Detection rules match real project manifests/files without over-broad false positives.
- Skills clearly state when to load (just-in-time) and knowledge includes actionable standards and validation criteria.
- Capabilities have schemas, least permissions, project-root path validation, structured errors and tests; build/test/format/pack/MCP smoke checks pass.
