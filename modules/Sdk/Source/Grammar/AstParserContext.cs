using System.Collections.Generic;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Grammar
{
    /// <summary>
    /// Stack-only context describing a completed grammar rule match for an <see cref="AstNodeBuilder"/>.
    /// </summary>
    /// <remarks>
    /// The context exposes the source span without allocating, the matched token range, the direct
    /// structural children and the optional token kind for terminal rules. It is a <see langword="ref struct"/>
    /// so it cannot escape the parse stack and adds no per-match allocation.
    /// </remarks>
    /// <example>
    /// <code>
    /// var node = new AstNode(
    ///     context.Kind ?? "Node",
    ///     context.Start,
    ///     context.End,
    ///     context.Children,
    ///     fields,
    ///     context.TokenKind);
    /// </code>
    /// </example>
    public readonly ref struct AstParserContext
    {
        private readonly ReadOnlySpan<char> _source;

        /// <summary>
        /// Initializes a parser context for a completed match.
        /// </summary>
        /// <param name="source">The full source span being parsed.</param>
        /// <param name="kind">The optional node kind set on the rule.</param>
        /// <param name="start">The inclusive source start offset of the match.</param>
        /// <param name="end">The exclusive source end offset of the match.</param>
        /// <param name="tokenStart">The zero-based token index where the match started.</param>
        /// <param name="tokenEnd">The zero-based token index immediately after the match.</param>
        /// <param name="children">The direct structural children of the rule match.</param>
        /// <param name="tokenKind">The matched token kind for terminal token rules, when applicable.</param>
        /// <param name="nodeType">The semantic node type attached to the rule.</param>
        internal AstParserContext(
            ReadOnlySpan<char> source,
            string? kind,
            int start,
            int end,
            int tokenStart,
            int tokenEnd,
            IReadOnlyList<AstNode> children,
            TokenKind? tokenKind,
            AstNodeType nodeType)
        {
            _source = source;
            Kind = kind;
            Start = start;
            End = end;
            TokenStart = tokenStart;
            TokenEnd = tokenEnd;
            Children = children;
            TokenKind = tokenKind;
            NodeType = nodeType;
        }

        /// <summary>Gets the source text being parsed.</summary>
        public ReadOnlySpan<char> Source => _source;

        /// <summary>Gets the optional node kind attached to the grammar rule.</summary>
        public string? Kind { get; }

        /// <summary>Gets the inclusive source character offset where the match starts.</summary>
        public int Start { get; }

        /// <summary>Gets the exclusive source character offset where the match ends.</summary>
        public int End { get; }

        /// <summary>Gets the source character length covered by the match.</summary>
        public int Length => End - Start;

        /// <summary>Gets the source text covered by the match without allocating.</summary>
        public ReadOnlySpan<char> Text => _source.Slice(Start, Length);

        /// <summary>Gets the token index where the match started.</summary>
        public int TokenStart { get; }

        /// <summary>Gets the token index immediately after the match.</summary>
        public int TokenEnd { get; }

        /// <summary>Gets the direct structural children of the match.</summary>
        public IReadOnlyList<AstNode> Children { get; }

        /// <summary>Gets the matched token kind for a terminal token rule, when applicable.</summary>
        public TokenKind? TokenKind { get; }

        /// <summary>Gets the semantic node type attached to the rule, or <see cref="AstNodeType.Unknown"/>.</summary>
        public AstNodeType NodeType { get; }
    }

    /// <summary>
    /// Builds an AST node from a completed grammar rule match.
    /// </summary>
    /// <param name="context">The stack-only parser context with source span, token range and children.</param>
    /// <param name="fields">The aliased field captures keyed by alias name.</param>
    /// <returns>The AST node representing the match.</returns>
    /// <remarks>
    /// The delegate is called after a rule succeeds. A fresh field dictionary is supplied for each
    /// builder invocation containing every <c>.As(...)</c> alias captured within that rule's scope.
    /// </remarks>
    /// <example>
    /// <code>
    /// var ifRule = Grammar.Sequence(
    ///         Token.Exact(TokenKind.KeywordIf),
    ///         SubExpression().As("condition"),
    ///         Scope().As("body"))
    ///     .Node("IfStatement", (context, fields) => new AstNode(
    ///         "IfStatement",
    ///         context.Start,
    ///         context.End,
    ///         children: [fields["condition"], fields["body"]]));
    /// </code>
    /// </example>
    public delegate AstNode AstNodeBuilder(
        AstParserContext context,
        IReadOnlyDictionary<string, AstNode> fields);
}
