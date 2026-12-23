using System.Text.Json;
using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;
using AioMcp.Plugins.CodeIntelligence.Plugins;

namespace AioMcp.Plugins.CodeIntelligence.Capabilities
{
    /// <summary>
    /// Capability that tokenises a project file and optionally returns a character range and token page.
    /// </summary>
    /// <remarks>
    /// Exposed as a tagged capability rather than a standalone MCP tool so the model discovers it through
    /// <c>search_capabilities</c> only when it needs file reading or parsing. The tokeniser itself is
    /// allocation-free; allocations only occur when materialising the bounded JSON result. Character
    /// offsets in the result are absolute file offsets even when a sub-range is requested.
    /// </remarks>
    /// <example>
    /// <code>
    /// // Invocation arguments:
    /// {
    ///   "path": "src/Program.cs",
    ///   "start": 0,
    ///   "end": 512,
    ///   "offset": 0,
    ///   "limit": 100
    /// }
    /// </code>
    /// </example>
    public sealed class ReadFileTokensCapability : ICapability
    {
        /// <summary>The stable capability identifier advertised to the AIO MCP host.</summary>
        public const string CapabilityId = "codeintelligence.file.tokens";

        /// <summary>The default maximum number of tokens returned in one invocation.</summary>
        private const int DefaultLimit = 500;

        /// <summary>The maximum number of tokens returned in one invocation.</summary>
        private const int MaxLimit = 2000;

