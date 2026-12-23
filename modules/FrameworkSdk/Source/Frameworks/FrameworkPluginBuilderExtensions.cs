using System.Text;
using AIO.Sdk;
using AIO.Sdk.Categories;
using AIO.Sdk.Skills;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks
{
    /// <summary>
    /// Registers framework contributors with an AIO MCP plugin builder. A framework plugin's
    /// <c>IAioPlugin.Configure(IPluginBuilder)</c> only needs to call
    /// <c>builder.AddFramework(contributor)</c>: the helper publishes the framework category,
    /// knowledge skill(s) and contributed capabilities (for example a React component-creation
    /// capability).
    /// </summary>
    public static class FrameworkPluginBuilderExtensions
    {
        private static readonly string[] CoreCapabilities =
        [
            "codeintelligence.file.tokens",
            "codeintelligence.symbol.search",
            "codeintelligence.symbol.read",
            "codeintelligence.symbol.context",
            "codeintelligence.code.edit"
        ];

        /// <summary>
        /// Adds a framework contributor to an AIO MCP plugin: registers its category, skills and
        /// capabilities, and attaches the framework skills to capabilities that do not list any.
        /// When the contributor supplies no skills but does supply knowledge, a focused engineering
        /// skill is synthesized with <see cref="FrameworkKnowledgeSkillBuilder"/>.
        /// </summary>
        /// <param name="builder">The AIO MCP plugin builder.</param>
        /// <param name="contributor">The framework contributor to publish.</param>
        /// <returns>The same builder for fluent registration.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="contributor"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the framework descriptor, skill or capability metadata is incomplete.</exception>
        public static IPluginBuilder AddFramework(this IPluginBuilder builder, IFrameworkContributor contributor)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(contributor);

            var descriptor = contributor.Describe()
                ?? throw new ArgumentException("The framework contributor returned no descriptor.", nameof(contributor));
            if (string.IsNullOrWhiteSpace(descriptor.Id))
            {
                throw new ArgumentException("FrameworkDescriptor.Id is required.", nameof(contributor));
            }

            if (string.IsNullOrWhiteSpace(descriptor.Name))
            {
                throw new ArgumentException("FrameworkDescriptor.Name is required.", nameof(contributor));
            }

            var frameworkId = descriptor.Id.Trim();
            var frameworkName = descriptor.Name.Trim();
            var categoryId = string.IsNullOrWhiteSpace(descriptor.CategoryId)
                ? $"software.{Slug(frameworkId)}-engineering"
                : descriptor.CategoryId.Trim();
            var categoryName = string.IsNullOrWhiteSpace(descriptor.CategoryName)
                ? $"{frameworkName} Engineering"
                : descriptor.CategoryName.Trim();

            var knowledge = contributor.GetKnowledge() ?? [];
            var skills = (contributor.GetSkills() ?? []).ToList();
            var capabilities = contributor.GetCapabilities() ?? [];
            if (skills.Count == 0 && knowledge.Count > 0)
            {
                skills.Add(FrameworkKnowledgeSkillBuilder.Build(descriptor, knowledge, capabilities));
            }

            foreach (var skill in skills)
            {
                if (string.IsNullOrWhiteSpace(skill.Id))
                {
                    throw new ArgumentException($"Framework '{frameworkId}' contributed a skill without an Id.", nameof(contributor));
                }
            }

            var skillIds = skills.Select(skill => skill.Id).Distinct(StringComparer.Ordinal).ToList();
            var capabilityIds = capabilities
                .Select(capability => capability.Descriptor?.Id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id!)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var categoryCapabilities = CoreCapabilities
                .Concat(capabilityIds)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var categoryTags = new HashSet<string>(descriptor.Tags ?? [], StringComparer.OrdinalIgnoreCase)
            {
                "framework",
                "codeintelligence"
            };
            if (!string.IsNullOrWhiteSpace(descriptor.Ecosystem))
            {
                categoryTags.Add(descriptor.Ecosystem.Trim());
            }

            categoryTags.Add(frameworkId);
            foreach (var skill in skills)
            {
                AddRange(categoryTags, skill.Categories);
            }

            var examples = (descriptor.Examples ?? []).Where(example => !string.IsNullOrWhiteSpace(example)).ToList();
            if (examples.Count == 0)
            {
                examples.Add($"Review and improve {frameworkName} code using repository conventions");
                examples.Add($"Apply {frameworkName} engineering standards to a feature");
            }

            builder.AddCategory(new TaskCategoryDescriptor
            {
                Id = categoryId,
                Name = categoryName,
                Description = string.IsNullOrWhiteSpace(descriptor.Description)
                    ? $"Framework engineering guidance and capabilities for {frameworkName}."
                    : descriptor.Description,
                Tags = categoryTags.OrderBy(tag => tag, StringComparer.Ordinal).ToList(),
                Capabilities = categoryCapabilities,
                Skills = skillIds,
                Related = descriptor.RecommendedSkills ?? [],
                Examples = examples
            });

            foreach (var skill in skills)
            {
                builder.AddSkill(skill);
            }

            foreach (var capability in capabilities)
            {
                if (capability?.Descriptor is null)
                {
                    throw new ArgumentException($"Framework '{frameworkId}' contributed a capability without a descriptor.", nameof(contributor));
                }

                if (string.IsNullOrWhiteSpace(capability.Descriptor.Id))
                {
                    throw new ArgumentException($"Framework '{frameworkId}' contributed a capability without an Id.", nameof(contributor));
                }

                if (capability.Handler is null)
                {
                    throw new ArgumentException($"Framework capability '{capability.Descriptor.Id}' must supply a handler.", nameof(contributor));
                }

                var capabilityDescriptor = capability.Descriptor;
                if (skillIds.Count > 0 && (capabilityDescriptor.Skills is null || capabilityDescriptor.Skills.Count == 0))
                {
                    capabilityDescriptor = capabilityDescriptor with { Skills = skillIds };
                }

                builder.AddCapability(capabilityDescriptor, capability.Handler);
            }

            return builder;
        }

        private static string Slug(string value)
        {
            var builder = new StringBuilder(value.Length);
            foreach (var character in value.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(character))
                {
                    builder.Append(character);
                }
                else if (character is ' ' or '_' or '.' or '/')
                {
                    builder.Append('-');
                }
            }

            return builder.Length == 0 ? "framework" : builder.ToString().Trim('-');
        }

        private static void AddRange(HashSet<string> target, IReadOnlyList<string>? values)
        {
            if (values is null)
            {
                return;
            }

            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    target.Add(value.Trim());
                }
            }
        }
    }
}
