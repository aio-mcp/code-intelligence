using System.Text.Json;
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
    /// Verifies targeted edit operations: rename with dependency lookup, add method, parameter
    /// operations, full symbol replacement and missing file-handler guidance.
    /// </summary>
    public sealed class EditTests
    {
        private const string SampleSource = """
            /// Adds two numbers.
            function add(a, b) { return a + b; }

            class Calculator {
                /** Multiplies two values. */
                function multiply(a, b) { return a * b; }
            }
            """;

        private const string UsageSource = """
            function caller() { return add(a, b); }
            function compute() { return multiply(a, b); }
            function make() { return Calculator(); }
            """;

        /// <summary>Renames functions, methods and classes and updates dependencies in other files.</summary>
        [Fact]
        public async Task Rename_symbol_updates_declaration_and_dependencies()
        {
            using var fixture = new EditFixture();
            var capability = new EditCodeCapability();

            var renamedFunction = await fixture.InvokeAsync(
                capability,
                """{"operation":"rename_symbol","path":"sample.code","name":"add","new_name":"sum"}""");
            Assert.True(renamedFunction.Success, renamedFunction.Error);
            Assert.Equal(2, renamedFunction.Output!["occurrences"]!.GetValue<int>());
            Assert.Contains("sample.code", renamedFunction.Output["filesChanged"]!.AsArray().Select(node => node!.GetValue<string>()));
            Assert.Contains("usage.code", renamedFunction.Output["filesChanged"]!.AsArray().Select(node => node!.GetValue<string>()));
            Assert.Contains("function sum(a, b)", fixture.Read("sample.code"));
            Assert.Contains("return sum(a, b)", fixture.Read("usage.code"));
            Assert.DoesNotContain("function add", fixture.Read("sample.code"));

            var renamedMethod = await fixture.InvokeAsync(
                capability,
                """{"operation":"rename_method","path":"sample.code","name":"Calculator.multiply","new_name":"times"}""");
            Assert.True(renamedMethod.Success, renamedMethod.Error);
            Assert.Equal(2, renamedMethod.Output!["occurrences"]!.GetValue<int>());
            Assert.Contains("function times(a, b)", fixture.Read("sample.code"));
            Assert.Contains("return times(a, b)", fixture.Read("usage.code"));

            var renamedClass = await fixture.InvokeAsync(
                capability,
                """{"operation":"rename_class","path":"sample.code","name":"Calculator","new_name":"AdvancedCalculator"}""");
            Assert.True(renamedClass.Success, renamedClass.Error);
            Assert.Equal(2, renamedClass.Output!["occurrences"]!.GetValue<int>());
            Assert.Contains("class AdvancedCalculator", fixture.Read("sample.code"));
            Assert.Contains("return AdvancedCalculator()", fixture.Read("usage.code"));

            var dryRun = await fixture.InvokeAsync(
                capability,
                """{"operation":"rename_symbol","path":"sample.code","name":"sum","new_name":"total","dry_run":true}""");
            Assert.True(dryRun.Success, dryRun.Error);
            Assert.True(dryRun.Output!["dryRun"]!.GetValue<bool>());
            Assert.Contains("function sum(a, b)", fixture.Read("sample.code"));
        }

        /// <summary>Adds a method inside the target class body before its closing brace.</summary>
        [Fact]
        public async Task Add_method_inserts_member_into_class()
        {
            using var fixture = new EditFixture();
            var capability = new EditCodeCapability();

            var result = await fixture.InvokeAsync(
                capability,
                """
                {
                  "operation": "add_method",
                  "path": "sample.code",
                  "class_name": "Calculator",
                  "source": "function subtract(a, b) { return a - b; }"
                }
                """);
            Assert.True(result.Success, result.Error);
            var text = fixture.Read("sample.code");
            var multiplyIndex = text.IndexOf("function multiply", StringComparison.Ordinal);
            var subtractIndex = text.IndexOf("function subtract", StringComparison.Ordinal);
            var classCloseIndex = text.LastIndexOf('}');
            Assert.True(multiplyIndex >= 0 && subtractIndex > multiplyIndex && subtractIndex < classCloseIndex, text);
            Assert.Contains("function subtract(a, b) { return a - b; }", text);
        }

        /// <summary>Exercises get, add, rename, edit and delete parameter operations.</summary>
        [Fact]
        public async Task Parameter_operations_modify_targeted_parameter_ranges()
        {
            using var fixture = new EditFixture();
            var capability = new EditCodeCapability();

            var get = await fixture.InvokeAsync(
                capability,
                """{"operation":"get_parameters","path":"sample.code","name":"add"}""");
            Assert.True(get.Success, get.Error);
            var parameters = get.Output!["parameters"]!.AsArray();
            Assert.Equal(["a", "b"], parameters.Select(item => item!["name"]!.GetValue<string>()).ToArray());
            Assert.False(get.Output["changed"]!.GetValue<bool>());

            var add = await fixture.InvokeAsync(
                capability,
                """{"operation":"add_parameter","path":"sample.code","name":"add","parameter":"c"}""");
            Assert.True(add.Success, add.Error);
            Assert.Contains("function add(a, b, c)", fixture.Read("sample.code"));

            var rename = await fixture.InvokeAsync(
                capability,
                """{"operation":"rename_parameter","path":"sample.code","name":"add","parameter":"a","new_name":"left"}""");
            Assert.True(rename.Success, rename.Error);
            var renamedText = fixture.Read("sample.code");
            Assert.Contains("function add(left, b, c)", renamedText);
            Assert.Contains("return left + b", renamedText);

            var edit = await fixture.InvokeAsync(
                capability,
                """{"operation":"edit_parameter","path":"sample.code","name":"add","parameter":"b","replacement":"long b"}""");
            Assert.True(edit.Success, edit.Error);
            Assert.Contains("function add(left, long b, c)", fixture.Read("sample.code"));

            var delete = await fixture.InvokeAsync(
                capability,
                """{"operation":"delete_parameter","path":"sample.code","name":"add","parameter":"c"}""");
            Assert.True(delete.Success, delete.Error);
            Assert.Contains("function add(left, long b)", fixture.Read("sample.code"));

            var after = await fixture.InvokeAsync(
                capability,
                """{"operation":"get_parameters","path":"sample.code","name":"add"}""");
            Assert.True(after.Success, after.Error);
            var afterParameters = after.Output!["parameters"]!.AsArray();
            Assert.Equal(["left", "b"], afterParameters.Select(item => item!["name"]!.GetValue<string>()).ToArray());
            Assert.Equal("long b", afterParameters[1]!["text"]!.GetValue<string>());
        }

        /// <summary>Replaces full function blocks and optionally includes preceding comments.</summary>
        [Fact]
        public async Task Replace_symbol_replaces_block_and_handles_comment_context()
        {
            using var fixture = new EditFixture();
            var capability = new EditCodeCapability();

            var replaced = await fixture.InvokeAsync(
                capability,
                """
                {
                  "operation": "replace_function",
                  "path": "sample.code",
                  "name": "Calculator.multiply",
                  "source": "function multiply(a, b) { return a * b * 2; }"
                }
                """);
            Assert.True(replaced.Success, replaced.Error);
            var text = fixture.Read("sample.code");
            Assert.Contains("return a * b * 2;", text);
            Assert.Contains("/** Multiplies two values. */", text);

            var withComment = await fixture.InvokeAsync(
                capability,
                """
                {
                  "operation": "edit_function",
                  "path": "sample.code",
                  "name": "add",
                  "source": "function add(x, y) { return x + y; }",
                  "include_comment": true
                }
                """);
            Assert.True(withComment.Success, withComment.Error);
            var updated = fixture.Read("sample.code");
            Assert.DoesNotContain("/// Adds two numbers.", updated);
            Assert.Contains("function add(x, y) { return x + y; }", updated);
        }

        /// <summary>Returns actionable guidance when no file extension handler supports the file type.</summary>
        [Fact]
        public async Task Unsupported_file_type_returns_handler_guidance()
        {
            using var fixture = new EditFixture();
            fixture.Write("unknown.xyz", SampleSource);
            var capability = new EditCodeCapability();

            var result = await fixture.InvokeAsync(
                capability,
                """{"operation":"rename_symbol","path":"unknown.xyz","name":"add","new_name":"sum"}""");
            Assert.False(result.Success);
            Assert.Equal("no_file_handler", result.ErrorCode);
            Assert.Contains("IFileExtensionHandler", result.Error);
            Assert.Contains("language-support", result.Error);
            Assert.Contains("Would you like", result.Error);
        }

        private sealed class TestGrammarContributor : IGrammarContributor, ILanguageFileExtensionHandler
        {
            public string LanguageId => "csharp";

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
                var @class = Sequence(
                        Token.Text("class"),
                        identifier.As("name"),
                        Between(Token.Character('{'), ZeroOrMore(method), Token.Character('}')))
                    .Node(AstNodeType.Class, "Class", (context, fields) => new AstNode(
                        "Class",
                        context.Start,
                        context.End,
                        children: context.Children,
                        fields: fields,
                        nodeType: AstNodeType.Class));
                var document = ZeroOrMore(Choice(@class, function))
                    .Node(AstNodeType.Document, "Document", (context, fields) => new AstNode(
                        "Document",
                        context.Start,
                        context.End,
                        children: context.Children,
                        nodeType: AstNodeType.Document));

                engine.Register(document);
            }
        }

        private sealed class EditFixture : IDisposable
        {
            private readonly string _root;

            public EditFixture()
            {
                _root = Path.Combine(Path.GetTempPath(), "aio-edit-tests-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_root);
                Write("sample.code", SampleSource);
                Write("usage.code", UsageSource);
                GrammarRuntime.Reset();
                GrammarRuntime.Register(new TestGrammarContributor());
            }

            public string Read(string relativePath) => File.ReadAllText(Path.Combine(_root, relativePath));

            public void Write(string relativePath, string content) =>
                File.WriteAllText(Path.Combine(_root, relativePath), content);

            public async Task<CapabilityResult> InvokeAsync(ICapability capability, string json, AIO.Sdk.Eventing.IEventBus? events = null)
            {
                using var document = JsonDocument.Parse(json);
                var services = new TestPluginContext(_root, events);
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
            public TestPluginContext(string root, AIO.Sdk.Eventing.IEventBus? events = null)
            {
                Project = new TestProject(root);
                _events = events;
            }

            public string PluginId => "aio.code-intelligence";
            public IPluginStorage Storage => null!;
            public IPluginLogger Logger => null!;
            public IProjectContext Project { get; }
            public JsonElement Configuration => default;
            private readonly AIO.Sdk.Eventing.IEventBus? _events;
            public AIO.Sdk.Eventing.IEventBus Events => _events!;
            public bool HasPermission(AioPermission permission) => true;
        }

        private sealed class TestProject : IProjectContext
        {
            public TestProject(string root)
            {
                RootPath = Path.GetFullPath(root);
                Name = "edit-tests";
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
        /// <summary>Dispatches a C# file edit event and attaches event notices to the edit response.</summary>
        [Fact]
        public async Task Edit_dispatches_csharp_file_event_and_attaches_notices()
        {
        using var fixture = new EditFixture();
        var bus = new AIO.Sdk.Eventing.InMemoryEventBus();
        using var bridge = new AioMcp.Plugins.CodeIntelligence.Events.CodeIntelligenceEvents(bus, null);
        using var subscription = bridge.On("file:csharp:edit", (file, response) =>
        {
        if (file.Path == "sample.code" &&
        file.Content?.Contains("function sum", StringComparison.Ordinal) == true)
        {
        response.Notice("Do not swallow silent exceptions");
        }
        });

        var capability = new EditCodeCapability();
        var result = await fixture.InvokeAsync(
        capability,
        """{"operation":"rename_symbol","path":"sample.code","name":"add","new_name":"sum"}""",
        bus);

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.Output!["notices"]);
        Assert.Equal("Do not swallow silent exceptions",
        result.Output["notices"]![0]!["message"]!.GetValue<string>());
        }
    }
}
