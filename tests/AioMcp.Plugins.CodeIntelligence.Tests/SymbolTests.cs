using System.Text.Json;
using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AIO.Sdk.Execution;
using AioMcp.Plugins.CodeIntelligence.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Files;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using Xunit;
using static AioMcp.Plugins.CodeIntelligence.Sdk.Grammar.Grammar;

namespace AioMcp.Plugins.CodeIntelligence.Tests
{
    /// <summary>
    /// Verifies semantic AST node types, symbol search (wildcards, kinds, paths) and full symbol
    /// retrieval including preceding comment blocks.
    /// </summary>
    public sealed class SymbolTests
    {
        private const string SampleSource = """
            /// Adds two numbers.
            function add(a, b) { return a + b; }

            class Calculator {
                /** Multiplies two values. */
                function multiply(a, b) { return a * b; }
            }

            procedure work() { return a; }
            """;

        /// <summary>Verifies wildcard symbol search, kind filtering and narrowing validation.</summary>
        [Fact]
        public async Task Search_filters_symbols_by_wildcard_kind_and_path()
        {
            using var fixture = new SymbolFixture();
            var capability = new SearchSymbolsCapability();

            var wildcard = await fixture.InvokeAsync(capability, """{"query":"*ly"}""");
            Assert.True(wildcard.Success, wildcard.Error);
            Assert.Equal(1, wildcard.Output!["total"]!.GetValue<int>());
            var multiply = wildcard.Output["symbols"]!.AsArray()[0]!.AsObject();
            Assert.Equal("multiply", multiply["name"]!.GetValue<string>());
            Assert.Equal("Calculator.multiply", multiply["qualifiedName"]!.GetValue<string>());
            Assert.Equal("method", multiply["kind"]!.GetValue<string>());

            var classes = await fixture.InvokeAsync(capability, """{"kind":"class"}""");
            Assert.True(classes.Success, classes.Error);
            Assert.Equal(1, classes.Output!["total"]!.GetValue<int>());
            Assert.Equal("Calculator", classes.Output["symbols"]![0]!["name"]!.GetValue<string>());

            var procedures = await fixture.InvokeAsync(capability, """{"kind":"procedure"}""");
            Assert.True(procedures.Success, procedures.Error);
            Assert.Equal(1, procedures.Output!["total"]!.GetValue<int>());
            Assert.Equal("work", procedures.Output["symbols"]![0]!["name"]!.GetValue<string>());

            var functionsAndMethods = await fixture.InvokeAsync(capability, """{"kind":["function","method"]}""");
            Assert.True(functionsAndMethods.Success, functionsAndMethods.Error);
            Assert.Equal(2, functionsAndMethods.Output!["total"]!.GetValue<int>());

            var pathFiltered = await fixture.InvokeAsync(capability, """{"query":"a*","path":"*.code"}""");
            Assert.True(pathFiltered.Success, pathFiltered.Error);
            Assert.Equal(1, pathFiltered.Output!["total"]!.GetValue<int>());
            Assert.Equal("add", pathFiltered.Output["symbols"]![0]!["name"]!.GetValue<string>());

            var unfiltered = await fixture.InvokeAsync(capability, """{}""");
            Assert.False(unfiltered.Success);
            Assert.Equal("invalid_arguments", unfiltered.ErrorCode);

            var unknownKind = await fixture.InvokeAsync(capability, """{"kind":"not-a-kind"}""");
            Assert.False(unknownKind.Success);
            Assert.Equal("invalid_arguments", unknownKind.ErrorCode);
        }

        /// <summary>Verifies full function retrieval includes a directly preceding comment block.</summary>
        [Fact]
        public async Task Read_returns_function_with_preceding_comment_block_as_context()
        {
            using var fixture = new SymbolFixture();
            var capability = new ReadSymbolCapability();

            var add = await fixture.InvokeAsync(capability, """{"path":"sample.code","name":"add"}""");
            Assert.True(add.Success, add.Error);
            var addOutput = add.Output!;
            Assert.Equal("function", addOutput["kind"]!.GetValue<string>());
            Assert.True(addOutput["hasComment"]!.GetValue<bool>());
            Assert.Equal("/// Adds two numbers.", addOutput["comment"]!["text"]!.GetValue<string>());
            Assert.StartsWith("/// Adds two numbers.\nfunction add", addOutput["text"]!.GetValue<string>());
            Assert.StartsWith("function add", addOutput["symbolText"]!.GetValue<string>());
            Assert.True(addOutput["start"]!.GetValue<int>() < addOutput["symbolStart"]!.GetValue<int>());

            var multiply = await fixture.InvokeAsync(capability, """{"path":"sample.code","name":"Calculator.multiply"}""");
            Assert.True(multiply.Success, multiply.Error);
            Assert.Equal("method", multiply.Output!["kind"]!.GetValue<string>());
            Assert.Equal("/** Multiplies two values. */", multiply.Output["comment"]!["text"]!.GetValue<string>());
            Assert.Contains("function multiply", multiply.Output["text"]!.GetValue<string>());

            var withoutComment = await fixture.InvokeAsync(
                capability,
                """{"path":"sample.code","name":"add","include_comment":false}""");
            Assert.True(withoutComment.Success, withoutComment.Error);
            Assert.False(withoutComment.Output!["hasComment"]!.GetValue<bool>());
            Assert.StartsWith("function add", withoutComment.Output["text"]!.GetValue<string>());

            var wrongKind = await fixture.InvokeAsync(
                capability,
                """{"path":"sample.code","name":"add","kind":"class"}""");
            Assert.False(wrongKind.Success);
            Assert.Equal("symbol_not_found", wrongKind.ErrorCode);

            var missing = await fixture.InvokeAsync(
                capability,
                """{"path":"sample.code","name":"missing"}""");
            Assert.False(missing.Success);
            Assert.Equal("symbol_not_found", missing.ErrorCode);
        }

