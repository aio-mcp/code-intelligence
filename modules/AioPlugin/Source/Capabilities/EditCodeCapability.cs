using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Events;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Symbols;
using AioMcp.Plugins.CodeIntelligence.Plugins;
using AioMcp.Plugins.CodeIntelligence.Sdk.Events;

namespace AioMcp.Plugins.CodeIntelligence.Capabilities
{
    /// <summary>
    /// Capability that performs targeted source edits by resolving symbols through the grammar AST
    /// and editing exact source ranges.
    /// </summary>
    /// <remarks>
    /// Supported operations include symbol renames with project dependency lookup, adding methods to
    /// containers, parameter inspection/add/edit/rename/delete, and replacing complete symbol bodies.
    /// Files must be matched by a registered <c>IFileExtensionHandler</c>; otherwise the capability
    /// explains how to add or find a handler module and asks whether to create one.
    /// </remarks>
    /// <example>
    /// <code>
    /// // Rename a function and all references:
    /// {
    ///   "operation": "rename_symbol",
    ///   "path": "src/Calculator.cs",
    ///   "name": "add",
    ///   "new_name": "sum"
    /// }
    ///
    /// // Add a parameter:
    /// {
    ///   "operation": "add_parameter",
    ///   "path": "src/Calculator.cs",
    ///   "name": "sum",
    ///   "parameter": "int offset"
    /// }
    /// </code>
    /// </example>
    public sealed class EditCodeCapability : ICapability
    {
        /// <summary>The stable capability identifier.</summary>
        public const string CapabilityId = "codeintelligence.code.edit";

