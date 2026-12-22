---
layout: doc
title: Grammar
description: Declarative grammar rules, AST nodes and the grammar contribution API for AIO Code Intelligence.
permalink: /grammar/
---

# Grammar

The grammar API lets language plugins compose declarative rules from reusable combinators, register them through `IGrammarContributor`, and parse a token stream into AST nodes.

Grammar rules and AST builders are exposed by `AioMcp.Plugins.CodeIntelligence.Sdk.Grammar`. The parser engine, token buffer, dispatch tables and parse arenas stay hidden inside the plugin.

## Quick example

```csharp
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using static AioMcp.Plugins.CodeIntelligence.Sdk.Grammar.Grammar;

var ifParser = Sequence(
        Token.Exact(TokenKind.KeywordIf),
        SubExpression().As("condition"),
        Scope().As("body"))
    .Node("IfStatement", (context, fields) => new AstNode(
        "IfStatement",
        context.Start,
        context.End,
        children: [fields["condition"], fields["body"]],
        fields: fields));
```

Register it through `IGrammarContributor`:

```csharp
public sealed class CSharpGrammarContributor : IGrammarContributor
{
    public void RegisterGrammar(IGrammarEngine engine)
    {
        var identifier = Token.Exact(TokenKind.Identifier);
        var scope = Between(Token.Character('{'), Many(identifier), Token.Character('}'));

        GrammarRule expression = null!;
        expression = Recursive(() => Choice(identifier, scope));

        var ifParser = Sequence(
                Token.Exact(TokenKind.KeywordIf),
                expression.As("condition"),
                scope.As("body"))
            .Node("IfStatement", (context, fields) => new AstNode(
                "IfStatement",
                context.Start,
                context.End,
                children: [fields["condition"], fields["body"]],
                fields: fields));

        engine.Register(ifParser);
    }
}
```

A language plugin usually implements both interfaces: `ISyntaxContributor` registers keywords, strings and comments so the tokeniser emits useful token kinds, and `IGrammarContributor` composes those tokens into grammar rules.

## Registering rules

`IGrammarContributor` receives an `IGrammarEngine`:

```csharp
public interface IGrammarContributor
{
    void RegisterGrammar(IGrammarEngine engine);
}
```

Register rules with `engine.Register(rule)`. Rules have **no names**: the engine derives first-token triggers from each rule for its dispatch switch table. The first item of a sequence naturally determines the trigger for that sequence, and choices contribute the union of their alternatives.

Registering multiple rules allows the engine to select between them based on the first token of the input stream. For a complete document grammar, compose top-level alternatives into a single root rule, for example with `Many(Choice(...))`.

`engine.Parse(source)` tokenises the source (skipping comments as trivia) and returns a `GrammarParseResult` containing the root AST node, source offsets, consumed token counts and any failure message.

## Grammar rules

All rule factories are static members of `Grammar` and `Token` in `AioMcp.Plugins.CodeIntelligence.Sdk.Grammar`. They compose freely.

### Token and character rules

| Rule | Matches |
|---|---|
| `Token.Exact(TokenKind kind)` | A token with exactly the supplied token kind. |
| `Token.Exact(TokenKind kind, string text)` | A token with both the supplied kind and exact source text. |
| `Token.Text(string text)` | A token whose exact source text equals `text`. |
| `Token.Text(string text, TokenKind kind)` | A token with the supplied text and kind. |
| `Token.Character(char value)` | A single-character token equal to `value`, useful for punctuation and operators. |
| `Token.Any(params TokenKind[] kinds)` | Any token whose kind is in the supplied set. |
| `Token.AnyToken()` | Any single token. |
| `Token.Identifier`, `Token.Number`, `Token.String` | Convenience rules for those token kinds. |

### Combinators

| Rule | Description |
|---|---|
| `Sequence(params GrammarRule[] rules)` | Matches every rule in order. Empty sequences match without consuming tokens. |
| `Choice(params GrammarRule[] rules)` / `OneOf(...)` | Tries each alternative in order with full backtracking. |
| `Optional(rule)` | Matches zero or one occurrence. |
| `ZeroOrMore(rule)` / `Many(rule)` | Matches zero or more occurrences. |
| `OneOrMore(rule)` / `Many1(rule)` | Matches one or more occurrences. |
| `Repeat(rule, min, max = -1)` | Matches between `min` and `max` occurrences; a negative max is unbounded. |
| `SeparatedList(item, separator, requireOne = false, allowTrailing = false)` | Matches a list of items separated by a separator. |
| `Between(open, content, close)` / `Delimited(...)` | Matches an opening rule, content and closing rule in order. |
| `Not(rule)` | Succeeds only when `rule` does not match; consumes no input. |
| `Lookahead(rule)` | Succeeds when `rule` matches without consuming input. |
| `Recursive(() => rule)` | Defers a definition so recursive grammars can refer to themselves. |
| `Grammar.Empty` / `Grammar.EndOfInput` | Matches nothing / matches only at end of token stream. |

