using System.Reflection;
using System.Text;
using AIO.Sdk.Skills;
using AioMcp.Plugins.CodeIntelligence.Capabilities;

namespace AioMcp.Plugins.CodeIntelligence.Skills
{
    /// <summary>
    /// Code Intelligence authoring skills that teach an LLM how to build language and framework
    /// plugins using the public SDK without introducing tokenisers, parsers or edit engines.
    /// </summary>
    internal static class CodeIntelligenceSkillCatalog
    {
        private const string ResourcePrefix = "AioMcp.Plugins.CodeIntelligence.Skills.Content.";
        private const string SkillVersion = "1.0.0";
        private static readonly string[] PluginFileTypes = [".cs", ".csproj", ".json", ".md"];
        private static readonly string[] AuthoringCapabilities =
        [
            PluginAuthoringCapability.CapabilityId,
            FrameworkKnowledgeCapability.CapabilityId,
            "codeintelligence.symbol.search",
            "codeintelligence.symbol.read"
        ];

        private static readonly IReadOnlyList<SkillDescriptor> Definitions =
        [
            new SkillDescriptor
            {
                Id = PluginAuthoringCapability.LanguageAuthoringSkillId,
                Name = "Building AIO Code Intelligence Language Plugins",
                Description =
                    "Authoritative guide for creating or extending an AIO Code Intelligence language plugin with the public SDK. " +
                    "Explains every contract and the testing workflow, and forbids introducing custom tokenisers, parsers or edit engines. " +
                    "Load this skill only at the design/implementation stage when authoring or reviewing a Code Intelligence plugin; do not preload it for normal project coding.",
                Instructions = LoadInstructions(PluginAuthoringCapability.LanguageAuthoringSkillId),
                Version = SkillVersion,
                Categories = ["codeintelligence", "plugin", "authoring", "sdk", "language-plugin"],
                FileTypes = PluginFileTypes,
                Examples =
                [
                    "Create a new Code Intelligence language plugin",
                    "Extend an existing language plugin syntax and grammar rules",
                    "Review a plugin to ensure it does not implement its own parser",
                    "Add capability and skill tests for a Code Intelligence plugin"
                ],
                WorkflowGuidance =
                [
                    "Load this skill just-in-time when the task is authoring a Code Intelligence plugin, not for ordinary project coding.",
                    "Follow the hard rule: use CodeIntelligence tokenisation, declarative grammar, symbols and edits; never add a parser, lexer or tokeniser.",
                    "If required SDK functionality is missing, stop and tell the user instead of bypassing the SDK.",
                    "Load framework-specific authoring guidance only when the plugin contributes framework knowledge, detection or capabilities."
                ],
                Prerequisites =
                [
                    "The task must be to build or extend an AIO Code Intelligence plugin; for normal coding load only the project language/framework skill needed at the current stage."
                ],
                RequiredCapabilities = [],
                RecommendedCapabilities = AuthoringCapabilities,
                Dependencies = []
            },
            new SkillDescriptor
            {
                Id = PluginAuthoringCapability.FrameworkAuthoringSkillId,
                Name = "Building AIO Code Intelligence Framework Plugins",
                Description =
                    "Authoritative guide for building framework plugins with the CodeIntelligence Framework SDK: IFrameworkContributor, knowledge and engineering standards, detection rules, framework skills and contributed capabilities such as React component creation. " +
                    "Load only when authoring or modifying a framework plugin; do not preload for normal project work or unrelated languages.",
                Instructions = LoadInstructions(PluginAuthoringCapability.FrameworkAuthoringSkillId),
                Version = SkillVersion,
                Categories = ["codeintelligence", "plugin", "authoring", "sdk", "framework-plugin"],
                FileTypes = PluginFileTypes,
                Examples =
                [
                    "Create a React framework plugin with component standards and a component-creation capability",
                    "Contribute framework detection rules and engineering standards for a platform framework",
                    "Add a framework skill and capability using builder.AddFramework",
                    "Test framework knowledge, detection and capability registration"
                ],
                WorkflowGuidance =
                [
                    "Load this skill just-in-time when the task is authoring a framework plugin, not for normal framework coding.",
                    "Use IFrameworkContributor for knowledge, standards, detection, skills and capabilities; never write a framework parser or analyser.",
                    "Publish category, skills and capabilities with builder.AddFramework(contributor) and keep them discoverable just-in-time.",
                    "If the Framework SDK lacks required functionality, stop and explain the gap to the user."
                ],
                Prerequisites =
                [
                    "Read codeintelligence-plugin-authoring first if you also need the general plugin lifecycle, package, manifest or testing guidance."
                ],
                RequiredCapabilities = [],
                RecommendedCapabilities = AuthoringCapabilities,
                Dependencies = []
            }
        ];

        internal static IReadOnlyList<string> SkillIds { get; } = Definitions.Select(skill => skill.Id).ToArray();

        internal static IReadOnlyList<SkillDescriptor> DescribeAll() => Definitions;

        internal static SkillDescriptor Describe(string id)
        {
            var skill = Definitions.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
            return skill ?? throw new KeyNotFoundException($"Unknown Code Intelligence skill '{id}'.");
        }

        private static string LoadInstructions(string id)
        {
            var resourceName = ResourcePrefix + id + ".md";
            using var stream = typeof(CodeIntelligenceSkillCatalog).Assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Embedded skill content '{resourceName}' was not found.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd().Trim();
        }
    }
}
