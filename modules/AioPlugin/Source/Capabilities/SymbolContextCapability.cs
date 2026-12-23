using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Plugins;
using AioMcp.Plugins.CodeIntelligence.Symbols;

namespace AioMcp.Plugins.CodeIntelligence.Capabilities
{
    /// <summary>
    /// Returns focused structural context for one symbol: declaration text with documentation
    /// comment, enclosing namespaces/types, sibling members and project references. This lets an
    /// agent investigate a specific issue without reading unrelated files.
    /// </summary>
    public sealed class SymbolContextCapability : ICapability
    {
        /// <summary>The stable capability identifier.</summary>
        public const string CapabilityId = "codeintelligence.symbol.context";

        private const int DefaultMaxReferences = 50;
        private const int MaxReferencesLimit = 500;

        /// <summary>Describes the symbol context capability.</summary>
        public CapabilityDescriptor Describe() => new()
        {
            Id = CapabilityId,
            Name = "Read Symbol Context",
            Description =
                "AUTHORITATIVE CODE INTELLIGENCE CAPABILITY — primary interface for structural context and references. " +
                "Returns targeted context for one symbol: declaration with comment, enclosing namespaces/types, " +
                "sibling members in the same container and identifier references across project files. " +
                "Use before refactoring, investigating a method/type, assessing dependencies or replacing generic grep-based reference discovery.",
            Tags = ["file.read", "file.parse", "symbols", "context", "references", "code.search"],
            Categories = ["codeintelligence"],
            Inputs = ["file", "symbol"],
            Outputs = ["context", "references"],
            Permissions = [AioPermission.FileSystemRead],
            InputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "path": { "type": "string", "description": "Project-relative path to the source file." },
                    "name": { "type": "string", "description": "Symbol name or qualified name to inspect." },
                    "kind": {
                      "description": "Optional declaration kind or array of kinds.",
                      "oneOf": [{ "type": "string" }, { "type": "array", "items": { "type": "string" } }]
                    },
                    "kinds": {
                      "description": "Alias for kind.",
                      "oneOf": [{ "type": "string" }, { "type": "array", "items": { "type": "string" } }]
                    },
                    "include_comment": { "type": "boolean", "description": "Include preceding comment block. Defaults to true." },
                    "include_references": { "type": "boolean", "description": "Scan project files for references. Defaults to true." },
                    "max_references": { "type": "integer", "minimum": 1, "maximum": 500, "description": "Maximum references returned. Defaults to 50." }
                  },
                  "required": ["path", "name"],
                  "additionalProperties": false
                }
                """)
        };

        /// <summary>Builds the focused context payload.</summary>
        public async Task<CapabilityResult> ExecuteAsync(
            CapabilityInvocation invocation,
            CancellationToken cancellationToken)
        {
            LanguagePluginLoader.EnsureLoaded();
            string path;
            string name;
            List<string> kinds;
            bool includeComment;
            bool includeReferences;
            int maxReferences;
            try
            {
                path = CapabilityJson.GetRequiredString(invocation.Arguments, "path");
                name = CapabilityJson.GetRequiredString(invocation.Arguments, "name");
                kinds = CapabilityJson.GetOptionalStringList(invocation.Arguments, "kind", "kinds");
                includeComment = CapabilityJson.GetOptionalBool(invocation.Arguments, "include_comment", true);
                includeReferences = CapabilityJson.GetOptionalBool(invocation.Arguments, "include_references", true);
                maxReferences = Math.Clamp(
                    CapabilityJson.GetOptionalInt(invocation.Arguments, "max_references") ?? DefaultMaxReferences,
                    1,
                    MaxReferencesLimit);
            }
            catch (ArgumentException ex)
            {
                return CapabilityResult.Fail(ex.Message, "invalid_arguments");
            }

            string absolutePath;
            try
            {
                absolutePath = invocation.Services.Project.ResolvePath(path);
            }
            catch (UnauthorizedAccessException ex)
            {
                return CapabilityResult.Fail(ex.Message, "path_outside_project");
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return CapabilityResult.Fail(ex.Message, "invalid_path");
            }

            if (!File.Exists(absolutePath))
            {
                return CapabilityResult.Fail($"File '{path}' was not found.", "file_not_found");
            }

            var relativePath = Path.GetRelativePath(invocation.Services.Project.RootPath, absolutePath).Replace('\\', '/');
            if (FileExtensionRuntime.FindHandler(relativePath) is null)
            {
                return CapabilityResult.Fail(FileExtensionRuntime.BuildNoHandlerMessage(relativePath), "no_file_handler");
            }

            var result = await SymbolContextService.BuildAsync(
                invocation.Services.Project.RootPath,
                absolutePath,
                name,
                kinds,
                includeComment,
                includeReferences,
                maxReferences,
                cancellationToken);

            var outcome = result.Outcome;
            if (outcome is null)
            {
                return CapabilityResult.Fail(
                    result.Error ?? "The requested symbol context could not be built.",
                    result.ErrorCode ?? "symbol_context_failed");
            }

            var read = outcome.Read;
            var symbol = read.Symbol;
            var containers = new JsonArray();
            foreach (var container in outcome.Containers)
            {
                containers.Add(SymbolContextService.SymbolJson(container));
            }

            var siblings = new JsonArray();
            foreach (var sibling in outcome.Siblings)
            {
                siblings.Add(SymbolContextService.SymbolJson(sibling));
            }

            var references = new JsonArray();
            foreach (var reference in outcome.References)
            {
                references.Add(new JsonObject
                {
                    ["path"] = reference.Path,
                    ["start"] = reference.Start,
                    ["end"] = reference.End,
                    ["line"] = reference.Line,
                    ["column"] = reference.Column,
                    ["context"] = reference.Context
                });
            }

            JsonObject? comment = null;
            if (read.CommentStart is not null && read.CommentEnd is not null)
            {
                comment = new JsonObject
                {
                    ["start"] = read.CommentStart.Value,
                    ["end"] = read.CommentEnd.Value,
                    ["text"] = read.CommentText ?? string.Empty
                };
            }

            return CapabilityResult.Ok(new JsonObject
            {
                ["symbol"] = SymbolContextService.SymbolJson(symbol),
                ["declaration"] = new JsonObject
                {
                    ["hasComment"] = comment is not null,
                    ["comment"] = comment,
                    ["symbolText"] = read.SymbolText,
                    ["text"] = read.Text
                },
                ["containers"] = containers,
                ["siblings"] = siblings,
                ["references"] = references,
                ["referenceCount"] = outcome.References.Count,
                ["referencesTruncated"] = outcome.ReferencesTruncated,
                ["filesScanned"] = outcome.FilesScanned
            });
        }
    }
}
