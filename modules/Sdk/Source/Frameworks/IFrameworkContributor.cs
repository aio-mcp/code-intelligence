using AIO.Sdk.Skills;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks
{
    /// <summary>
    /// Implemented by framework plugins to contribute framework identity, project detection rules,
    /// knowledge and engineering standards, skills and capabilities to AIO Code Intelligence.
    /// </summary>
    /// <remarks>
    /// Keep implementations public with a parameterless constructor so the Code Intelligence plugin
    /// loader can discover them from loaded or local plugin assemblies. Framework contributors never
    /// parse framework source themselves: they declare metadata, detection rules, knowledge and
    /// capabilities using the SDK. Register the same contributor in your AIO plugin's
    /// <c>Configure(IPluginBuilder)</c> with <c>builder.AddFramework(contributor)</c> so its category,
    /// skills and capabilities are published to AIO MCP.
    /// </remarks>
    /// <example>
    /// <code>
    /// public sealed class ReactFrameworkContributor : IFrameworkContributor
    /// {
    ///     public FrameworkDescriptor Describe() => new()
    ///     {
    ///         Id = "react",
    ///         Name = "React",
    ///         Description = "Component-based UI library.",
    ///         Ecosystem = "javascript",
    ///         RecommendedSkills = ["react-engineering"]
    ///     };
    ///
    ///     public FrameworkDetectionRules GetDetectionRules() => new()
    ///     {
    ///         Packages = ["react", "react-dom"]
    ///     };
    /// }
    /// </code>
    /// </example>
    public interface IFrameworkContributor
    {
        /// <summary>Describes the framework identity and discovery metadata.</summary>
        FrameworkDescriptor Describe();

        /// <summary>Gets declarative project detection signals. Defaults to no signals.</summary>
        FrameworkDetectionRules GetDetectionRules() => FrameworkDetectionRules.Empty;

        /// <summary>Gets framework knowledge and engineering standards. Defaults to none.</summary>
        IReadOnlyList<FrameworkKnowledge> GetKnowledge() => [];

        /// <summary>
        /// Gets framework skills. When empty and knowledge is supplied,
        /// <c>AddFramework</c> synthesizes a focused engineering skill from the knowledge.
        /// </summary>
        IReadOnlyList<SkillDescriptor> GetSkills() => [];

        /// <summary>Gets capabilities contributed by the framework, such as component creation.</summary>
        IReadOnlyList<FrameworkCapability> GetCapabilities() => [];
    }
}