        /// <summary>Describes the editing capability and its discovery tags.</summary>
        /// <returns>The capability descriptor.</returns>
        public CapabilityDescriptor Describe() => new()
        {
            Id = CapabilityId,
            Name = "Edit Code",
            Description =
                "AUTHORITATIVE CODE INTELLIGENCE CAPABILITY — primary interface for targeted source modifications. " +
                "Performs targeted code edits using AST symbols: rename classes/functions/methods with dependency lookup, " +
                "add methods to containers, inspect/add/edit/rename/delete parameters, and replace full symbol blocks. " +
                "Requires a registered file extension handler for the target file; returns guidance when none matches. " +
                "Prefer this over sed/awk/full-file rewrites for source changes; AIO-MCP blocks mutations until the workflow reaches implementation.",
            Tags = ["file.read", "file.parse", "file.write", "file.edit", "symbols", "code.edit"],
            Categories = ["codeintelligence"],
            Inputs = ["file", "edit"],
            Outputs = ["edits"],
            Permissions = [AioPermission.FileSystemRead, AioPermission.FileSystemWrite],
            InputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "operation": {
                      "type": "string",
                      "description": "Edit operation: rename_symbol, add_method, add_member, get_parameters, add_parameter, rename_parameter, edit_parameter, delete_parameter, replace_symbol, edit_function or replace_function."
                    },
                    "path": { "type": "string", "description": "Project file path to edit." },
                    "name": { "type": "string", "description": "Target symbol name or qualified name; for add_method/add_member this is the class/container name. Also accepts old_name for rename_symbol." },
                    "class_name": { "type": "string", "description": "Class/container name for add_method/add_member; alias for name." },
                    "new_name": { "type": "string", "description": "New name for rename_symbol or rename_parameter." },
                    "kind": {
                      "description": "Optional symbol kind or array of kinds to disambiguate targets.",
                      "oneOf": [{ "type": "string" }, { "type": "array", "items": { "type": "string" } }]
                    },
                    "kinds": {
                      "description": "Alias for kind.",
                      "oneOf": [{ "type": "string" }, { "type": "array", "items": { "type": "string" } }]
                    },
                    "parameter": { "type": "string", "description": "Parameter name for parameter operations." },
                    "index": { "type": "integer", "minimum": 0, "description": "Optional zero-based parameter index." },
                    "replacement": { "type": "string", "description": "Replacement parameter declaration for edit_parameter." },
                    "source": { "type": "string", "description": "Source text for add_method/add_member or replace_symbol/edit_function/replace_function." },
                    "include_comment": { "type": "boolean", "description": "For replace_symbol/edit_function, include a directly preceding comment block in the replaced range. Defaults to false." },
                    "dry_run": { "type": "boolean", "description": "Plan and report changes without writing files. Defaults to false." }
                  },
                  "required": ["operation", "path"],
                  "additionalProperties": false
                }
                """),
            OutputSchema = JsonNode.Parse(
                """
                {
                  "type": "object",
                  "properties": {
                    "operation": { "type": "string" },
                    "path": { "type": "string" },
                    "changed": { "type": "boolean" },
                    "dryRun": { "type": "boolean" }
                  }
                }
                """)
        };

        /// <summary>Executes one targeted code edit operation.</summary>
        /// <param name="invocation">The capability invocation with arguments and project services.</param>
        /// <param name="cancellationToken">Cancels file reading, parsing and writing.</param>
        /// <returns>A compact edit result or a structured failure.</returns>
        public async Task<CapabilityResult> ExecuteAsync(
            CapabilityInvocation invocation,
            CancellationToken cancellationToken)
        {
            LanguagePluginLoader.EnsureLoaded();
            string operation;
            string path;
            try
            {
                operation = CapabilityJson.GetRequiredString(invocation.Arguments, "operation")
                    .Trim().ToLowerInvariant().Replace('-', '_');
                path = CapabilityJson.GetRequiredString(invocation.Arguments, "path");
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

            var rootPath = invocation.Services.Project.RootPath;
            var relativePath = Path.GetRelativePath(rootPath, absolutePath).Replace('\\', '/');
            if (FileExtensionRuntime.FindHandler(relativePath) is null)
            {
                return CapabilityResult.Fail(FileExtensionRuntime.BuildNoHandlerMessage(relativePath), "no_file_handler");
            }

            try
            {
                var kinds = CapabilityJson.GetOptionalStringList(invocation.Arguments, "kind", "kinds");
                if (!SymbolService.TryParseKindFilter(kinds, out var kindMask, out var kindError))
                {
                    return CapabilityResult.Fail(kindError ?? "Invalid symbol kind filter.", "invalid_arguments");
                }

                var dryRun = CapabilityJson.GetOptionalBool(invocation.Arguments, "dry_run", false);
                JsonObject editResult;
                switch (operation)
                {
                    case "rename_symbol":
                    case "rename":
                    case "rename_class":
                    case "rename_method":
                    case "rename_function":
                    case "rename_procedure":
                    {
                        var name = RequireName(invocation, "name", "old_name");
                        var newName = CapabilityJson.GetRequiredString(invocation.Arguments, "new_name");
                        editResult = await SymbolEditService.RenameAsync(
                            rootPath, absolutePath, relativePath, name, newName, kindMask, dryRun, cancellationToken);
                        break;
                    }

                    case "add_method":
                    case "add_member":
                    {
                        var className = RequireOptionalOrNamed(invocation, "class_name", "name");
                        var source = CapabilityJson.GetRequiredString(invocation.Arguments, "source");
                        editResult = await SymbolEditService.AddMethodAsync(
                            rootPath, absolutePath, relativePath, className, source, dryRun, cancellationToken);
                        break;
                    }

                    case "get_parameters":
                    case "parameters":
                    case "list_parameters":
                    {
                        var name = RequireName(invocation, "name", null);
                        editResult = await SymbolEditService.GetParametersAsync(
                            rootPath, absolutePath, relativePath, name, kindMask, cancellationToken);
                        break;
                    }

                    case "add_parameter":
                    case "append_parameter":
                    {
                        var name = RequireName(invocation, "name", null);
                        var parameter = CapabilityJson.GetRequiredString(invocation.Arguments, "parameter");
                        var index = CapabilityJson.GetOptionalInt(invocation.Arguments, "index");
                        editResult = await SymbolEditService.AddParameterAsync(
                            rootPath, absolutePath, relativePath, name, parameter, index, kindMask, dryRun, cancellationToken);
                        break;
                    }

                    case "rename_parameter":
                    {
                        var name = RequireName(invocation, "name", null);
                        var parameter = CapabilityJson.GetOptionalString(invocation.Arguments, "parameter");
                        var index = CapabilityJson.GetOptionalInt(invocation.Arguments, "index");
                        var newName = CapabilityJson.GetRequiredString(invocation.Arguments, "new_name");
                        editResult = await SymbolEditService.RenameParameterAsync(
                            rootPath, absolutePath, relativePath, name, parameter, index, newName, kindMask, dryRun, cancellationToken);
                        break;
                    }

                    case "edit_parameter":
                    case "modify_parameter":
                    {
                        var name = RequireName(invocation, "name", null);
                        var parameter = CapabilityJson.GetOptionalString(invocation.Arguments, "parameter");
                        var index = CapabilityJson.GetOptionalInt(invocation.Arguments, "index");
                        var replacement = CapabilityJson.GetOptionalString(invocation.Arguments, "replacement");
                        var newName = CapabilityJson.GetOptionalString(invocation.Arguments, "new_name");
                        editResult = await SymbolEditService.EditParameterAsync(
                            rootPath, absolutePath, relativePath, name, parameter, index, replacement, newName, kindMask, dryRun, cancellationToken);
                        break;
                    }

                    case "delete_parameter":
                    case "remove_parameter":
                    {
                        var name = RequireName(invocation, "name", null);
                        var parameter = CapabilityJson.GetOptionalString(invocation.Arguments, "parameter");
                        var index = CapabilityJson.GetOptionalInt(invocation.Arguments, "index");
                        editResult = await SymbolEditService.DeleteParameterAsync(
                            rootPath, absolutePath, relativePath, name, parameter, index, kindMask, dryRun, cancellationToken);
                        break;
                    }

                    case "replace_symbol":
                    case "edit_function":
                    case "replace_function":
                    case "edit_method":
                    case "replace_method":
                    case "edit_body":
                    case "replace_body":
                    {
                        var name = RequireName(invocation, "name", null);
                        var source = CapabilityJson.GetRequiredString(invocation.Arguments, "source");
                        var includeComment = CapabilityJson.GetOptionalBool(invocation.Arguments, "include_comment", false);
                        editResult = await SymbolEditService.ReplaceSymbolAsync(
                            rootPath, absolutePath, relativePath, name, source, kindMask, includeComment, dryRun, cancellationToken);
                        break;
                    }

                    default:
                        return CapabilityResult.Fail(
                            $"Unknown edit operation '{operation}'.",
                            "invalid_arguments");
                }

                if (!dryRun && editResult["changed"]?.GetValue<bool>() == true)
                {
                    var notices = await DispatchEditEventsAsync(invocation, rootPath, operation, editResult, cancellationToken);
                    if (notices.Count > 0)
                    {
                        var noticesJson = new JsonArray();
                        foreach (var notice in notices)
                        {
                            var item = new JsonObject
                            {
                                ["message"] = notice.Message,
                                ["severity"] = notice.Severity
                            };
                            if (!string.IsNullOrWhiteSpace(notice.Code))
                            {
                                item["code"] = notice.Code;
                            }

                            noticesJson.Add(item);
                        }

                        editResult["notices"] = noticesJson;
                    }
                }

                return CapabilityResult.Ok(editResult);
            }
            catch (SymbolEditException ex)
            {
                return CapabilityResult.Fail(ex.Message, ex.ErrorCode);
            }
            catch (ArgumentException ex)
            {
                return CapabilityResult.Fail(ex.Message, "invalid_arguments");
            }
        }

        private static async Task<List<CodeNotice>> DispatchEditEventsAsync(
            CapabilityInvocation invocation,
            string rootPath,
            string operation,
            JsonObject editResult,
            CancellationToken cancellationToken)
        {
            var files = new List<string>();
            if (editResult["filesChanged"] is JsonArray changedFiles)
            {
                foreach (var item in changedFiles)
                {
                    if (item is JsonValue value && value.TryGetValue<string>(out var changedPath) &&
                        !string.IsNullOrWhiteSpace(changedPath))
                    {
                        files.Add(changedPath);
                    }
                }
            }

            if (files.Count == 0 &&
                editResult["path"] is JsonValue pathValue &&
                pathValue.TryGetValue<string>(out var resultPath) &&
                !string.IsNullOrWhiteSpace(resultPath))
            {
                files.Add(resultPath);
            }

            var notices = new List<CodeNotice>();
            foreach (var relativePath in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var absolutePath = Path.Combine(rootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
                string? content = null;
                try
                {
                    if (File.Exists(absolutePath))
                    {
                        content = await File.ReadAllTextAsync(absolutePath, cancellationToken);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }

                var response = await CodeIntelligenceEventDispatcher.DispatchFileEditAsync(
                    invocation.Services,
                    relativePath,
                    absolutePath,
                    operation,
                    content,
                    null,
                    cancellationToken);
                notices.AddRange(response.Notices);
            }

            return notices;
        }

        private static string RequireName(CapabilityInvocation invocation, string primary, string? fallback)
        {
            var value = CapabilityJson.GetOptionalString(invocation.Arguments, primary);
            if (string.IsNullOrWhiteSpace(value) && fallback is not null)
            {
                value = CapabilityJson.GetOptionalString(invocation.Arguments, fallback);
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException($"Argument '{primary}' is required and must be a non-empty string.");
            }

            return value;
        }

        private static string RequireOptionalOrNamed(CapabilityInvocation invocation, string primary, string fallback)
        {
            var value = CapabilityJson.GetOptionalString(invocation.Arguments, primary);
            if (string.IsNullOrWhiteSpace(value))
            {
                value = CapabilityJson.GetOptionalString(invocation.Arguments, fallback);
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException($"Argument '{primary}' or '{fallback}' is required and must be a non-empty string.");
            }

            return value;
        }
    }
}
