using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Grammar
{
    /// <summary>
    /// System-provided grammar rule engine passed to <see cref="IGrammarContributor.RegisterGrammar"/>.
    /// </summary>
    /// <remarks>
    /// Contributions register composable <see cref="GrammarRule"/> instances without names. The engine
    /// compiles rules into a flat instruction table and derives first-token dispatch triggers from each
    /// rule (including the first item of a sequence). Tokenisation and parsing use pooled buffers and a
    /// parse arena internally; contributors only deal with the declarative rule API.
    /// </remarks>
    /// <example>
    /// <code>
    /// public void RegisterGrammar(IGrammarEngine engine)
    /// {
    ///     var name = Token.Exact(TokenKind.Identifier).As("name");
    ///     var declaration = Grammar.Sequence(Token.Text("function"), name)
    ///         .Node("FunctionDeclaration", (context, fields) => new AstNode(
    ///             "FunctionDeclaration",
    ///             context.Start,
    ///             context.End,
    ///             children: [fields["name"]]));
    ///
    ///     engine.Register(declaration);
    /// }
    /// </code>
    /// </example>
    public interface IGrammarEngine
    {
        /// <summary>
        /// Registers a declarative grammar rule with the engine.
        /// </summary>
        /// <param name="rule">The rule to register.</param>
        /// <remarks>
        /// Rules have no name. Dispatch triggers are derived from the rule's possible first tokens; the
        /// first item of a sequence naturally becomes its trigger. Registering multiple rules lets the
        /// engine choose between them based on the first token of the stream.
        /// </remarks>
        /// <example>
        /// <code>
        /// engine.Register(Grammar.Sequence(
        ///     Token.Exact(TokenKind.KeywordIf),
        ///     SubExpression().As("condition"),
        ///     Scope().As("body")));
        /// </code>
        /// </example>
        void Register(GrammarRule rule);

        /// <summary>
        /// Parses a source span using the registered grammar rules.
        /// </summary>
        /// <param name="source">The source text to tokenise and parse.</param>
        /// <returns>A parse result containing the produced AST node or failure details.</returns>
        /// <remarks>
        /// Comments are skipped as trivia. The engine compiles all registered rules, tokenises into a
        /// pooled token buffer, selects candidate rules through a first-token switch table and evaluates
        /// them with arena-backed capture and child stacks.
        /// </remarks>
        /// <example>
        /// <code>
        /// GrammarParseResult result = engine.Parse(source);
        /// </code>
        /// </example>
        GrammarParseResult Parse(ReadOnlySpan<char> source);
    }
}