        private sealed class TestGrammarContributor : IGrammarContributor, IFileExtensionHandler
        {
            public IReadOnlyList<string> GetSupportedExtensions() => ["*.code"];

            public void RegisterGrammar(IGrammarEngine engine)
            {
                var identifier = Token.Exact(TokenKind.Identifier);
                var parameters = Optional(SeparatedList(OneOrMore(identifier), Token.Character(',')));
                var bodyToken = Sequence(Not(Token.Character('}')), Token.AnyToken());
                var body = Between(Token.Character('{'), ZeroOrMore(bodyToken), Token.Character('}'));
                var callablePrefix = Sequence(
                    identifier.As("name"),
                    Between(Token.Character('('), parameters, Token.Character(')')),
                    body.As("body"));

                var function = Sequence(Token.Text("function"), callablePrefix)
                    .Node(AstNodeType.Function, "Function", (context, fields) => new AstNode(
                        "Function",
                        context.Start,
                        context.End,
                        children: context.Children,
                        fields: fields,
                        nodeType: AstNodeType.Function));
                var method = Sequence(Token.Text("function"), callablePrefix)
                    .Node(AstNodeType.Method, "Method", (context, fields) => new AstNode(
                        "Method",
                        context.Start,
                        context.End,
                        children: context.Children,
                        fields: fields,
                        nodeType: AstNodeType.Method));
                var procedure = Sequence(Token.Text("procedure"), callablePrefix)
                    .Node(AstNodeType.Procedure, "Procedure", (context, fields) => new AstNode(
                        "Procedure",
                        context.Start,
                        context.End,
                        children: context.Children,
                        fields: fields,
                        nodeType: AstNodeType.Procedure));
                var @class = Sequence(
                        Token.Text("class"),
                        identifier.As("name"),
                        Between(Token.Character('{'), ZeroOrMore(method), Token.Character('}')))
                    .Node(AstNodeType.Class, "Class", (context, fields) => new AstNode(
                        "Class",
                        context.Start,
                        context.End,
                        children: [.. context.Children],
                        fields: fields,
                        nodeType: AstNodeType.Class));
                var document = ZeroOrMore(Choice(@class, function, procedure))
                    .Node(AstNodeType.Document, "Document", (context, fields) => new AstNode(
                        "Document",
                        context.Start,
                        context.End,
                        children: context.Children,
                        nodeType: AstNodeType.Document));

                engine.Register(document);
            }
        }

        private sealed class SymbolFixture : IDisposable
        {
            private readonly string _root;

            public SymbolFixture()
            {
                _root = Path.Combine(Path.GetTempPath(), "aio-symbol-tests-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_root);
                File.WriteAllText(Path.Combine(_root, "sample.code"), SampleSource);
                GrammarRuntime.Reset();
                GrammarRuntime.Register(new TestGrammarContributor());
            }

            public async Task<CapabilityResult> InvokeAsync(ICapability capability, string json)
            {
                using var document = JsonDocument.Parse(json);
                var services = new TestPluginContext(_root);
                var invocation = new CapabilityInvocation
                {
                    ExecutionId = "exec_test",
                    CapabilityId = capability.Describe().Id,
                    Arguments = document.RootElement.Clone(),
                    Services = services,
                    Execution = null!
                };
                return await capability.ExecuteAsync(invocation, CancellationToken.None);
            }

            public void Dispose()
            {
                GrammarRuntime.Reset();
                try
                {
                    Directory.Delete(_root, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }

        private sealed class TestPluginContext : IPluginContext
        {
            public TestPluginContext(string root)
            {
                Project = new TestProject(root);
            }

            public string PluginId => "aio.code-intelligence";
            public IPluginStorage Storage => null!;
            public IPluginLogger Logger => null!;
            public IProjectContext Project { get; }
            public JsonElement Configuration => default;
            public AIO.Sdk.Eventing.IEventBus Events => null!;
            public bool HasPermission(AioPermission permission) => true;
        }

        private sealed class TestProject : IProjectContext
        {
            public TestProject(string root)
            {
                RootPath = Path.GetFullPath(root);
                Name = "symbol-tests";
            }

            public string RootPath { get; }
            public string Name { get; }
            public string? ConfigPath => null;

            public string ResolvePath(string path)
            {
                var full = Path.GetFullPath(Path.Combine(RootPath, path));
                if (!full.StartsWith(RootPath, StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException($"Path '{path}' resolves outside the project root.");
                }

                return full;
            }

            public bool IsPathWithinProject(string path) =>
                Path.GetFullPath(path).StartsWith(RootPath, StringComparison.Ordinal);
        }
    }
}
