using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Grammar
{
    /// <summary>
    /// Immutable node produced by a grammar rule.
    /// </summary>
    /// <remarks>
    /// Nodes carry their source character offsets, structural children and named fields captured by
    /// <c>.As(...)</c> aliases. Node builders create or customize these nodes through an
    /// <see cref="AstNodeBuilder"/> delegate.
    /// </remarks>
    /// <example>
    /// <code>
    /// var node = new AstNode(
    ///     "IfStatement",
    ///     context.Start,
    ///     context.End,
    ///     children: [fields["condition"], fields["body"]]);
    /// </code>
    /// </example>
    public sealed class AstNode
    {
        /// <summary>A shared empty field dictionary used when a node has no aliased fields.</summary>
        private static readonly IReadOnlyDictionary<string, AstNode> EmptyFields =
            new ReadOnlyDictionary<string, AstNode>(new Dictionary<string, AstNode>(StringComparer.Ordinal));

        /// <summary>
        /// Initializes an AST node.
        /// </summary>
        /// <param name="kind">The semantic node kind, such as <c>IfStatement</c> or <c>Identifier</c>.</param>
        /// <param name="start">The inclusive source character offset where the node starts.</param>
        /// <param name="end">The exclusive source character offset where the node ends.</param>
        /// <param name="children">Optional structural child nodes.</param>
        /// <param name="fields">Optional aliased field captures keyed by alias name.</param>
        /// <param name="tokenKind">The lexical token kind for leaf nodes produced directly from tokens.</param>
        /// <param name="nodeType">The semantic node type used for symbols and structural queries.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="kind"/> is blank.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the offsets are negative or out of order.</exception>
        public AstNode(
            string kind,
            int start,
            int end,
            IReadOnlyList<AstNode>? children = null,
            IReadOnlyDictionary<string, AstNode>? fields = null,
            TokenKind? tokenKind = null,
            AstNodeType nodeType = AstNodeType.Unknown)
        {
            if (string.IsNullOrWhiteSpace(kind))
            {
                throw new ArgumentException("An AST node kind is required.", nameof(kind));
            }

            if (start < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(start), "An AST node start must be zero or greater.");
            }

            if (end < start)
            {
                throw new ArgumentOutOfRangeException(nameof(end), "An AST node end must be greater than or equal to its start.");
            }

            Kind = kind;
            Start = start;
            End = end;
            Children = children ?? Array.Empty<AstNode>();
            Fields = fields ?? EmptyFields;
            TokenKind = tokenKind;
            NodeType = nodeType;
        }

        /// <summary>Gets the semantic kind of this node.</summary>
        public string Kind { get; }

        /// <summary>Gets the inclusive source character offset where this node starts.</summary>
        public int Start { get; }

        /// <summary>Gets the exclusive source character offset where this node ends.</summary>
        public int End { get; }

        /// <summary>Gets the source character length of this node.</summary>
        public int Length => End - Start;

        /// <summary>Gets the structural child nodes of this node.</summary>
        public IReadOnlyList<AstNode> Children { get; }

        /// <summary>Gets the aliased field captures of this node keyed by alias name.</summary>
        public IReadOnlyDictionary<string, AstNode> Fields { get; }

        /// <summary>Gets the token kind for a leaf produced directly from a token; otherwise <see langword="null"/>.</summary>
        public TokenKind? TokenKind { get; }

        /// <summary>Gets the semantic AST node type, or <see cref="AstNodeType.Unknown"/> when untyped.</summary>
        public AstNodeType NodeType { get; }

        /// <summary>Gets whether the node has no children.</summary>
        public bool IsLeaf => Children.Count == 0;

        /// <summary>
        /// Attempts to read an aliased field from this node.
        /// </summary>
        /// <param name="name">The alias name to look up.</param>
        /// <param name="node">Receives the field node when present.</param>
        /// <returns><see langword="true"/> when the field exists; otherwise <see langword="false"/>.</returns>
        /// <example>
        /// <code>
        /// if (ifNode.TryGetField("condition", out var condition))
        /// {
        ///     // inspect the condition subtree
        /// }
        /// </code>
        /// </example>
        public bool TryGetField(string name, out AstNode node)
        {
            if (Fields.TryGetValue(name, out var found))
            {
                node = found;
                return true;
            }

            node = null!;
            return false;
        }

        /// <summary>
        /// Returns the aliased field node with the supplied name, or <see langword="null"/> when absent.
        /// </summary>
        /// <param name="name">The alias name to look up.</param>
        /// <returns>The matching node, or <see langword="null"/>.</returns>
        public AstNode? GetField(string name) => Fields.TryGetValue(name, out var node) ? node : null;

        /// <summary>
        /// Returns the source text covered by this node without allocating.
        /// </summary>
        /// <param name="source">The source text the node was parsed from.</param>
        /// <returns>A read-only span over the node's source characters.</returns>
        public ReadOnlySpan<char> GetText(ReadOnlySpan<char> source) => source.Slice(Start, Length);
    }
}
