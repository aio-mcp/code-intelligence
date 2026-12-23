using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Symbols;
using AioMcp.Plugins.CodeIntelligence.Plugins;

namespace AioMcp.Plugins.CodeIntelligence.Capabilities
{
    /// <summary>
    /// Capability that searches project symbols (functions, methods, classes, procedures and more)
    /// extracted from grammar-produced AST nodes.
    /// </summary>
    /// <remarks>
    /// Requires at least one narrowing filter: <c>query</c>, <c>kind</c> or <c>path</c>. Queries support
    /// case-insensitive wildcards (<c>*</c> and <c>?</c>) or substring matching. Symbols are found by
    /// traversing AST nodes whose semantic <c>AstNodeType</c> is a declaration kind.
    /// </remarks>
    /// <example>
    /// <code>
    /// // Find all functions starting with parse:
    /// { "query": "parse*", "kind": "function" }
    ///
    /// // Find classes in a directory:
    /// { "kind": "class", "path": "src/models" }
    /// </code>
    /// </example>
    public sealed class SearchSymbolsCapability : ICapability
    {
        /// <summary>The stable capability identifier.</summary>
        public const string CapabilityId = "codeintelligence.symbol.search";

        private const int DefaultLimit = 50;
        private const int MaxLimit = 200;

        /// <summary>Describes the symbol search capability and its discovery tags.</summary>
        /// <returns>The capability descriptor.</returns>
        public CapabilityDescriptor Describe() => new()
        {
            Id = CapabilityId,
            Name = "Search Symbols",
            Description =
                "AUTHORITATIVE CODE INTELLIGENCE CAPABILITY — primary interface for symbol discovery. " +
                "Searches declarations extracted from grammar ASTs: functions, methods, procedures, classes, interfaces, structs, enums, records and more. " +
                "Supports wildcard queries (* and ?), kind filters and project path filters. Requires at least one narrowing filter (query, kind or path). " +
                "Use before generic grep/ripgrep to locate code declarations and navigation targets.",
            Tags = ["file.read", "file.parse", "symbols", "code.search"],
            Categories = ["codeintelligence"],
            Inputs = ["project"],
            Outputs = ["symbols"],
            Permissions = [AioPermission.FileSystemRead],
            InputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "query": {
                      "type": "string",
                      "description": "Optional symbol name pattern. Supports * and ? wildcards or a case-insensitive substring."
                    },
                    "kind": {
                      "description": "Optional declaration kind or array of kinds: function, method, procedure, class, interface, struct, enum, record, trait, namespace, module, package, constructor, property, field, variable, constant, parameter, delegate, event, macro, lambda, type-alias.",
                      "oneOf": [
                        { "type": "string" },
                        { "type": "array", "items": { "type": "string" } }
                      ]
                    },
                    "kinds": {
                      "description": "Alias for kind, accepting a string or array of declaration kinds.",
                      "oneOf": [
                        { "type": "string" },
                        { "type": "array", "items": { "type": "string" } }
                      ]
                    },
                    "path": {
                      "type": "string",
                      "description": "Optional file, directory or wildcard path relative to the project root (for example src/**/*.cs)."
                    },
                    "offset": {
                      "type": "integer",
                      "minimum": 0,
                      "description": "Optional result offset. Defaults to 0."
                    },
                    "limit": {
                      "type": "integer",
                      "minimum": 1,
                      "maximum": 200,
                      "description": "Optional maximum results. Defaults to 50, max 200."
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
                    "query": { "type": ["string", "null"] },
                    "path": { "type": ["string", "null"] },
                    "total": { "type": "integer" },
                    "count": { "type": "integer" },
                    "offset": { "type": "integer" },
                    "limit": { "type": "integer" },
                    "truncated": { "type": "boolean" },
                    "filesScanned": { "type": "integer" },
                    "symbols": {
                      "type": "array",
                      "items": {
                        "type": "object",
                        "properties": {
                          "name": { "type": "string" },
                          "qualifiedName": { "type": "string" },
                          "kind": { "type": "string" },
                          "path": { "type": "string" },
                          "start": { "type": "integer" },
                          "end": { "type": "integer" },
                          "line": { "type": "integer" },
                          "column": { "type": "integer" }
                        }
                      }
                    }
                  }
                }
                """)
        };

        /// <summary>Searches project symbols matching the supplied filters.</summary>
        /// <param name="invocation">The capability invocation containing JSON arguments and services.</param>
        /// <param name="cancellationToken">Cancels file scanning and parsing.</param>
        /// <returns>A successful result with compact symbol summaries or a structured failure.</returns>
        public async Task<CapabilityResult> ExecuteAsync(
            CapabilityInvocation invocation,
            CancellationToken cancellationToken)
        {
            LanguagePluginLoader.EnsureLoaded();
            string? query;
            string? pathArgument;
            List<string> kinds;
            int offset;
            int limit;
            try
            {
                query = CapabilityJson.GetOptionalString(invocation.Arguments, "query");
                pathArgument = CapabilityJson.GetOptionalString(invocation.Arguments, "path");
                kinds = CapabilityJson.GetOptionalStringList(invocation.Arguments, "kind", "kinds");
                offset = CapabilityJson.GetOptionalInt(invocation.Arguments, "offset") ?? 0;
                limit = Math.Clamp(CapabilityJson.GetOptionalInt(invocation.Arguments, "limit") ?? DefaultLimit, 1, MaxLimit);
            }
            catch (ArgumentException ex)
            {
                return CapabilityResult.Fail(ex.Message, "invalid_arguments");
            }

            if (string.IsNullOrWhiteSpace(query) &&
                kinds.Count == 0 &&
                string.IsNullOrWhiteSpace(pathArgument))
            {
                return CapabilityResult.Fail(
                    "Provide at least one narrowing filter: query, kind or path.",
                    "invalid_arguments");
            }

            if (offset < 0)
            {
                return CapabilityResult.Fail("Argument 'offset' must be zero or greater.", "invalid_arguments");
            }

            if (!SymbolService.TryParseKindFilter(kinds, out var kindMask, out var kindError))
            {
                return CapabilityResult.Fail(kindError ?? "Invalid symbol kind filter.", "invalid_arguments");
            }

            if (!FileExtensionRuntime.HasHandlers)
            {
                return CapabilityResult.Fail(
                    FileExtensionRuntime.BuildNoHandlerMessage(pathArgument ?? "project"),
                    "no_file_handler");
            }

            var rootPath = invocation.Services.Project.RootPath;
            string? searchPath = null;
            string? wildcardPath = null;
            if (!string.IsNullOrWhiteSpace(pathArgument))
            {
                if (pathArgument.Contains('*') || pathArgument.Contains('?'))
                {
                    wildcardPath = pathArgument.Replace('\\', '/');
                }
                else
                {
                    try
                    {
                        searchPath = invocation.Services.Project.ResolvePath(pathArgument);
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        return CapabilityResult.Fail(ex.Message, "path_outside_project");
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        return CapabilityResult.Fail(ex.Message, "invalid_path");
                    }

                    if (!File.Exists(searchPath) && !Directory.Exists(searchPath))
                    {
                        return CapabilityResult.Fail($"Path '{pathArgument}' was not found.", "file_not_found");
                    }

                    if (File.Exists(searchPath))
                    {
                        var relativePath = Path.GetRelativePath(rootPath, searchPath).Replace('\\', '/');
                        if (!FileExtensionRuntime.IsHandled(relativePath))
                        {
                            return CapabilityResult.Fail(FileExtensionRuntime.BuildNoHandlerMessage(relativePath), "no_file_handler");
                        }
                    }
                }
            }

            var outcome = await SymbolService.SearchAsync(
                rootPath,
                searchPath,
                wildcardPath,
                query,
                kindMask,
                offset,
                limit,
                cancellationToken);

            var symbols = new JsonArray();
            foreach (var symbol in outcome.Symbols)
            {
                symbols.Add(new JsonObject
                {
                    ["name"] = symbol.Name,
                    ["qualifiedName"] = symbol.QualifiedName,
                    ["kind"] = symbol.Kind,
                    ["path"] = symbol.Path,
                    ["start"] = symbol.Start,
                    ["end"] = symbol.End,
                    ["line"] = symbol.Line,
                    ["column"] = symbol.Column
                });
            }

            var kindsJson = new JsonArray();
            foreach (var kind in kinds)
            {
                kindsJson.Add(kind);
            }

            return CapabilityResult.Ok(new JsonObject
            {
                ["query"] = query,
                ["kinds"] = kindsJson,
                ["path"] = pathArgument,
                ["total"] = outcome.Total,
                ["count"] = symbols.Count,
                ["offset"] = offset,
                ["limit"] = limit,
                ["truncated"] = offset + symbols.Count < outcome.Total,
                ["filesScanned"] = outcome.FilesScanned,
                ["symbols"] = symbols
            });
        }
    }
}