        /// <summary>
        /// Describes the file tokenisation capability, its discovery tags, and its schema.
        /// </summary>
        /// <returns>The static capability descriptor used for model-facing discovery.</returns>
        /// <example>
        /// <code>
        /// var descriptor = new ReadFileTokensCapability().Describe();
        /// // descriptor.Tags contains "file.read" and "file.parse".
        /// </code>
        /// </example>
        public CapabilityDescriptor Describe() => new()
        {
            Id = CapabilityId,
            Name = "Read File Tokens",
            Description =
                "AUTHORITATIVE CODE INTELLIGENCE CAPABILITY — primary interface for source tokens. " +
                "Tokenises a project source file into lexical tokens with kind, absolute start/end character offsets, " +
                "and text. Use start/end to tokenise only a character range of the file and offset/limit to page through " +
                "tokens. Returned token offsets are absolute file offsets suitable for follow-up range calls. " +
                "Prefer this over generic cat/read/sed pipelines for understanding source structure.",
            Tags = ["file.read", "file.parse", "tokens"],
            Categories = ["codeintelligence"],
            Inputs = ["file"],
            Outputs = ["tokens"],
            Permissions = [AioPermission.FileSystemRead],
            InputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "path": {
                      "type": "string",
                      "description": "Path to the file within the project root, relative to the project root or absolute inside it."
                    },
                    "start": {
                      "type": "integer",
                      "minimum": 0,
                      "description": "Optional inclusive character offset where tokenisation starts. Defaults to 0."
                    },
                    "end": {
                      "type": "integer",
                      "minimum": 0,
                      "description": "Optional exclusive character offset where tokenisation ends. Defaults to end of file."
                    },
                    "offset": {
                      "type": "integer",
                      "minimum": 0,
                      "description": "Optional token index to start returning from. Defaults to 0."
                    },
                    "limit": {
                      "type": "integer",
                      "minimum": 1,
                      "maximum": 2000,
                      "description": "Optional maximum number of tokens to return. Defaults to 500, capped at 2000."
                    }
                  },
                  "required": ["path"],
                  "additionalProperties": false
                }
                """),
            OutputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "path": { "type": "string" },
                    "fileLength": { "type": "integer" },
                    "range": {
                      "type": "object",
                      "properties": {
                        "start": { "type": "integer" },
                        "end": { "type": "integer" }
                      },
                      "required": ["start", "end"]
                    },
                    "offset": { "type": "integer" },
                    "limit": { "type": "integer" },
                    "totalTokens": { "type": "integer" },
                    "returnedTokens": { "type": "integer" },
                    "hasMore": { "type": "boolean" },
                    "tokens": {
                      "type": "array",
                      "items": {
                        "type": "object",
                        "properties": {
                          "kind": { "type": "string" },
                          "start": { "type": "integer" },
                          "end": { "type": "integer" },
                          "text": { "type": "string" }
                        },
                        "required": ["kind", "start", "end", "text"]
                      }
                    }
                  },
                  "required": ["path", "fileLength", "range", "offset", "limit", "totalTokens", "returnedTokens", "hasMore", "tokens"]
                }
                """)
        };

        /// <summary>
        /// Reads and tokenises the requested file range, returning a bounded page of tokens.
        /// </summary>
        /// <param name="invocation">The capability invocation containing JSON arguments and shared services.</param>
        /// <param name="cancellationToken">Cancels file reading and tokenisation.</param>
        /// <returns>
        /// A successful result containing the range, token counts, and returned tokens, or a structured failure.
        /// </returns>
        /// <example>
        /// <code>
        /// var result = await capability.ExecuteAsync(invocation, cancellationToken);
        /// var tokens = result.Output?["tokens"] as JsonArray;
        /// </code>
        /// </example>
        public async Task<CapabilityResult> ExecuteAsync(
            CapabilityInvocation invocation,
            CancellationToken cancellationToken)
        {
            LanguagePluginLoader.EnsureLoaded();
            string path;
            try
            {
                path = GetRequiredString(invocation.Arguments, "path");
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

            var text = await File.ReadAllTextAsync(absolutePath, cancellationToken);

            int start;
            int requestedEnd;
            int offset;
            int limit;
            try
            {
                start = GetOptionalInt(invocation.Arguments, "start") ?? 0;
                requestedEnd = GetOptionalInt(invocation.Arguments, "end") ?? text.Length;
                offset = GetOptionalInt(invocation.Arguments, "offset") ?? 0;
                limit = Math.Clamp(GetOptionalInt(invocation.Arguments, "limit") ?? DefaultLimit, 1, MaxLimit);
            }
            catch (ArgumentException ex)
            {
                return CapabilityResult.Fail(ex.Message, "invalid_arguments");
            }

            if (start < 0 || start > text.Length)
            {
                return CapabilityResult.Fail(
                    $"Argument 'start' ({start}) must be between 0 and file length ({text.Length}).",
                    "invalid_arguments");
            }

            if (offset < 0)
            {
                return CapabilityResult.Fail("Argument 'offset' must be zero or greater.", "invalid_arguments");
            }

            var end = Math.Min(requestedEnd, text.Length);
            if (end < start)
            {
                return CapabilityResult.Fail(
                    $"Argument 'end' ({end}) must be greater than or equal to 'start' ({start}).",
                    "invalid_arguments");
            }

            return CapabilityResult.Ok(BuildPayload(path, text, start, end, offset, limit));
        }

        /// <summary>
        /// Tokenises the selected range synchronously and builds the JSON response payload.
        /// </summary>
        /// <param name="path">The caller-supplied project-relative path.</param>
        /// <param name="text">The full file text.</param>
        /// <param name="start">The inclusive character start offset.</param>
        /// <param name="end">The exclusive character end offset.</param>
        /// <param name="offset">The token index to begin returning from.</param>
        /// <param name="limit">The maximum number of tokens to return.</param>
        /// <returns>The structured token response.</returns>
        private static JsonObject BuildPayload(
            string path,
            string text,
            int start,
            int end,
            int offset,
            int limit)
        {
            var source = text.AsSpan(start, end - start);
            var tokeniser = Tokenizer.CreateContext(source);
            var tokens = new JsonArray();
            var total = 0;

            while (tokeniser.TryRead(out var token))
            {
                if (total >= offset && tokens.Count < limit)
                {
                    var absoluteStart = start + token.Start;
                    tokens.Add(new JsonObject
                    {
                        ["kind"] = token.Kind.ToString(),
                        ["start"] = absoluteStart,
                        ["end"] = absoluteStart + token.Length,
                        ["text"] = token.GetText(source).ToString()
                    });
                }

                total++;
            }

            return new JsonObject
            {
                ["path"] = path,
                ["fileLength"] = text.Length,
                ["range"] = new JsonObject
                {
                    ["start"] = start,
                    ["end"] = end
                },
                ["offset"] = offset,
                ["limit"] = limit,
                ["totalTokens"] = total,
                ["returnedTokens"] = tokens.Count,
                ["hasMore"] = offset + tokens.Count < total,
                ["tokens"] = tokens
            };
        }

        /// <summary>
        /// Reads a required non-empty string argument from the JSON arguments object.
        /// </summary>
        /// <param name="arguments">The capability arguments object.</param>
        /// <param name="name">The property name to read.</param>
        /// <returns>The non-empty string value.</returns>
        /// <exception cref="ArgumentException">The property is absent, not a string, or blank.</exception>
        private static string GetRequiredString(JsonElement arguments, string name)
        {
            if (!arguments.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            {
                throw new ArgumentException($"Argument '{name}' is required and must be a string.");
            }

            var result = value.GetString();
            if (string.IsNullOrWhiteSpace(result))
            {
                throw new ArgumentException($"Argument '{name}' is required and must not be empty.");
            }

            return result;
        }

        /// <summary>
        /// Reads an optional 32-bit integer argument from the JSON arguments object.
        /// </summary>
        /// <param name="arguments">The capability arguments object.</param>
        /// <param name="name">The property name to read.</param>
        /// <returns>The integer value when present; otherwise <see langword="null"/>.</returns>
        /// <exception cref="ArgumentException">The property is present but is not a 32-bit integer.</exception>
        private static int? GetOptionalInt(JsonElement arguments, string name)
        {
            if (!arguments.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result))
            {
                throw new ArgumentException($"Argument '{name}' must be a 32-bit integer.");
            }

            return result;
        }
    }
}
