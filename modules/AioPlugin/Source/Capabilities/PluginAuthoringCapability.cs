using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;

namespace AioMcp.Plugins.CodeIntelligence.Capabilities
{
    /// <summary>
    /// Returns the authoritative guide for building or extending AIO Code Intelligence plugins.
    /// The capability explains that tokenisation, parsing, symbols and editing are supplied by
    /// Code Intelligence and must not be reimplemented inside plugins.
    /// </summary>
    public sealed class PluginAuthoringCapability : ICapability
    {
        /// <summary>The stable capability identifier.</summary>
        public const string CapabilityId = "codeintelligence.plugin.authoring";

        /// <summary>Skill containing the full language-plugin authoring guide.</summary>
        public const string LanguageAuthoringSkillId = "codeintelligence-plugin-authoring";

        /// <summary>Skill containing the full framework-plugin authoring guide.</summary>
        public const string FrameworkAuthoringSkillId = "codeintelligence-framework-authoring";

        /// <summary>Describes the plugin authoring guidance capability.</summary>
        public CapabilityDescriptor Describe() => new()
        {
            Id = CapabilityId,
            Name = "Code Intelligence Plugin Authoring",
            Description =
                "Explains how an LLM should build or extend an AIO Code Intelligence language or framework plugin using the public SDK. " +
                "Returns the non-negotiable rule that Code Intelligence already supplies tokenisation, declarative grammar parsing, AST/symbols, context and targeted editing, " +
                "so plugins must never introduce their own tokeniser, lexer, AST parser, symbol parser or edit engine; if required functionality is missing, notify the user instead. " +
                "Load the returned authoring skills only at the design/implementation stage that needs them.",
            Tags = ["codeintelligence", "plugin", "authoring", "sdk", "skills", "framework", "architecture"],
            Categories = ["codeintelligence", "codeintelligence.plugin-authoring"],
            Inputs = [],
            Outputs = ["guidance"],
            Skills = [LanguageAuthoringSkillId, FrameworkAuthoringSkillId],
            Permissions = [],
            InputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {},
                  "additionalProperties": false
                }
                """),
            OutputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "hardRules": { "type": "array", "items": { "type": "string" } },
                    "packages": { "type": "array", "items": { "type": "object" } },
                    "contracts": { "type": "array", "items": { "type": "object" } },
                    "testing": { "type": "array", "items": { "type": "string" } },
                    "skills": { "type": "array", "items": { "type": "string" } },
                    "skillGuidance": { "type": "string" }
                  }
                }
                """)
        };

        /// <summary>Returns the LLM plugin-authoring guidance payload.</summary>
        public Task<CapabilityResult> ExecuteAsync(CapabilityInvocation invocation, CancellationToken cancellationToken)
        {
            var payload = new JsonObject
            {
                ["title"] = "Building AIO Code Intelligence plugins",
                ["hardRules"] = new JsonArray(
                    "Never introduce a tokeniser, lexer, AST parser, symbol parser, grammar interpreter, code edit engine or framework parser in a plugin.",
                    "Code Intelligence already provides tokenisation, declarative grammar compilation/parsing, AST and symbol search/read/context, targeted editing, events, plugin discovery and project profiling.",
                    "Contribute only declarative syntax/grammar rules, metadata, knowledge, skills and capabilities through the public SDK interfaces.",
                    "Never bypass the SDK with reflection or by copying hidden host internals.",
                    "If the public SDK or Code Intelligence host lacks functionality you need, stop and tell the user exactly what is missing and why; do not invent a parser or workaround.",
                    "Load only skills relevant to the current stage and task (just-in-time); do not preload every matching skill."),
                ["packages"] = new JsonArray(
                    new JsonObject { ["id"] = "AioMcp.Plugins.CodeIntelligence.Sdk", ["role"] = "Language SDK: ISyntaxContributor, IGrammarContributor, grammar combinators, IFileExtensionHandler, ICodeIntelligenceEvents." },
                    new JsonObject { ["id"] = "AioMcp.Plugins.CodeIntelligence.Framework.Sdk", ["role"] = "Framework SDK: IFrameworkContributor, framework knowledge/standards, detection rules, skills and capabilities through AddFramework." },
                    new JsonObject { ["id"] = "AIO.Sdk", ["role"] = "AIO MCP plugin contracts: IAioPlugin, IPluginBuilder, ICapability, SkillDescriptor, TaskCategoryDescriptor and descriptors." }),
                ["contracts"] = new JsonArray(
                    new JsonObject { ["name"] = "IAioPlugin", ["api"] = "Configure(IPluginBuilder builder)", ["purpose"] = "Entry point that registers capabilities, skills, categories, context providers, enrichers, tools and resources." },
                    new JsonObject { ["name"] = "ISyntaxContributor", ["api"] = "RegisterTokenKinds(ISyntaxRegistration)", ["purpose"] = "Maps keywords to TokenKind, registers string delimiters, custom string readers, line/block comments." },
                    new JsonObject { ["name"] = "IGrammarContributor", ["api"] = "RegisterGrammar(IGrammarEngine)", ["purpose"] = "Registers declarative GrammarRule combinators and AST node builders; no hand-written parser." },
                    new JsonObject { ["name"] = "IFileExtensionHandler / ILanguageFileExtensionHandler", ["api"] = "GetSupportedExtensions() / LanguageId", ["purpose"] = "Declares handled file extensions or patterns and language id for events and edits." },
                    new JsonObject { ["name"] = "ICodeIntelligenceEventContributor", ["api"] = "RegisterEvents(ICodeIntelligenceEvents)", ["purpose"] = "Adds edit notices on file:{language}:{operation} events." },
                    new JsonObject { ["name"] = "IFrameworkContributor", ["api"] = "Describe(), GetDetectionRules(), GetKnowledge(), GetSkills(), GetCapabilities()", ["purpose"] = "Contributes framework identity, detection rules, knowledge/standards, skills and capabilities; publish with builder.AddFramework(contributor)." }),
                ["testing"] = new JsonArray(
                    "Add xUnit tests for descriptor metadata, plugin registration and capability handlers.",
                    "Exercise capabilities through real Code Intelligence capabilities using a TestPluginContext/IProjectContext fixture.",
                    "Use fake external tool scripts for deterministic diagnostics and real tools when available.",
                    "Add an end-to-end test that edits a multi-file fixture and compiles/runs it when the toolchain exists.",
                    "Build/test/pack with dotnet build CodeIntelligence.slnx -c Release, dotnet test CodeIntelligence.slnx -c Release, dotnet format --verify-no-changes and dotnet pack.",
                    "Exercise the plugin through aio-mcp --this --project . list-actions and call-capability, and scripts/runner.zsh --test.",
                    "Verify local loading via CODE_INTELLIGENCE_LOCAL_PLUGINS or languagePlugins configuration."),
                ["skills"] = new JsonArray(LanguageAuthoringSkillId, FrameworkAuthoringSkillId),
                ["skillGuidance"] =
                    $"Load '{LanguageAuthoringSkillId}' when authoring or reviewing a language plugin and '{FrameworkAuthoringSkillId}' when authoring a framework plugin. " +
                    "Load them just-in-time at the design/implementation stage where needed, not during unrelated coding tasks; load framework user skills only when working on that framework."
            };

            return Task.FromResult(CapabilityResult.Ok(payload));
        }
    }
}
