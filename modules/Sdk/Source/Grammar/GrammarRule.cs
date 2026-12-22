using System;
using System.Collections.Generic;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Grammar
{
    /// <summary>Internal structural node kinds for declarative grammar rules.</summary>
    internal enum RuleNodeKind : byte
    {
        Empty,
        EndOfInput,
        AnyToken,
        TokenKind,
        TokenKinds,
        TokenKindText,
        TokenText,
        Character,
        Sequence,
        Choice,
        Optional,
        ZeroOrMore,
        OneOrMore,
        Repeat,
        Not,
        Lookahead,
        Recursive,
        Alias
    }

    /// <summary>Internal mutable descriptor used while building a grammar rule.</summary>
    internal sealed class RuleNode
    {
        internal RuleNodeKind Kind;
        internal TokenKind TokenKind;
        internal TokenKind[]? TokenKinds;
        internal string? Text;
        internal char Character;
        internal int Min;
        internal int Max = -1;
        internal GrammarRule? Child;
        internal GrammarRule[]? Items;
        internal Func<GrammarRule>? Factory;
        internal string? Alias;
    }

    /// <summary>Internal node-kind and builder metadata attached to a rule.</summary>
    /// <param name="NodeType">The semantic AST node type.</param>
    /// <param name="Kind">The optional AST node kind.</param>
    /// <param name="Builder">The optional node builder delegate.</param>
    internal sealed record BuildSpec(AstNodeType NodeType, string? Kind, AstNodeBuilder? Builder);

    /// <summary>
    /// Declarative grammar rule that can be composed, aliased, repeated and built into AST nodes.
    /// </summary>
    /// <remarks>
    /// Rules are immutable descriptions. Registration compiles them into an engine-owned dispatch and
    /// evaluation table; the tokeniser is tokenised into a pooled buffer and parsing uses a pooled arena
    /// for captures and child nodes. Rules can be reused and nested freely.
    /// </remarks>
    /// <example>
    /// <code>
    /// var name = Token.Exact(TokenKind.Identifier).As("name");
    /// var functionRule = Grammar.Sequence(
    ///         Token.Text("function"),
    ///         name,
    ///         Grammar.Between(Token.Text("("), Grammar.Optional(name), Token.Text(")")))
    ///     .Node("Function");
    /// </code>
    /// </example>
    public sealed class GrammarRule
    {
        /// <summary>Initializes a rule wrapper around an internal rule node.</summary>
        /// <param name="node">The structural rule node.</param>
        /// <param name="build">Optional node builder metadata.</param>
        internal GrammarRule(RuleNode node, BuildSpec? build = null)
        {
            Expression = node;
            BuildInfo = build;
        }

        /// <summary>Gets the internal structural rule node.</summary>
        internal RuleNode Expression { get; }

        /// <summary>Gets the optional node builder metadata.</summary>
        internal BuildSpec? BuildInfo { get; }

        /// <summary>
        /// Captures this rule's AST result under an alias name for an enclosing node builder.
        /// </summary>
        /// <param name="alias">The field name made available in the builder's fields dictionary.</param>
        /// <returns>A new rule that captures this rule's result under <paramref name="alias"/>.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="alias"/> is blank.</exception>
        /// <example>
        /// <code>
        /// var condition = SubExpression().As("condition");
        /// </code>
        /// </example>
        public GrammarRule As(string alias)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(alias);
            return new GrammarRule(new RuleNode
            {
                Kind = RuleNodeKind.Alias,
                Child = this,
                Alias = alias
            });
        }

        /// <summary>
        /// Attaches a node builder delegate without setting a node kind.
        /// </summary>
        /// <param name="builder">The delegate that builds the AST node for this rule.</param>
        /// <returns>A rule with the builder attached.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is null.</exception>
        public GrammarRule Build(AstNodeBuilder builder) => Build(AstNodeType.Unknown, null, builder);

        /// <summary>
        /// Attaches an optional node kind and node builder delegate.
        /// </summary>
        /// <param name="kind">The optional node kind passed to the builder context and default node.</param>
        /// <param name="builder">The optional builder delegate; when omitted, a default <see cref="AstNode"/> is created.</param>
        /// <returns>A rule with the build metadata attached.</returns>
        /// <example>
        /// <code>
        /// var rule = Grammar.Sequence(...).Node("IfStatement", (context, fields) => ...);
        /// </code>
        /// </example>
        public GrammarRule Build(string? kind, AstNodeBuilder? builder = null) =>
            Build(AstNodeType.Unknown, kind, builder);

        /// <summary>
        /// Attaches a semantic node type, optional node kind and optional builder delegate.
        /// </summary>
        /// <param name="nodeType">The semantic node type, such as <see cref="AstNodeType.Function"/>.</param>
        /// <param name="kind">The optional AST node kind passed to the builder context and default node.</param>
        /// <param name="builder">The optional builder delegate; when omitted, a default <see cref="AstNode"/> is created.</param>
        /// <returns>A rule with the build metadata attached.</returns>
        /// <example>
        /// <code>
        /// var rule = Grammar.Sequence(...).Node(AstNodeType.Function, "FunctionDeclaration", (context, fields) => ...);
        /// </code>
        /// </example>
        public GrammarRule Build(AstNodeType nodeType, string? kind, AstNodeBuilder? builder = null)
        {
            if (kind is not null && string.IsNullOrWhiteSpace(kind))
            {
                throw new ArgumentException("A node kind must not be blank.", nameof(kind));
            }

            return new GrammarRule(Expression, new BuildSpec(nodeType, kind, builder));
        }

        /// <summary>
        /// Creates a default AST node of the supplied kind for this rule.
        /// </summary>
        /// <param name="kind">The AST node kind.</param>
        /// <returns>A rule that builds a default <see cref="AstNode"/> with this kind.</returns>
        public GrammarRule Node(string kind) => Build(AstNodeType.Unknown, kind, null);

        /// <summary>
        /// Creates an AST node of the supplied kind using a custom builder delegate.
        /// </summary>
        /// <param name="kind">The AST node kind passed to the builder context.</param>
        /// <param name="builder">The delegate that builds the AST node.</param>
        /// <returns>A rule with the node kind and builder attached.</returns>
        public GrammarRule Node(string kind, AstNodeBuilder builder) => Build(AstNodeType.Unknown, kind, builder);

        /// <summary>
        /// Creates a default AST node of the supplied semantic type and kind.
        /// </summary>
        /// <param name="nodeType">The semantic AST node type.</param>
        /// <param name="kind">The AST node kind.</param>
        /// <returns>A rule that builds a typed default <see cref="AstNode"/>.</returns>
        public GrammarRule Node(AstNodeType nodeType, string kind) => Build(nodeType, kind, null);

        /// <summary>
        /// Creates a typed AST node of the supplied semantic type and kind using a custom builder.
        /// </summary>
        /// <param name="nodeType">The semantic AST node type.</param>
        /// <param name="kind">The AST node kind passed to the builder context.</param>
        /// <param name="builder">The delegate that builds the AST node.</param>
        /// <returns>A rule with the semantic type, node kind and builder attached.</returns>
        public GrammarRule Node(AstNodeType nodeType, string kind, AstNodeBuilder builder) =>
            Build(nodeType, kind, builder);

        /// <summary>Makes this rule optional.</summary>
        /// <returns>An optional rule that matches zero or one occurrence.</returns>
        public GrammarRule Optional() => Grammar.Optional(this);

        /// <summary>Matches this rule zero or more times.</summary>
        /// <returns>A repetition rule.</returns>
        public GrammarRule ZeroOrMore() => Grammar.ZeroOrMore(this);

        /// <summary>Matches this rule one or more times.</summary>
        /// <returns>A repetition rule requiring at least one match.</returns>
        public GrammarRule OneOrMore() => Grammar.OneOrMore(this);

        /// <summary>Matches this rule a bounded or unbounded number of times.</summary>
        /// <param name="min">The minimum number of matches.</param>
        /// <param name="max">The maximum number of matches, or a negative value for unbounded.</param>
        /// <returns>A repetition rule.</returns>
        public GrammarRule Repeat(int min, int max = -1) => Grammar.Repeat(this, min, max);

        /// <summary>Concatenates this rule with another rule.</summary>
        /// <param name="next">The rule to match after this rule.</param>
        /// <returns>A sequence rule.</returns>
        public GrammarRule Then(GrammarRule next) => Grammar.Sequence(this, next);

        /// <summary>Creates an ordered choice between this rule and another rule.</summary>
        /// <param name="other">The alternative rule to try after this rule.</param>
        /// <returns>A choice rule.</returns>
        public GrammarRule Or(GrammarRule other) => Grammar.Choice(this, other);
    }

    /// <summary>
    /// Declarative grammar combinator factories.
    /// </summary>
    /// <remarks>
    /// All combinators are immutable and composable. Registration compiles them into a flat rule table
    /// dispatched by first-token triggers and evaluated through an opcode switch table.
    /// </remarks>
    /// <example>
    /// <code>
    /// using static AioMcp.Plugins.CodeIntelligence.Sdk.Grammar.Grammar;
    ///
    /// var rule = Sequence(
    ///     Token.Exact(TokenKind.KeywordIf),
    ///     SubExpression().As("condition"),
    ///     Scope().As("body"));
    /// </code>
    /// </example>
    public static class Grammar
    {
        private static readonly GrammarRule EmptyRule = new(new RuleNode { Kind = RuleNodeKind.Empty });
        private static readonly GrammarRule EndRule = new(new RuleNode { Kind = RuleNodeKind.EndOfInput });

        /// <summary>Gets a rule that always matches without consuming tokens.</summary>
        public static GrammarRule Empty => EmptyRule;

        /// <summary>Gets a rule that matches only at the end of the token stream.</summary>
        public static GrammarRule EndOfInput => EndRule;

        /// <summary>Matches the supplied rules in order.</summary>
        /// <param name="rules">The rules to match consecutively.</param>
        /// <returns>A sequence rule; empty input matches without consuming tokens.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rules"/> is null.</exception>
        public static GrammarRule Sequence(params GrammarRule[] rules)
        {
            ArgumentNullException.ThrowIfNull(rules);
            if (rules.Length == 0)
            {
                return EmptyRule;
            }

            return new GrammarRule(new RuleNode
            {
                Kind = RuleNodeKind.Sequence,
                Items = (GrammarRule[])rules.Clone()
            });
        }

        /// <summary>Matches the first successful alternative in order with backtracking.</summary>
        /// <param name="rules">The alternatives to try in order.</param>
        /// <returns>A choice rule.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rules"/> is null or empty.</exception>
        public static GrammarRule Choice(params GrammarRule[] rules)
        {
            ArgumentNullException.ThrowIfNull(rules);
            if (rules.Length == 0)
            {
                throw new ArgumentException("At least one choice rule is required.", nameof(rules));
            }

            return new GrammarRule(new RuleNode
            {
                Kind = RuleNodeKind.Choice,
                Items = (GrammarRule[])rules.Clone()
            });
        }

        /// <summary>Matches one of the supplied alternatives in order.</summary>
        /// <param name="rules">The alternatives to try in order.</param>
        /// <returns>A choice rule.</returns>
        public static GrammarRule OneOf(params GrammarRule[] rules) => Choice(rules);

        /// <summary>Matches a rule zero or one times.</summary>
        /// <param name="rule">The optional rule.</param>
        /// <returns>An optional rule.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rule"/> is null.</exception>
        public static GrammarRule Optional(GrammarRule rule)
        {
            ArgumentNullException.ThrowIfNull(rule);
            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.Optional, Child = rule });
        }

        /// <summary>Matches a rule zero or more times.</summary>
        /// <param name="rule">The repeated rule.</param>
        /// <returns>A repetition rule.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rule"/> is null.</exception>
        public static GrammarRule ZeroOrMore(GrammarRule rule)
        {
            ArgumentNullException.ThrowIfNull(rule);
            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.ZeroOrMore, Child = rule });
        }

        /// <summary>Matches a rule zero or more times.</summary>
        /// <param name="rule">The repeated rule.</param>
        /// <returns>A repetition rule.</returns>
        public static GrammarRule Many(GrammarRule rule) => ZeroOrMore(rule);

        /// <summary>Matches a rule one or more times.</summary>
        /// <param name="rule">The repeated rule.</param>
        /// <returns>A repetition rule.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rule"/> is null.</exception>
        public static GrammarRule OneOrMore(GrammarRule rule)
        {
            ArgumentNullException.ThrowIfNull(rule);
            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.OneOrMore, Child = rule });
        }

        /// <summary>Matches a rule one or more times.</summary>
        /// <param name="rule">The repeated rule.</param>
        /// <returns>A repetition rule.</returns>
        public static GrammarRule Many1(GrammarRule rule) => OneOrMore(rule);

        /// <summary>Matches a rule a bounded or unbounded number of times.</summary>
        /// <param name="rule">The repeated rule.</param>
        /// <param name="min">The minimum number of matches.</param>
        /// <param name="max">The maximum number of matches, or a negative value for unbounded.</param>
        /// <returns>A repetition rule.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rule"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the bounds are invalid.</exception>
        public static GrammarRule Repeat(GrammarRule rule, int min, int max = -1)
        {
            ArgumentNullException.ThrowIfNull(rule);
            if (min < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(min), "The minimum repetition count must be zero or greater.");
            }

            if (max >= 0 && max < min)
            {
                throw new ArgumentOutOfRangeException(nameof(max), "The maximum repetition count must be greater than or equal to the minimum.");
            }

            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.Repeat, Child = rule, Min = min, Max = max });
        }

        /// <summary>Matches a rule zero or more times separated by another rule.</summary>
        /// <param name="item">The repeated item rule.</param>
        /// <param name="separator">The separator rule between items.</param>
        /// <param name="requireOne">Whether at least one item is required.</param>
        /// <param name="allowTrailing">Whether a trailing separator is allowed.</param>
        /// <returns>A composed separated-list rule.</returns>
        public static GrammarRule SeparatedList(
            GrammarRule item,
            GrammarRule separator,
            bool requireOne = false,
            bool allowTrailing = false)
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentNullException.ThrowIfNull(separator);

            var pair = Sequence(separator, item);
            var rest = ZeroOrMore(pair);
            var suffix = allowTrailing ? Optional(separator) : EmptyRule;
            var body = Sequence(item, rest, suffix);
            return requireOne ? body : Optional(body);
        }

        /// <summary>Matches an opening rule, content and closing rule in order.</summary>
        /// <param name="open">The opening delimiter rule.</param>
        /// <param name="content">The content rule.</param>
        /// <param name="close">The closing delimiter rule.</param>
        /// <returns>A composed sequence rule.</returns>
        public static GrammarRule Between(GrammarRule open, GrammarRule content, GrammarRule close) =>
            Sequence(open, content, close);

        /// <summary>Matches an opening rule, content and closing rule in order.</summary>
        /// <param name="open">The opening delimiter rule.</param>
        /// <param name="content">The content rule.</param>
        /// <param name="close">The closing delimiter rule.</param>
        /// <returns>A composed sequence rule.</returns>
        public static GrammarRule Delimited(GrammarRule open, GrammarRule content, GrammarRule close) =>
            Sequence(open, content, close);

        /// <summary>Matches a rule only when it does not match, without consuming input.</summary>
        /// <param name="rule">The rule that must not match.</param>
        /// <returns>A negative lookahead rule.</returns>
        public static GrammarRule Not(GrammarRule rule)
        {
            ArgumentNullException.ThrowIfNull(rule);
            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.Not, Child = rule });
        }

        /// <summary>Matches a rule without consuming input.</summary>
        /// <param name="rule">The rule to look ahead for.</param>
        /// <returns>A positive lookahead rule.</returns>
        public static GrammarRule Lookahead(GrammarRule rule)
        {
            ArgumentNullException.ThrowIfNull(rule);
            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.Lookahead, Child = rule });
        }

        /// <summary>Defers a rule definition so recursive grammars can refer to themselves.</summary>
        /// <param name="factory">The factory invoked during compilation to resolve the rule body.</param>
        /// <returns>A recursive reference rule.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="factory"/> is null.</exception>
        public static GrammarRule Recursive(Func<GrammarRule> factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.Recursive, Factory = factory });
        }
    }

    /// <summary>
    /// Terminal token and character matching rules for grammars.
    /// </summary>
    /// <example>
    /// <code>
    /// var ifRule = Sequence(
    ///     Token.Exact(TokenKind.KeywordIf),
    ///     Token.Exact(TokenKind.Identifier).As("name"));
    /// </code>
    /// </example>
    public static class Token
    {
        /// <summary>Matches any token with the exact token kind.</summary>
        /// <param name="kind">The required token kind.</param>
        /// <returns>A token rule.</returns>
        public static GrammarRule Exact(TokenKind kind) =>
            new(new RuleNode { Kind = RuleNodeKind.TokenKind, TokenKind = kind });

        /// <summary>Matches a token with the exact kind and exact source text.</summary>
        /// <param name="kind">The required token kind.</param>
        /// <param name="text">The required exact token text.</param>
        /// <returns>A token rule.</returns>
        public static GrammarRule Exact(TokenKind kind, string text)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.TokenKindText, TokenKind = kind, Text = text });
        }

        /// <summary>Matches a token whose exact source text equals the supplied text.</summary>
        /// <param name="text">The exact token text.</param>
        /// <returns>A token rule.</returns>
        public static GrammarRule Text(string text)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            return new GrammarRule(new RuleNode { Kind = RuleNodeKind.TokenText, Text = text });
        }

        /// <summary>Matches a token with the exact token kind and exact source text.</summary>
        /// <param name="text">The exact token text.</param>
        /// <param name="kind">The required token kind.</param>
        /// <returns>A token rule.</returns>
        public static GrammarRule Text(string text, TokenKind kind) => Exact(kind, text);

        /// <summary>Matches a single-character token with the exact character text.</summary>
        /// <param name="character">The required character.</param>
        /// <returns>A token rule.</returns>
        public static GrammarRule Character(char character) =>
            new(new RuleNode { Kind = RuleNodeKind.Character, Character = character });

        /// <summary>Matches any one token of the supplied kinds.</summary>
        /// <param name="kinds">The accepted token kinds.</param>
        /// <returns>A token-set rule.</returns>
        /// <exception cref="ArgumentException">Thrown when no kinds are supplied.</exception>
        public static GrammarRule Any(params TokenKind[] kinds)
        {
            ArgumentNullException.ThrowIfNull(kinds);
            if (kinds.Length == 0)
            {
                throw new ArgumentException("At least one token kind is required.", nameof(kinds));
            }

            return new GrammarRule(new RuleNode
            {
                Kind = RuleNodeKind.TokenKinds,
                TokenKinds = (TokenKind[])kinds.Clone()
            });
        }

        /// <summary>Matches any token in the stream.</summary>
        /// <returns>A wildcard token rule.</returns>
        public static GrammarRule AnyToken() => new(new RuleNode { Kind = RuleNodeKind.AnyToken });

        /// <summary>Gets a rule matching an identifier token.</summary>
        public static GrammarRule Identifier => Exact(TokenKind.Identifier);

        /// <summary>Gets a rule matching a number token.</summary>
        public static GrammarRule Number => Exact(TokenKind.Number);

        /// <summary>Gets a rule matching a string token.</summary>
        public static GrammarRule String => Exact(TokenKind.String);
    }
}
