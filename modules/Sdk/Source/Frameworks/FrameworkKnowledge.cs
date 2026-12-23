namespace AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks
{
    /// <summary>Classifies a framework knowledge contribution.</summary>
    public enum FrameworkKnowledgeKind
    {
        /// <summary>General framework knowledge or architecture guidance.</summary>
        Guidance,

        /// <summary>A mandatory engineering standard or rule for the framework.</summary>
        Standard,

        /// <summary>A recommended practice or convention.</summary>
        Guideline,

        /// <summary>A reusable design or implementation pattern.</summary>
        Pattern,

        /// <summary>A step-by-step recipe for completing a framework task.</summary>
        Recipe,

        /// <summary>A verification checklist for framework work.</summary>
        Checklist,

        /// <summary>Reference material, links or upstream documentation.</summary>
        Reference
    }

    /// <summary>Links a framework knowledge item to internal or external documentation.</summary>
    /// <param name="Title">The reference title.</param>
    /// <param name="Url">The optional reference URL.</param>
    /// <param name="Description">An optional short description.</param>
    public sealed record FrameworkReference(string Title, string? Url = null, string? Description = null);

    /// <summary>
    /// One focused piece of framework knowledge, engineering standard or recipe contributed by a
    /// framework plugin. Code Intelligence exposes it through project profiles and the
    /// <c>codeintelligence.framework.knowledge</c> capability, and framework plugins can also surface it
    /// through skills.
    /// </summary>
    public sealed record FrameworkKnowledge
    {
        /// <summary>Gets the stable knowledge identifier within the framework.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Gets the knowledge kind.</summary>
        public FrameworkKnowledgeKind Kind { get; init; } = FrameworkKnowledgeKind.Guideline;

        /// <summary>Gets the knowledge item title.</summary>
        public string Title { get; init; } = string.Empty;

        /// <summary>Gets a concise summary of the rule, pattern or guidance.</summary>
        public string Summary { get; init; } = string.Empty;

        /// <summary>Gets the full markdown guidance, including validation criteria where useful.</summary>
        public string Content { get; init; } = string.Empty;

        /// <summary>Gets discovery tags for filtering.</summary>
        public IReadOnlyList<string> Tags { get; init; } = [];

        /// <summary>Gets related references.</summary>
        public IReadOnlyList<FrameworkReference> References { get; init; } = [];
    }
}
