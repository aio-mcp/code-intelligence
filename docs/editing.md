---
layout: doc
title: Editing
description: Targeted code editing capability, symbol rename with dependency lookup, method/parameter edits and file extension handlers.
permalink: /editing/
---

# Editing

The code intelligence plugin can make targeted source edits by resolving symbols through grammar ASTs and applying exact source-range changes. The LLM exposes intent through one tagged capability rather than editing raw files blindly.

## File extension handlers

Language plugins advertise which files they can handle by implementing `IFileExtensionHandler` from `AioMcp.Plugins.CodeIntelligence.Sdk.Files`:

```csharp
using AioMcp.Plugins.CodeIntelligence.Sdk.Files;

public sealed class AcmeFileHandler : IFileExtensionHandler
{
    public IReadOnlyList<string> GetSupportedExtensions() => [".acme", "*.acm", "*.code"];
}
```

Supported patterns are matched case-insensitively against file names and extensions:

- Exact extensions: `.cs`, `.ts`
- Filename wildcards: `*.csx`, `*.hpp`, `file?.txt`
- Path/glob patterns: `src/**/*.cs` (when matching full relative paths)
- Broad wildcard: `*`

If a grammar contributor also implements `IFileExtensionHandler`, it is registered alongside its grammar rules. Edit and single-file symbol read capabilities require a matching handler. When no handler matches, the capability returns error code `no_file_handler` with guidance pointing to [Adding Language Support]({{ '/language-support/' | relative_url }}) and asks whether the user wants to create a handler module for that file type.

## Edit capability

Capability id: `codeintelligence.code.edit`

Tags: `file.read`, `file.parse`, `file.write`, `file.edit`, `symbols`, `code.edit`

Permissions: `FileSystemRead`, `FileSystemWrite`

Common arguments:

| Argument | Type | Description |
|---|---|---|
| `operation` | string, required | Operation name listed below. |
| `path` | string, required | Project file to modify. |
| `name` | string | Target symbol/qualified name; for add-method operations, the containing class/container name. |
| `class_name` | string | Alias for class/container name on add-method operations. |
| `kind` / `kinds` | string or array | Optional symbol kind filter to disambiguate targets. |
| `dry_run` | boolean, optional | Compute and report the change without writing the file. |

### Rename symbols

Operations: `rename_symbol`, `rename`, `rename_class`, `rename_method`, `rename_function`, `rename_procedure`

Arguments: `name` (or `old_name`), `new_name`

Performs a dependency lookup by tokenising project files matched by registered file extension handlers and replacing matching identifier tokens. Comments and string literals are not touched. Returns:

- `oldName`, `newName`, `symbolKind`
- `occurrences` — total replaced identifier occurrences
- `filesChanged` — project-relative paths written (or planned in dry-run)
- `references` — each `{path, start, end, line, column}`

Example:

```json
{
  "operation": "rename_symbol",
  "path": "src/Calculator.cs",
  "name": "Calculator.multiply",
  "new_name": "times"
}
```

### Add methods / members

Operations: `add_method`, `add_member`

Arguments: `class_name` (or `name`), `source`

Inserts the supplied member source before the container's closing token, with indentation aligned to the class body. Returns insertion location and length.

```json
{
  "operation": "add_method",
  "path": "src/Calculator.cs",
  "class_name": "Calculator",
  "source": "function subtract(a, b) { return a - b; }"
}
```

### Parameters

The grammar AST is inspected for `AstNodeType.Parameter` nodes; if the grammar does not emit parameter nodes, the edit service falls back to lexically splitting the callable's parenthesized parameter list.

| Operation | Arguments | Behaviour |
|---|---|---|
| `get_parameters` | `name` | Returns `parameters` with `name`, `text`, `start`, `end` and the parameter-list span; no write. |
| `add_parameter` | `name`, `parameter`, optional `index` | Appends or inserts a parameter declaration. |
| `rename_parameter` | `name`, `parameter` (or `index`), `new_name` | Renames the parameter and matching identifier references inside the symbol. |
| `edit_parameter` | `name`, `parameter` (or `index`), `replacement` or `new_name` | Replaces the full parameter declaration range or delegates to rename. |
| `delete_parameter` | `name`, `parameter` (or `index`) | Removes the parameter and its adjacent separator. |

### Replace full symbol blocks

Operations: `replace_symbol`, `edit_function`, `replace_function`, `edit_method`, `replace_method`, `edit_body`, `replace_body`

Arguments: `name`, `source`, optional `include_comment` (default `false`)

Replaces the exact source span of the matched symbol with `source`. When `include_comment` is `true` and a contiguous comment block directly precedes the symbol, that comment block is included in the replaced range.

```json
{
  "operation": "edit_function",
  "path": "src/Calculator.cs",
  "name": "multiply",
  "source": "function multiply(a, b) { return a * b; }",
  "include_comment": true
}
```

## Failure responses

All failures are structured with stable error codes:

| Error code | Meaning |
|---|---|
| `no_file_handler` | No registered `IFileExtensionHandler` supports the file extension; response includes documentation guidance and an offer to create a handler. |
| `symbol_not_found` | Symbol could not be resolved in the target file. |
| `parameter_not_found` | Parameter name/index could not be resolved. |
| `parse_failed` | A registered grammar could not parse the file. |
| `unsupported_operation` | The target symbol shape cannot support the requested edit (for example no parameter list or container body). |
| `invalid_arguments` | Missing/invalid operation arguments or kind filters. |
| `file_not_found`, `path_outside_project`, `invalid_path` | Standard path errors. |

All edit capabilities support `dry_run` so the model can inspect the planned change without writing files. Successful edits return compact metadata rather than echoing full files.
