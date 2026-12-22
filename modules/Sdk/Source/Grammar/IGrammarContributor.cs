namespace AioMcp.Plugins.CodeIntelligence.Sdk.Grammar
{
    /// <summary>
    /// Implemented by plugins to contribute grammar rules to the code intelligence engine.
    /// </summary>
    /// <remarks>
    /// This is the grammar counterpart to <c>ISyntaxContributor</c>. The engine passes itself as an
    /// <see cref="IGrammarEngine"/>; contributors register declarative rules through it and never see
    /// the tokeniser, parse arena or evaluation internals.
    /// </remarks>
    /// <example>
    /// <code>
    /// public sealed class DotNetGrammarContributor : IGrammarContributor
    /// {
    ///     public void RegisterGrammar(IGrammarEngine engine)
    ///     {
    ///         var name = Token.Exact(TokenKind.Identifier).As("name");
    ///         var ifRule = Grammar.Sequence(
    ///                 Token.Exact(TokenKind.KeywordIf),
    ///                 SubExpression().As("condition"),
    ///                 Scope().As("body"))
    ///             .Node("IfStatement", (context, fields) => new AstNode(
    ///                 "IfStatement",
    ///                 context.Start,
    ///             context.End,
    ///                 children: [fields["condition"], fields["body"]]));
    ///
    ///         engine.Register(ifRule);
    ///     }
    /// }
    /// </code>
    /// </example>
    public interface IGrammarContributor
    {
        /// <summary>
        /// Registers the plugin's declarative grammar rules with the supplied engine.
        /// </summary>
        /// <param name="engine">The system-provided rule engine used to register rules.</param>
        /// <remarks>
        /// Keep registration deterministic and perform no parsing or I/O inside this method.
        /// </remarks>
        /// <example>
        /// <code>
        /// engine.Register(Grammar.Sequence(
        ///     Token.Exact(TokenKind.KeywordFunction),
        ///     Token.Exact(TokenKind.Identifier).As("name"),
        ///     Scope().As("body")));
        /// </code>
        /// </example>
        void RegisterGrammar(IGrammarEngine engine);
    }
}
