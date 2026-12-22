using AioMcp.Plugins.CodeIntelligence.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using Xunit;
using static AioMcp.Plugins.CodeIntelligence.Sdk.Grammar.Grammar;

namespace AioMcp.Plugins.CodeIntelligence.Tests
{
    /// <summary>
    /// Verifies the declarative grammar SDK, AST node builders, aliased fields, combinators,
    /// recursion, dispatch and parse failure behaviour.
    /// </summary>
    public sealed class GrammarTests
    {
        /// <summary>
        /// Verifies a sequence captures aliased fields in the builder dictionary and supplies a
        /// parser context with source offsets and text.
        /// </summary>
        [Fact]
        public void Sequence_with_aliases_builds_node_from_fields_dictionary()
        {
            var rule = Sequence(
                    Token.Exact(TokenKind.Identifier, "if"),
                    Between(
                        Token.Character('('),
                        Token.Exact(TokenKind.Identifier).As("condition"),
                        Token.Character(')')),
                    Between(
                        Token.Character('{'),
                        Token.Exact(TokenKind.Identifier).As("body"),
                        Token.Character('}')))
                .Node("IfStatement", (context, fields) =>
                {
                    Assert.Equal("IfStatement", context.Kind);
                    Assert.Equal("if (x) { y }", context.Text.ToString());
                    Assert.Equal(0, context.TokenStart);
                    Assert.Null(context.TokenKind);
                    Assert.Equal("x", fields["condition"].GetText(context.Source).ToString());
                    Assert.Equal("y", fields["body"].GetText(context.Source).ToString());
                    return new AstNode(
                        context.Kind!,
                        context.Start,
                        context.End,
                        children: [fields["condition"], fields["body"]],
                        fields: fields);
                });

            var engine = new GrammarEngine();
            engine.Register(rule);

            const string source = "if (x) { y }";
            var result = engine.Parse(source);

            Assert.True(result.Success);
            Assert.Equal(0, result.Start);
            Assert.Equal(source.Length, result.End);
            Assert.Equal(source.Length, result.Length);
            Assert.Equal(7, result.TokenCount);
            Assert.Equal(7, result.ConsumedTokens);
            Assert.NotNull(result.Root);
            Assert.Equal("IfStatement", result.Root!.Kind);
            Assert.Equal(2, result.Root.Children.Count);
            Assert.Equal("x", result.Root.GetField("condition")!.GetText(source).ToString());
            Assert.Equal("y", result.Root.GetField("body")!.GetText(source).ToString());
            Assert.Equal("if (x) { y }", result.GetText(source).ToString());
        }

        /// <summary>Verifies choice backtracks when an earlier alternative partially matches.</summary>
        [Fact]
        public void Choice_backtracks_between_alternatives()
        {
            var rule = Choice(
                    Sequence(Token.Text("a"), Token.Text("b")).Node("Ab"),
                    Sequence(Token.Text("a"), Token.Text("c")).Node("Ac"))
                .Node("Choice");

            var engine = new GrammarEngine();
            engine.Register(rule);
            var result = engine.Parse("a c");

            Assert.True(result.Success);
            Assert.Equal("Choice", result.Root!.Kind);
            Assert.Equal("Ac", result.Root.Children[0].Kind);
            Assert.Equal(2, result.ConsumedTokens);
        }

        /// <summary>Verifies optional, repetition, separated-list and bounded repeat combinators.</summary>
        [Fact]
        public void Repetition_and_optional_combinators_compose()
        {
            var list = Sequence(
                    Token.Exact(TokenKind.Identifier).As("first"),
                    ZeroOrMore(Sequence(Token.Character(','), Token.Exact(TokenKind.Identifier).As("rest"))),
                    Optional(Token.Character(';')))
                .Node("List", (context, fields) => new AstNode("List", context.Start, context.End, fields: fields));

            var engine = new GrammarEngine();
            engine.Register(list);
            var source = "a, b, c;";
            var result = engine.Parse(source);

            Assert.True(result.Success);
            Assert.Equal("List", result.Root!.Kind);
            Assert.Equal("a", result.Root.GetField("first")!.GetText(source).ToString());
            Assert.Equal("c", result.Root.GetField("rest")!.GetText(source).ToString());
            Assert.Equal(source.Length, result.End);
            Assert.Equal(6, result.ConsumedTokens);
        }

