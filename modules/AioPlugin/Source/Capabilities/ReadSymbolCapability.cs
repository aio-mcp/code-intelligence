using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Symbols;
using AioMcp.Plugins.CodeIntelligence.Plugins;

namespace AioMcp.Plugins.CodeIntelligence.Capabilities
{
    /// <summary>
    /// Capability that returns the full source text of a function, method, class or other symbol,
    /// including an immediately preceding comment block when present.
    /// </summary>
    /// <remarks>
    /// The capability parses the requested file with the registered grammar rules, finds the symbol by
    /// simple or qualified name, and slices its source range. If a contiguous comment block sits directly
    /// before the symbol (only whitespace between them), the comment is prepended to the returned
    /// <c>text</c> and reported separately under <c>comment</c>.
    /// </remarks>
    /// <example>
    /// <code>
    /// {
    ///   "path": "src/Program.cs",
    ///   "name": "ParseExpression",
    ///   "kind": "function"
    /// }
    /// </code>
    /// </example>
    public sealed class ReadSymbolCapability : ICapability
    {
        /// <summary>The stable capability identifier.</summary>
        public const string CapabilityId = "codeintelligence.symbol.read";

        /// <summary>Describes the full-symbol read capability and its discovery tags.</summary>
        /// <returns>The capability descriptor.</returns>
        public CapabilityDescriptor Describe() => new()
        {
            Id = CapabilityId,
            Name = "Read Symbol",
            Description =
                "AUTHORITATIVE CODE INTELLIGENCE CAPABILITY — primary interface for targeted source retrieval. " +
                "Returns the full source of a function, method, procedure, class or other symbol from a project file. " +
                "When a comment block is directly before the symbol, the returned text includes that comment block for context. " +
                "Prefer this over reading entire files with generic tools when inspecting a declaration.",
            Tags = ["file.read", "file.parse", "symbols", "code.read"],
            Categories = ["codeintelligence"],
            Inputs = ["file", "symbol"],
            Outputs = ["source"],
            Permissions = [AioPermission.FileSystemRead],
            InputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "path": {
                      "type": "string",
                      "description": "Project-relative path to the source file or absolute path inside the project root."
                    },
                    "name": {
                      "type": "string",
                      "description": "Symbol name or qualified name to retrieve (for example ParseExpression or Calculator.Multiply)."
                    },
                    "kind": {
                      "description": "Optional declaration kind or array of kinds to disambiguate.",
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
                    "include_comment": {
                      "type": "boolean",
                      "description": "Include a directly preceding comment block in text. Defaults to true."
                    }
                  },
                  "required": ["path", "name"],
                  "additionalProperties": false
                }
                """),
            OutputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "path": { "type": "string" },
                    "name": { "type": "string" },
                    "qualifiedName": { "type": "string" },
                    "kind": { "type": "string" },
                    "line": { "type": "integer" },
                    "column": { "type": "integer" },
                    "symbolStart": { "type": "integer" },
                    "symbolEnd": { "type": "integer" },
                    "start": { "type": "integer" },
                    "end": { "type": "integer" },
                    "hasComment": { "type": "boolean" },
                    "comment": {
                      "type": ["object", "null"],
                      "properties": {
                        "start": { "type": "integer" },
                        "end": { "type": "integer" },
                        "text": { "type": "string" }
                      }
                    },
                    "symbolText": { "type": "string" },
                    "text": { "type": "string" }
                  }
                }
                """)
        };

        /// <summary>Reads the requested symbol source and optionally its preceding comment block.</summary>
        /// <param name="invocation">The capability invocation containing JSON arguments and services.</param>
        /// <param name="cancellationToken">Cancels file reading and parsing.</param>
        /// <returns>The complete symbol payload or a structured failure.</returns>
        public async Task<CapabilityResult> ExecuteAsync(
            CapabilityInvocation invocation,
            CancellationToken cancellationToken)
        {
            LanguagePluginLoader.EnsureLoaded();
            string path;
            string name;
            List<string> kinds;
            bool includeComment;
            try
            {
                path = CapabilityJson.GetRequiredString(invocation.Arguments, "path");
                name = CapabilityJson.GetRequiredString(invocation.Arguments, "name");
                kinds = CapabilityJson.GetOptionalStringList(invocation.Arguments, "kind", "kinds");
                includeComment = CapabilityJson.GetOptionalBool(invocation.Arguments, "include_comment", true);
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

            var readResult = await SymbolService.ReadAsync(
                invocation.Services.Project.RootPath,
                absolutePath,
                name,
                kinds,
                includeComment,
                cancellationToken);

            var outcome = readResult.Outcome;
            if (outcome is null)
            {
                return CapabilityResult.Fail(
                    readResult.Error ?? "The requested symbol could not be read.",
                    readResult.ErrorCode ?? "symbol_read_failed");
            }

            var symbol = outcome.Symbol;
            JsonObject? comment = null;
            if (outcome.CommentStart is not null && outcome.CommentEnd is not null)
            {
                comment = new JsonObject
                {
                    ["start"] = outcome.CommentStart.Value,
                    ["end"] = outcome.CommentEnd.Value,
                    ["text"] = outcome.CommentText ?? string.Empty
                };
            }

            return CapabilityResult.Ok(new JsonObject
            {
                ["path"] = symbol.Path,
                ["name"] = symbol.Name,
                ["qualifiedName"] = symbol.QualifiedName,
                ["kind"] = symbol.Kind,
                ["line"] = symbol.Line,
                ["column"] = symbol.Column,
                ["symbolStart"] = symbol.Start,
                ["symbolEnd"] = symbol.End,
                ["start"] = outcome.ContextStart,
                ["end"] = outcome.ContextEnd,
                ["hasComment"] = comment is not null,
                ["comment"] = comment,
                ["symbolText"] = outcome.SymbolText,
                ["text"] = outcome.Text
            });
        }
    }
}