Rule instances also expose chainable shortcuts: `.Optional()`, `.ZeroOrMore()`, `.OneOrMore()`, `.Repeat(min, max)`, `.Then(next)`, `.Or(other)`, `.As(alias)` and `.Node(...)`.

## AST nodes

`AstNode` is the immutable SDK node model:

```csharp
public sealed class AstNode
{
    public string Kind { get; }
    public int Start { get; }
    public int End { get; }
    public int Length { get; }
    public IReadOnlyList<AstNode> Children { get; }
    public IReadOnlyDictionary<string, AstNode> Fields { get; }
    public TokenKind? TokenKind { get; }

    public ReadOnlySpan<char> GetText(ReadOnlySpan<char> source);
    public AstNode? GetField(string name);
    public bool TryGetField(string name, out AstNode node);
}
```

Leaf token rules create an `AstNode` whose kind is the token kind name and whose span and `TokenKind` identify the token. Composite rules without a builder create a default `Sequence` or `Many` node with their child nodes.

Nodes are created in a custom builder delegate attached with `.Node(...)` or `.Build(...)`. The builder receives a stack-only `AstParserContext` ref struct and the aliased fields dictionary:

```csharp
var rule = Sequence(...).Node("IfStatement", (context, fields) =>
{
    // context.Source is the full source span
    // context.Text is the matched source slice
    // context.Start / context.End are character offsets
    // context.TokenStart / context.TokenEnd are token indexes
    // context.Children contains structural child nodes
    return new AstNode(
        context.Kind!,
        context.Start,
        context.End,
        context.Children,
        fields,
        context.TokenKind);
});
```

`AstParserContext` is a `ref struct`, so it never escapes to the heap and adds no per-match allocation. It exposes:

| Member | Meaning |
|---|---|
| `Source` | Full source span being parsed. |
| `Text` | Source slice consumed by the match. |
| `Start` / `End` / `Length` | Source character offsets/length of the match. |
| `TokenStart` / `TokenEnd` | Token index range covered by the match. |
| `Kind` | Optional node kind supplied to `.Node(...)`. |
| `Children` | Direct structural child nodes. |
| `TokenKind` | Matched token kind for terminal token rules. |

## Aliased fields

Call `.As("name")` on any rule to capture its AST result in the enclosing node builder's fields dictionary:

```csharp
var rule = Sequence(
        Token.Exact(TokenKind.KeywordIf),
        SubExpression().As("condition"),
        Scope().As("body"))
    .Node("IfStatement", (context, fields) => new AstNode(
        "IfStatement",
        context.Start,
        context.End,
        children: [fields["condition"], fields["body"]],
        fields: fields));
```

The `fields` dictionary is populated from aliases captured within that rule's scope and passed to the builder delegate. Aliases in nested structural rules propagate to the enclosing node builder; a nested rule with its own `.Node(...)`/`.Build(...)` boundary owns its internal captures and exposes its resulting node to its parent. Repeated aliases leave the most recent captured node under that key.

## Execution and performance

Grammar parsing is designed around the same low-allocation principles as the tokeniser:

- Registered rules compile into a flat `CompiledRule[]` instruction table.
- Each rule executes through a compact opcode `switch` table, allowing the JIT to optimise hot dispatch.
- First-token trigger sets are computed from rule structure and indexed by `TokenKind` into dispatch buckets.
- Parsing rents token, capture and child-node buffers from `ArrayPool<T>` and returns them after each parse.
- Capture and child stacks are arena-backed stacks scoped by mark/restore during backtracking.
- Node builder contexts use a stack-only `AstParserContext` ref struct and source slicing rather than strings.
- Comments are skipped as trivia; tokenisation uses the registered syntax snapshot.
- No rule names, parser class hierarchies or plugin-facing parser state machines are required.

## Result handling

```csharp
GrammarParseResult result = engine.Parse(source);
if (!result.Success)
{
    return CapabilityResult.Fail(result.Error ?? "No grammar rule matched.", "parse_failed");
}

var root = result.Root;
```

`GrammarParseResult` exposes `Success`, `Root`, `Start`, `End`, `Length`, `TokenCount`, `ConsumedTokens`, `RemainingTokens`, `Error` and allocation-free `GetText(source)`.

## Testing grammar rules

Grammar tests live in `tests/AioMcp.Plugins.CodeIntelligence.Tests/GrammarTests.cs` and cover sequence aliases, node builders, backtracking choices, repetition, optional and separated lists, recursive rules, lookahead/negative lookahead, first-token dispatch, comment skipping, contributor registration and failure results.

Run the suite with:

```bash
dotnet test CodeIntelligence.slnx
```

For interactive plugin visibility, use the runner described in [Development & Testing]({{ '/development/' | relative_url }}).