        /// <summary>Verifies recursive rules parse nested expressions and produce nested AST nodes.</summary>
        [Fact]
        public void Recursive_rule_parses_right_recursive_expression()
        {
            GrammarRule expression = null!;
            expression = Recursive(() => Choice(
                Sequence(
                    Token.Exact(TokenKind.Identifier),
                    Token.Character('+'),
                    expression).Node("Add"),
                Token.Exact(TokenKind.Identifier).Node("Identifier")));

            var engine = new GrammarEngine();
            engine.Register(expression);
            var result = engine.Parse("a+b+c");

            Assert.True(result.Success);
            Assert.Equal("Add", result.Root!.Kind);
            var inner = result.Root.Children[^1];
            Assert.Equal("Add", inner.Kind);
            Assert.Equal(5, result.ConsumedTokens);
        }

        /// <summary>Verifies lookahead and negative lookahead neither consume tokens nor leak state.</summary>
        [Fact]
        public void Lookahead_and_not_do_not_consume_or_leak_captures()
        {
            var guarded = Sequence(
                    Not(Token.Text("else")),
                    Lookahead(Token.Exact(TokenKind.Identifier)),
                    Token.Exact(TokenKind.Identifier).As("name"))
                .Node("Guarded", (context, fields) => new AstNode("Guarded", context.Start, context.End, fields: fields));

            var engine = new GrammarEngine();
            engine.Register(guarded);

            var result = engine.Parse("value");
            Assert.True(result.Success);
            Assert.Equal("value", result.Root!.GetField("name")!.GetText("value").ToString());
            Assert.Equal(1, result.ConsumedTokens);

            var rejected = engine.Parse("else");
            Assert.False(rejected.Success);
            Assert.Null(rejected.Root);
            Assert.NotNull(rejected.Error);
        }

        /// <summary>Verifies multiple registered rules dispatch by first token and comments are skipped.</summary>
        [Fact]
        public void Multiple_root_rules_dispatch_by_first_token_and_skip_comments()
        {
            var numberRule = Token.Exact(TokenKind.Number).Node("Number");
            var identifierRule = Token.Exact(TokenKind.Identifier).Node("Identifier");

            var engine = new GrammarEngine();
            engine.Register(numberRule);
            engine.Register(identifierRule);

            var number = engine.Parse("42");
            Assert.True(number.Success);
            Assert.Equal("Number", number.Root!.Kind);

            var identifier = engine.Parse("/* comment */ name // trailing");
            Assert.True(identifier.Success);
            Assert.Equal("Identifier", identifier.Root!.Kind);
            Assert.Equal("name", identifier.Root.GetText("/* comment */ name // trailing").ToString());
        }

        /// <summary>Verifies a grammar contributor registers rules through the supplied engine instance.</summary>
        [Fact]
        public void Grammar_contributor_receives_engine_and_registers_rules()
        {
            var engine = new GrammarEngine();
            IGrammarContributor contributor = new TestContributor();
            contributor.RegisterGrammar(engine);

            var result = engine.Parse("func name");
            Assert.True(result.Success);
            Assert.Equal("Function", result.Root!.Kind);
        }

        private sealed class TestContributor : IGrammarContributor
        {
            public void RegisterGrammar(IGrammarEngine engine)
            {
                engine.Register(Sequence(
                        Token.Text("func"),
                        Token.Exact(TokenKind.Identifier).As("name"))
                    .Node("Function", (context, fields) => new AstNode(
                        "Function",
                        context.Start,
                        context.End,
                        fields: fields)));
            }
        }
    }
}
