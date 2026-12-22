---
layout: doc
title: Symbols
description: Semantic AST node types, wildcard symbol search and full-symbol retrieval with preceding comment context.
permalink: /symbols/
---

# Symbols

Semantic AST node types let grammar contributors classify declarations such as functions, methods, procedures, classes and interfaces. Code Intelligence traverses those nodes to provide symbol search and full-symbol retrieval.

## Semantic node types

Grammar builders assign a semantic type when a rule builds a node:

```csharp
var function = Sequence(
        Token.Text("function"),
        Token.Exact(TokenKind.Identifier).As("name"),
        Scope().As("body"))
    .Node(AstNodeType.Function, "FunctionDeclaration", (context, fields) => new AstNode(
        "FunctionDeclaration",
        context.Start,
        context.End,
        children: context.Children,
        fields: fields,
        nodeType: AstNodeType.Function));
```

Available `AstNodeType` values include:

| Group | Types |
|---|---|
| Containers | `Namespace`, `Module`, `Package`, `Class`, `Interface`, `Struct`, `Enum`, `Record`, `Trait` |
| Callable declarations | `Function`, `Method`, `Procedure`, `Constructor`, `Destructor`, `Lambda`, `Delegate`, `Macro` |
| Members and values | `Property`, `Field`, `Variable`, `Constant`, `Parameter`, `Event`, `TypeAlias` |
| Structure | `Document`, `Block`, `Statement`, `Expression`, `Identifier`, `Literal` |
| Fallback | `Unknown` |

Symbol extraction covers all declaration types above. The symbol name is read from a grammar alias named `name` on the node (nested `name` fields and the first leaf token are used as fallbacks). Container types qualify nested symbols, for example `Calculator.multiply`. The `Document` node is included for structural completeness but is not treated as a symbol.

## Symbol search capability

Capability id: `codeintelligence.symbol.search`

Tags: `file.read`, `file.parse`, `symbols`, `code.search`

Requires at least one narrowing filter: `query`, `kind` or `path`.

| Argument | Type | Description |
|---|---|---|
| `query` | string, optional | Case-insensitive wildcard (`*`, `?`) or substring matched against simple and qualified names. |
| `kind` / `kinds` | string or string array, optional | Symbol kinds such as `function`, `method`, `procedure`, `class`, `interface`, `struct`, `enum`, `record`, `trait`, `constructor`, `property`, `field`, `variable`, `constant`, `namespace`, `module`, `package`, `delegate`, `event`, `macro`, `lambda`, `type-alias`. |
| `path` | string, optional | File, directory or wildcard path relative to the project root, for example `src/**/*.cs`. |
| `offset` | integer, optional | Result offset. Defaults to `0`. |
| `limit` | integer, optional | Maximum results. Defaults to `50`, max `200`. |

Example invocations:

```json
{ "query": "parse*", "kind": "function" }
```

```json
{ "kind": ["class", "interface"], "path": "src/models" }
```

```json
{ "query": "*Controller", "path": "src/**/*.cs" }
```

Each result includes `name`, `qualifiedName`, `kind`, `path`, `start`, `end`, `line` and `column`. The response also reports `total`, `count`, `offset`, `limit`, `truncated` and `filesScanned`.

Search is scoped to files under the project root and ignores common build/VCS directories such as `.git`, `bin`, `obj` and `node_modules`.

## Full symbol read capability

Capability id: `codeintelligence.symbol.read`

Tags: `file.read`, `file.parse`, `symbols`, `code.read`

| Argument | Type | Description |
|---|---|---|
| `path` | string, required | Project file containing the symbol. |
| `name` | string, required | Simple or qualified symbol name, such as `add` or `Calculator.multiply`. |
| `kind` / `kinds` | string or string array, optional | Optional kind filter to disambiguate. |
| `include_comment` | boolean, optional | Include a directly preceding comment block in `text`. Defaults to `true`. |

The capability returns the full symbol source (`symbolText`) and a context `text`. When a contiguous comment block sits directly before the symbol with only whitespace between them, the comment is prepended to `text` and returned separately:

```json
{
  "path": "src/Calculator.cs",
  "name": "multiply",
  "qualifiedName": "Calculator.multiply",
  "kind": "method",
  "line": 12,
  "column": 5,
  "symbolStart": 145,
  "symbolEnd": 230,
  "start": 112,
  "end": 230,
  "hasComment": true,
  "comment": {
    "start": 112,
    "end": 144,
    "text": "/** Multiplies two values. */"
  },
  "symbolText": "function multiply(a, b) { return a * b; }",
  "text": "/** Multiplies two values. */\n    function multiply(a, b) { return a * b; }"
}
```

Comment detection uses the tokeniser's registered comment rules, so it works with line comments, documentation comments and registered block-comment forms. Contiguous comment lines before a symbol are grouped as one block; any code token between comments and the symbol breaks the association. Set `include_comment` to `false` to return only the symbol declaration.

Failures are structured: `file_not_found`, `parse_failed`, `symbol_not_found`, `invalid_arguments`, `path_outside_project` and `invalid_path`.

## Authoring grammar contributors

Pair symbol node types with a grammar contributor:

```csharp
public sealed class AcmeGrammarContributor : IGrammarContributor
{
    public void RegisterGrammar(IGrammarEngine engine)
    {
        var name = Token.Exact(TokenKind.Identifier).As("name");
        var function = Sequence(
                Token.Text("function"),
                name,
                Scope().As("body"))
            .Node(AstNodeType.Function, "Function", (context, fields) => new AstNode(
                "Function",
                context.Start,
                context.End,
                children: context.Children,
                fields: fields,
                nodeType: AstNodeType.Function));

        engine.Register(Many(function));
    }
}
```

The symbol name must be captured with `.As("name")` (or exposed as a nested `name` field/leaf) for both search and read to identify the declaration. See [Grammar]({{ '/grammar/' | relative_url }}) for the full rule combinator and AST API.


## Focused symbol context

`codeintelligence.symbol.context` provides a targeted view of one symbol without reading unrelated files:

- Declaration text and preceding documentation comment.
- Enclosing containers (namespace/type) and sibling members.
- Identifier references across project files matched by registered file handlers.

```json
{
  "capability_id": "codeintelligence.symbol.context",
  "arguments": {
    "path": "Models/Calculator.cs",
    "name": "Sample.Models.Calculator.Add",
    "max_references": 50
  }
}
```

Use it alongside engineering skills when investigating coupling, usages, refactoring impact or a specific implementation problem.
