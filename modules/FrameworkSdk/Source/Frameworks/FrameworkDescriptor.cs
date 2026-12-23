namespace AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks
{
    /// <summary>
    /// Identifies a framework and the applicability, category and skill metadata that Code Intelligence
    /// and AIO MCP use for discovery.
    /// </summary>
    /// <example>
    /// <code>
    /// new FrameworkDescriptor
    /// {
    ///     Id = "react",
    ///     Name = "React",
    ///     Description = "Component-based UI library for JavaScript and TypeScript.",
    ///     Ecosystem = "javascript",
    ///     Languages = ["typescript", "javascript"],
    ///     Tags = ["ui", "components"],
    ///     RecommendedSkills = ["react-engineering"]
    /// }
    /// </code>
    /// </example>
    public sealed record FrameworkDescriptor
    {
        /// <summary>Gets the stable framework identifier, such as <c>react</c> or <c>spring</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Gets the display name of the framework.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Gets a concise description of what the framework is and when it applies.</summary>
        public string Description { get; init; } = string.Empty;

        /// <summary>Gets the primary ecosystem, such as <c>javascript</c>, <c>dotnet</c>, <c>python</c> or <c>java</c>.</summary>
        public string Ecosystem { get; init; } = string.Empty;

        /// <summary>Gets the language identifiers this framework is used with.</summary>
        public IReadOnlyList<string> Languages { get; init; } = [];

        /// <summary>Gets discovery tags for framework and category search.</summary>
        public IReadOnlyList<string> Tags { get; init; } = [];

        /// <summary>Gets the framework contributor version.</summary>
        public string Version { get; init; } = "1.0.0";

        /// <summary>Gets an optional documentation URL.</summary>
        public string? Website { get; init; }

        /// <summary>
        /// Gets the optional AIO MCP category identifier. When omitted,
        /// <c>software.{id}-engineering</c> is derived from <see cref="Id"/>.
        /// </summary>
        public string CategoryId { get; init; } = string.Empty;

        /// <summary>Gets an optional category display name. Defaults to <c>{Name} Engineering</c>.</summary>
        public string CategoryName { get; init; } = string.Empty;

        /// <summary>Gets example tasks shown on the framework category.</summary>
        public IReadOnlyList<string> Examples { get; init; } = [];

        /// <summary>Gets skills from this or other plugins that are useful when working with the framework.</summary>
        public IReadOnlyList<string> RecommendedSkills { get; init; } = [];

        /// <summary>Gets related framework identifiers or documentation links.</summary>
        public IReadOnlyList<string> Related { get; init; } = [];
    }
}
