namespace AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks
{
    /// <summary>
    /// Declarative signals used by Code Intelligence to detect whether a project uses a framework.
    /// Any configured signal matching a project marks the framework as detected.
    /// </summary>
    /// <example>
    /// <code>
    /// new FrameworkDetectionRules
    /// {
    ///     Packages = ["react", "react-dom"],
    ///     Files = ["vite.config.ts"],
    ///     FileExtensions = [".tsx", ".jsx"],
    ///     ImportMarkers = ["from \"react\""]
    /// }
    /// </code>
    /// </example>
    public sealed record FrameworkDetectionRules
    {
        /// <summary>Gets the package, crate, module or artifact names that identify the framework.</summary>
        public IReadOnlyList<string> Packages { get; init; } = [];

        /// <summary>Gets exact file names or wildcard relative-path patterns that identify the framework.</summary>
        public IReadOnlyList<string> Files { get; init; } = [];

        /// <summary>Gets file extension patterns such as <c>.tsx</c> that identify the framework.</summary>
        public IReadOnlyList<string> FileExtensions { get; init; } = [];

        /// <summary>Gets literal source snippets, such as import statements, that identify the framework.</summary>
        public IReadOnlyList<string> ImportMarkers { get; init; } = [];

        /// <summary>Gets a framework detection rule set with no signals.</summary>
        public static FrameworkDetectionRules Empty { get; } = new();
    }
}
