using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Frameworks;
using AioMcp.Plugins.CodeIntelligence.Plugins;
using AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks;

namespace AioMcp.Plugins.CodeIntelligence.Capabilities
{
    /// <summary>
    /// Queries framework knowledge, engineering standards and contributed framework capabilities
    /// registered by framework plugins through the Code Intelligence Framework SDK.
    /// </summary>
    public sealed class FrameworkKnowledgeCapability : ICapability
    {
        /// <summary>The stable capability identifier.</summary>
        public const string CapabilityId = "codeintelligence.framework.knowledge";

        /// <summary>Describes the framework knowledge capability.</summary>
        public CapabilityDescriptor Describe() => new()
        {
            Id = CapabilityId,
            Name = "Framework Knowledge & Standards",
            Description =
                "Returns framework knowledge, engineering standards, patterns, recipes and contributed capabilities published by framework plugins " +
                "(for example React component standards and a component-creation capability). Supports filtering by framework, kind, tag or text query, " +
                "and reports which registered frameworks are detected in the current project. Load framework skills only when working on that framework.",
            Tags = ["codeintelligence", "framework", "knowledge", "standards", "guidelines", "skills", "discovery"],
            Categories = ["codeintelligence"],
            Inputs = ["project"],
            Outputs = ["guidance"],
            Permissions = [AioPermission.FileSystemRead],
            InputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "framework": {
                      "type": "string",
                      "description": "Optional framework id or name filter (for example react)."
                    },
                    "kind": {
                      "description": "Optional knowledge kind filter: guidance, standard, guideline, pattern, recipe, checklist or reference.",
                      "oneOf": [
                        { "type": "string" },
                        { "type": "array", "items": { "type": "string" } }
                      ]
                    },
                    "tag": {
                      "description": "Optional tag or array of tags that a knowledge item must match.",
                      "oneOf": [
                        { "type": "string" },
                        { "type": "array", "items": { "type": "string" } }
                      ]
                    },
                    "query": {
                      "type": "string",
                      "description": "Optional case-insensitive substring matched against knowledge id, title, summary, content and tags."
                    },
                    "include_content": {
                      "type": "boolean",
                      "description": "Include full knowledge content. Defaults to true."
                    }
                  },
                  "additionalProperties": false
                }
                """),
            OutputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "frameworkCount": { "type": "integer" },
                    "frameworks": { "type": "array", "items": { "type": "object" } },
                    "detectedFrameworks": { "type": "array", "items": { "type": "string" } },
                    "guidance": { "type": "string" }
                  }
                }
                """)
        };

        /// <summary>Returns filtered framework knowledge and detected framework ids.</summary>
        public Task<CapabilityResult> ExecuteAsync(CapabilityInvocation invocation, CancellationToken cancellationToken)
        {
            LanguagePluginLoader.EnsureLoaded();
            string? frameworkFilter;
            string? query;
            bool includeContent;
            List<string> kindValues;
            List<string> tagValues;
            try
            {
                var arguments = invocation.Arguments;
                frameworkFilter = CapabilityJson.GetOptionalString(arguments, "framework");
                query = CapabilityJson.GetOptionalString(arguments, "query");
                kindValues = CapabilityJson.GetOptionalStringList(arguments, "kind", "kinds");
                tagValues = CapabilityJson.GetOptionalStringList(arguments, "tag", "tags");
                includeContent = CapabilityJson.GetOptionalBool(arguments, "include_content", true);
            }
            catch (ArgumentException ex)
            {
                return Task.FromResult(CapabilityResult.Fail(ex.Message, "invalid_arguments"));
            }

            var kindFilter = new HashSet<FrameworkKnowledgeKind>();
            foreach (var rawKind in kindValues)
            {
                if (!Enum.TryParse<FrameworkKnowledgeKind>(rawKind.Trim(), ignoreCase: true, out var parsedKind))
                {
                    return Task.FromResult(CapabilityResult.Fail(
                        $"Unknown framework knowledge kind '{rawKind}'. Use guidance, standard, guideline, pattern, recipe, checklist or reference.",
                        "invalid_arguments"));
                }

                kindFilter.Add(parsedKind);
            }

            var tagFilter = new HashSet<string>(tagValues.Select(tag => tag.Trim()), StringComparer.OrdinalIgnoreCase);
            var entries = FrameworkRuntime.GetEntries();
            if (!string.IsNullOrWhiteSpace(frameworkFilter))
            {
                entries = entries
                    .Where(entry =>
                        string.Equals(entry.Descriptor.Id, frameworkFilter.Trim(), StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(entry.Descriptor.Name, frameworkFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (entries.Count == 0)
                {
                    return Task.FromResult(CapabilityResult.Fail(
                        $"No framework contributor named '{frameworkFilter}' is registered. Registered frameworks: {FormatRegisteredFrameworks()}.",
                        "framework_not_found"));
                }
            }

            var detectedIds = FrameworkRuntime.Detect(invocation.Services.Project.RootPath)
                .Select(entry => entry.Descriptor.Id)
                .ToList();
            var detectedSet = new HashSet<string>(detectedIds, StringComparer.OrdinalIgnoreCase);
            var frameworks = new JsonArray();
            foreach (var entry in entries.OrderBy(entry => entry.Descriptor.Id, StringComparer.OrdinalIgnoreCase))
            {
                var knowledge = entry.Knowledge
                    .Where(item => item is not null)
                    .Where(item => kindFilter.Count == 0 || kindFilter.Contains(item.Kind))
                    .Where(item => tagFilter.Count == 0 || (item.Tags ?? []).Any(tag => tagFilter.Contains(tag)))
                    .Where(item => string.IsNullOrWhiteSpace(query) || MatchesQuery(item, query))
                    .Select(item => BuildKnowledgeJson(item, includeContent))
                    .ToArray();
                var capabilityIds = entry.Capabilities
                    .Select(capability => capability.Descriptor?.Id)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => id!)
                    .ToArray();
                var skillIds = entry.Skills.Select(skill => skill.Id).ToArray();
                frameworks.Add(new JsonObject
                {
                    ["id"] = entry.Descriptor.Id,
                    ["name"] = entry.Descriptor.Name,
                    ["description"] = entry.Descriptor.Description,
                    ["ecosystem"] = entry.Descriptor.Ecosystem,
                    ["languages"] = ToArray(entry.Descriptor.Languages ?? []),
                    ["tags"] = ToArray(entry.Descriptor.Tags ?? []),
                    ["website"] = entry.Descriptor.Website,
                    ["categoryId"] = CategoryId(entry.Descriptor),
                    ["recommendedSkills"] = ToArray((entry.Descriptor.RecommendedSkills ?? []).Concat(skillIds)),
                    ["skills"] = ToArray(skillIds),
                    ["capabilities"] = ToArray(capabilityIds),
                    ["detection"] = new JsonObject
                    {
                        ["packages"] = ToArray(entry.Detection.Packages ?? []),
                        ["files"] = ToArray(entry.Detection.Files ?? []),
                        ["fileExtensions"] = ToArray(entry.Detection.FileExtensions ?? []),
                        ["importMarkers"] = ToArray(entry.Detection.ImportMarkers ?? [])
                    },
                    ["knowledgeCount"] = knowledge.Length,
                    ["knowledge"] = new JsonArray(knowledge)
                });
            }

            var payload = new JsonObject
            {
                ["frameworkCount"] = frameworks.Count,
                ["frameworks"] = frameworks,
                ["detectedFrameworks"] = ToArray(detectedIds),
                ["guidance"] =
                    "Framework knowledge is contributed by framework plugins. Use only the standards and knowledge relevant to the current task, " +
                    "and load a framework's skill just-in-time when working on that framework. If a framework capability or standard is missing, tell the user."
            };
            return Task.FromResult(CapabilityResult.Ok(payload));
        }

        private static bool MatchesQuery(FrameworkKnowledge item, string query)
        {
            var needle = query.Trim();
            if (needle.Length == 0)
            {
                return true;
            }

            return Contains(item.Id, needle) ||
                   Contains(item.Title, needle) ||
                   Contains(item.Summary, needle) ||
                   Contains(item.Content, needle) ||
                   (item.Tags ?? []).Any(tag => Contains(tag, needle));
        }

        private static bool Contains(string? value, string needle) =>
            !string.IsNullOrEmpty(value) && value.Contains(needle, StringComparison.OrdinalIgnoreCase);

        private static JsonObject BuildKnowledgeJson(FrameworkKnowledge item, bool includeContent)
        {
            var references = new JsonArray();
            foreach (var reference in item.References ?? [])
            {
                references.Add(new JsonObject
                {
                    ["title"] = reference.Title,
                    ["url"] = reference.Url,
                    ["description"] = reference.Description
                });
            }

            var result = new JsonObject
            {
                ["id"] = item.Id,
                ["kind"] = item.Kind.ToString().ToLowerInvariant(),
                ["title"] = item.Title,
                ["summary"] = item.Summary,
                ["tags"] = ToArray(item.Tags ?? []),
                ["references"] = references
            };
            if (includeContent)
            {
                result["content"] = item.Content;
            }

            return result;
        }

        private static string CategoryId(FrameworkDescriptor descriptor)
        {
            if (!string.IsNullOrWhiteSpace(descriptor.CategoryId))
            {
                return descriptor.CategoryId;
            }

            var builder = new StringBuilder();
            foreach (var character in descriptor.Id.Trim().ToLowerInvariant())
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

            return $"software.{builder.ToString().Trim('-')}-engineering";
        }

        private static string FormatRegisteredFrameworks()
        {
            var ids = FrameworkRuntime.GetEntries().Select(entry => entry.Descriptor.Id).OrderBy(id => id, StringComparer.Ordinal).ToList();
            return ids.Count == 0 ? "(none registered)" : string.Join(", ", ids);
        }

        private static JsonArray ToArray(IEnumerable<string> values) =>
            new(values
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.Ordinal)
                .Select(value => (JsonNode?)value)
                .ToArray());
    }
}
