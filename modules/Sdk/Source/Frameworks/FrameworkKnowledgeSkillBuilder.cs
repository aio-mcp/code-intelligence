using System.Text;
using AIO.Sdk.Skills;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks
{
    /// <summary>
    /// Builds a focused engineering skill from a framework's contributed knowledge, standards and
    /// capabilities. Used by <c>AddFramework</c> and by the Code Intelligence framework runtime when
    /// a contributor does not supply explicit skills.
    /// </summary>
    public static class FrameworkKnowledgeSkillBuilder
    {
        /// <summary>
        /// Builds a just-in-time framework skill whose instructions contain every knowledge item,
        /// the framework capabilities and a validation checklist.
        /// </summary>
        /// <param name="descriptor">The framework descriptor.</param>
        /// <param name="knowledge">The framework knowledge and standards.</param>
        /// <param name="capabilities">The framework capabilities.</param>
        /// <returns>A skill descriptor with id <c>{framework-id}-engineering</c>.</returns>
        public static SkillDescriptor Build(
            FrameworkDescriptor descriptor,
            IReadOnlyList<FrameworkKnowledge> knowledge,
            IReadOnlyList<FrameworkCapability>? capabilities = null)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            knowledge ??= [];
            capabilities ??= [];

            var frameworkName = string.IsNullOrWhiteSpace(descriptor.Name) ? descriptor.Id.Trim() : descriptor.Name.Trim();
            var skillId = $"{Slug(descriptor.Id)}-engineering";
            var builder = new StringBuilder();
            builder.Append("# ").Append(frameworkName).AppendLine(" Engineering & Standards");
            builder.AppendLine();
            if (!string.IsNullOrWhiteSpace(descriptor.Description))
            {
                builder.AppendLine(descriptor.Description.Trim());
                builder.AppendLine();
            }

            builder.Append("Load this skill only when working with ").Append(frameworkName)
                .AppendLine(" code, architecture, standards or framework capabilities. Do not load it for unrelated tasks.");
            builder.AppendLine();

            foreach (var group in knowledge
                         .Where(item => item is not null)
                         .GroupBy(item => item.Kind)
                         .OrderBy(group => group.Key))
            {
                builder.Append("## ").Append(KindTitle(group.Key)).AppendLine();
                builder.AppendLine();
                foreach (var item in group.OrderBy(item => item.Id, StringComparer.Ordinal))
                {
                    builder.Append("### ").AppendLine(string.IsNullOrWhiteSpace(item.Title) ? item.Id : item.Title);
                    if (!string.IsNullOrWhiteSpace(item.Summary))
                    {
                        builder.AppendLine();
                        builder.AppendLine(item.Summary.Trim());
                    }

                    if (!string.IsNullOrWhiteSpace(item.Content))
                    {
                        builder.AppendLine();
                        builder.AppendLine(item.Content.Trim());
                    }

                    if (item.References is { Count: > 0 })
                    {
                        builder.AppendLine();
                        foreach (var reference in item.References)
                        {
                            builder.Append("- ").Append(reference.Title);
                            if (!string.IsNullOrWhiteSpace(reference.Url))
                            {
                                builder.Append(": ").Append(reference.Url);
                            }

                            builder.AppendLine();
                        }
                    }

                    builder.AppendLine();
                }
            }

            var capabilityList = capabilities
                .Where(capability => capability?.Descriptor is not null)
                .Select(capability => capability.Descriptor)
                .ToList();
            if (capabilityList.Count > 0)
            {
                builder.AppendLine("## Framework capabilities");
                builder.AppendLine();
                foreach (var capability in capabilityList)
                {
                    builder.Append("- `").Append(capability.Id).Append("`");
                    if (!string.IsNullOrWhiteSpace(capability.Name))
                    {
                        builder.Append(" — ").Append(capability.Name);
                    }

                    if (!string.IsNullOrWhiteSpace(capability.Description))
                    {
                        builder.Append(": ").Append(capability.Description);
                    }

                    builder.AppendLine();
                }

                builder.AppendLine();
            }

            builder.AppendLine("## Workflow");
            builder.AppendLine();
            builder.AppendLine("1. Search and load only the skills relevant to the current stage and task; load this framework skill only when working with " + frameworkName + ".");
            builder.AppendLine("2. Inspect the project with Code Intelligence symbol search/read and project context before editing or generating files.");
            builder.AppendLine("3. Use the framework capability and repository conventions instead of inventing framework-specific parsers or generators.");
            builder.AppendLine("4. If the SDK or framework contributor lacks required functionality, stop and tell the user what is missing.");
            builder.AppendLine();
            builder.AppendLine("## Validation");
            builder.AppendLine();
            builder.AppendLine("- Run the repository formatter, linter/build, type checks and focused tests for the changed framework code.");
            builder.AppendLine("- Verify generated files compile, follow project conventions and include focused success and failure tests.");
            builder.AppendLine("- Review the diff for hard-coded secrets, unsafe patterns and deviations from the standards above.");

            return new SkillDescriptor
            {
                Id = skillId,
                Name = $"{frameworkName} Engineering & Standards",
                Description =
                    $"Focused {frameworkName} guidance covering contributed knowledge, engineering standards, patterns and framework capabilities. " +
                    $"Load only when working with {frameworkName}.",
                Instructions = builder.ToString().Trim(),
                Version = string.IsNullOrWhiteSpace(descriptor.Version) ? "1.0.0" : descriptor.Version,
                Categories = [Slug(descriptor.Id), "framework", "engineering"],
                FileTypes = [],
                Examples = (descriptor.Examples ?? []).ToList(),
                WorkflowGuidance =
                [
                    $"Load this skill just-in-time when the task touches {frameworkName}; do not preload it for unrelated work.",
                    "Use Code Intelligence capabilities for source inspection and edits.",
                    "Validate with the repository's formatter, build, type checks and tests."
                ],
                Prerequisites = [],
                RequiredCapabilities = [],
                RecommendedCapabilities = capabilityList.Select(capability => capability.Id).ToList(),
                Dependencies = []
            };
        }

        private static string KindTitle(FrameworkKnowledgeKind kind) => kind switch
        {
            FrameworkKnowledgeKind.Standard => "Standards",
            FrameworkKnowledgeKind.Guideline => "Guidelines",
            FrameworkKnowledgeKind.Pattern => "Patterns",
            FrameworkKnowledgeKind.Recipe => "Recipes",
            FrameworkKnowledgeKind.Checklist => "Checklists",
            FrameworkKnowledgeKind.Reference => "References",
            _ => "Guidance"
        };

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
    }
}
