using System.Text.Json;
using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Capabilities;
using AIO.Sdk.Context;
using AIO.Sdk.Execution;
using AIO.Sdk.Skills;
using AioMcp.Plugins.CodeIntelligence.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Frameworks;
using AioMcp.Plugins.CodeIntelligence.Grammar;
using AioMcp.Plugins.CodeIntelligence.Profiles;
using AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks;
using AioMcp.Plugins.CodeIntelligence.Skills;
using Xunit;

namespace AioMcp.Plugins.CodeIntelligence.Tests
{
    /// <summary>
    /// Verifies plugin-authoring guidance, just-in-time skill metadata, the Framework SDK helper,
    /// framework runtime detection and the framework knowledge capability/profile integration.
    /// </summary>
    public sealed class FrameworkAndAuthoringTests
    {
        /// <summary>Verifies the plugin registers authoring skills/categories/capabilities with rich guidance.</summary>
        [Fact]
        public void Plugin_registers_authoring_skills_categories_and_capabilities()
        {
            var builder = new PluginBuilder();
            new CodeIntelligencePlugin().Configure(builder);

            var skillIds = builder.Skills.Select(registration => registration.Descriptor.Id).ToList();
            Assert.Contains(PluginAuthoringCapability.LanguageAuthoringSkillId, skillIds);
            Assert.Contains(PluginAuthoringCapability.FrameworkAuthoringSkillId, skillIds);

            var categoryIds = builder.Categories.Select(registration => registration.Descriptor.Id).ToList();
            Assert.Contains("codeintelligence", categoryIds);
            Assert.Contains("codeintelligence.plugin-authoring", categoryIds);
            var authoringCategory = builder.Categories
                .Select(registration => registration.Descriptor)
                .Single(descriptor => descriptor.Id == "codeintelligence.plugin-authoring");
            Assert.Contains(PluginAuthoringCapability.LanguageAuthoringSkillId, authoringCategory.Skills);
            Assert.Contains(PluginAuthoringCapability.FrameworkAuthoringSkillId, authoringCategory.Skills);
            Assert.Contains(PluginAuthoringCapability.CapabilityId, authoringCategory.Capabilities);
            Assert.Contains(FrameworkKnowledgeCapability.CapabilityId, authoringCategory.Capabilities);

            var capabilityIds = builder.Capabilities.Select(registration => registration.Descriptor.Id).ToList();
            Assert.Contains(PluginAuthoringCapability.CapabilityId, capabilityIds);
            Assert.Contains(FrameworkKnowledgeCapability.CapabilityId, capabilityIds);

            var languageSkill = builder.Skills
                .Select(registration => registration.Descriptor)
                .Single(skill => skill.Id == PluginAuthoringCapability.LanguageAuthoringSkillId);
            Assert.Contains("Load this skill", languageSkill.Description);
            Assert.Contains("only", languageSkill.Description, StringComparison.OrdinalIgnoreCase);
            Assert.True(languageSkill.Instructions.Length > 4000);
            Assert.Contains("## ", languageSkill.Instructions);
            Assert.Contains("Never introduce a tokeniser", languageSkill.Instructions);
            Assert.Contains("AST parser", languageSkill.Instructions);
            Assert.Contains("notify the user", languageSkill.Instructions, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ISyntaxContributor", languageSkill.Instructions);
            Assert.Contains("IGrammarContributor", languageSkill.Instructions);
            Assert.Contains("IFileExtensionHandler", languageSkill.Instructions);
            Assert.Contains("TestPluginContext", languageSkill.Instructions);
            Assert.Contains("scripts/runner.zsh --test", languageSkill.Instructions);
            Assert.Contains("dotnet test", languageSkill.Instructions);
            Assert.Contains("Validation", languageSkill.Instructions);
            Assert.Contains(PluginAuthoringCapability.CapabilityId, languageSkill.RecommendedCapabilities);
            Assert.NotEmpty(languageSkill.WorkflowGuidance);
            Assert.Contains(languageSkill.WorkflowGuidance, line => line.Contains("just-in-time", StringComparison.OrdinalIgnoreCase));

            var frameworkSkill = builder.Skills
                .Select(registration => registration.Descriptor)
                .Single(skill => skill.Id == PluginAuthoringCapability.FrameworkAuthoringSkillId);
            Assert.Contains("only", frameworkSkill.Description, StringComparison.OrdinalIgnoreCase);
            Assert.True(frameworkSkill.Instructions.Length > 3000);
            Assert.Contains("IFrameworkContributor", frameworkSkill.Instructions);
            Assert.Contains("AddFramework", frameworkSkill.Instructions);
            Assert.Contains("codeintelligence.framework.knowledge", frameworkSkill.Instructions);
            Assert.Contains("codeintelligence.react.component.create", frameworkSkill.Instructions);
            Assert.Contains("## Testing framework plugins", frameworkSkill.Instructions);
            Assert.Contains("Validation", frameworkSkill.Instructions);
            Assert.Contains(frameworkSkill.WorkflowGuidance, line => line.Contains("just-in-time", StringComparison.OrdinalIgnoreCase));

            var authoringCapability = builder.Capabilities
                .Select(registration => registration.Descriptor)
                .Single(descriptor => descriptor.Id == PluginAuthoringCapability.CapabilityId);
            Assert.Equal(["codeintelligence-plugin-authoring", "codeintelligence-framework-authoring"], authoringCapability.Skills);
            var frameworkCapability = builder.Capabilities
                .Select(registration => registration.Descriptor)
                .Single(descriptor => descriptor.Id == FrameworkKnowledgeCapability.CapabilityId);
            Assert.NotNull(frameworkCapability.InputSchema);
            Assert.NotNull(frameworkCapability.OutputSchema);
            Assert.Contains(AioPermission.FileSystemRead, frameworkCapability.Permissions);
        }

        /// <summary>Verifies the authoring capability returns the no-custom-parser contract and testing workflow.</summary>
        [Fact]
        public async Task Plugin_authoring_capability_returns_sdk_contract_and_no_parser_rules()
        {
            using var fixture = new FrameworkFixture();
            var capability = new PluginAuthoringCapability();
            var result = await fixture.InvokeAsync(capability, "{}");

            Assert.True(result.Success, result.Error);
            var output = result.Output!;
            var hardRules = output["hardRules"]!.AsArray().Select(node => node!.GetValue<string>()).ToList();
            Assert.Contains(hardRules, rule => rule.Contains("tokeniser", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(hardRules, rule => rule.Contains("AST parser", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(hardRules, rule => rule.Contains("tell the user", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(hardRules, rule => rule.Contains("just-in-time", StringComparison.OrdinalIgnoreCase));

            var packageIds = output["packages"]!.AsArray().Select(node => node!["id"]!.GetValue<string>()).ToList();
            Assert.Contains("AioMcp.Plugins.CodeIntelligence.Sdk", packageIds);
            Assert.Contains("AIO.Sdk", packageIds);
            Assert.DoesNotContain("AioMcp.Plugins.CodeIntelligence.Framework.Sdk", packageIds);
            Assert.Contains(
                output["packages"]!.AsArray(),
                node => node!["id"]!.GetValue<string>() == "AioMcp.Plugins.CodeIntelligence.Sdk" &&
                        node["role"]!.GetValue<string>().Contains("IFrameworkContributor", StringComparison.Ordinal));

            var contracts = output["contracts"]!.AsArray().Select(node => node!["name"]!.GetValue<string>()).ToList();
            Assert.Contains("ISyntaxContributor", contracts);
            Assert.Contains("IGrammarContributor", contracts);
            Assert.Contains("IFileExtensionHandler / ILanguageFileExtensionHandler", contracts);
            Assert.Contains("IFrameworkContributor", contracts);

            var testing = output["testing"]!.AsArray().Select(node => node!.GetValue<string>()).ToList();
            Assert.Contains(testing, item => item.Contains("dotnet test", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(testing, item => item.Contains("runner.zsh --test", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(testing, item => item.Contains("TestPluginContext", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(testing, item => item.Contains("dotnet pack", StringComparison.OrdinalIgnoreCase));

            Assert.Equal(
                [PluginAuthoringCapability.LanguageAuthoringSkillId, PluginAuthoringCapability.FrameworkAuthoringSkillId],
                output["skills"]!.AsArray().Select(node => node!.GetValue<string>()));
            Assert.Contains("just-in-time", output["skillGuidance"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Verifies AddFramework registers a category, synthesized knowledge skill and capability.</summary>
        [Fact]
        public async Task Add_framework_registers_category_knowledge_skill_and_component_capability()
        {
            using var fixture = new FrameworkFixture();
            var contributor = new ReactFrameworkContributor();
            var builder = new PluginBuilder();
            builder.AddFramework(contributor);

            var category = Assert.Single(builder.Categories).Descriptor;
            Assert.Equal("software.react-engineering", category.Id);
            Assert.Equal("React Engineering", category.Name);
            Assert.Contains("react", category.Tags);
            Assert.Contains("framework", category.Tags);
            Assert.Contains("javascript", category.Tags);
            Assert.Contains("codeintelligence.code.edit", category.Capabilities);
            Assert.Contains("codeintelligence.react.component.create", category.Capabilities);
            Assert.Contains("react-engineering", category.Skills);
            Assert.Contains("typescript-engineering", category.Related);

            var skill = Assert.Single(builder.Skills).Descriptor;
            Assert.Equal("react-engineering", skill.Id);
            Assert.Contains("React component standards", skill.Instructions);
            Assert.Contains("## Standards", skill.Instructions);
            Assert.Contains("## Guidelines", skill.Instructions);
            Assert.Contains("## Validation", skill.Instructions);
            Assert.Contains("https://react.dev/", skill.Instructions);
            Assert.Contains("codeintelligence.react.component.create", skill.Instructions);
            Assert.Contains("Load this skill only when working with React", skill.Instructions);
            Assert.Contains("Load only when working with React", skill.Description);
            Assert.Contains("react", skill.Categories);
            Assert.Equal("1.2.0", skill.Version);

            var capability = Assert.Single(builder.Capabilities);
            Assert.Equal("codeintelligence.react.component.create", capability.Descriptor.Id);
            Assert.Contains("react-engineering", capability.Descriptor.Skills);
            Assert.NotNull(capability.Descriptor.InputSchema);
            Assert.Contains(AioPermission.FileSystemWrite, capability.Descriptor.Permissions);

            using var document = JsonDocument.Parse("""{"name":"Button"}""");
            var invocation = new CapabilityInvocation
            {
                ExecutionId = "exec_test",
                CapabilityId = capability.Descriptor.Id,
                Arguments = document.RootElement.Clone(),
                Services = new FrameworkPluginContext(fixture.RootPath),
                Execution = null!
            };
            var created = await capability.Handler(invocation, CancellationToken.None);
            Assert.True(created.Success, created.Error);
            Assert.Equal("Button", created.Output!["componentName"]!.GetValue<string>());
            Assert.Equal("src/components/Button.tsx", created.Output["path"]!.GetValue<string>());
            var written = fixture.Read("src/components/Button.tsx");
            Assert.Contains("export function Button()", written);
            Assert.Contains("return <button>Button</button>;", written);

            using var invalidDocument = JsonDocument.Parse("{}");
            var invalidInvocation = new CapabilityInvocation
            {
                ExecutionId = "exec_test",
                CapabilityId = capability.Descriptor.Id,
                Arguments = invalidDocument.RootElement.Clone(),
                Services = new FrameworkPluginContext(fixture.RootPath),
                Execution = null!
            };
            var invalid = await capability.Handler(invalidInvocation, CancellationToken.None);
            Assert.False(invalid.Success);
            Assert.Equal("invalid_arguments", invalid.ErrorCode);

            using var traversalDocument = JsonDocument.Parse("""{"name":"Button","path":"../outside.tsx"}""");
            var traversalInvocation = new CapabilityInvocation
            {
                ExecutionId = "exec_test",
                CapabilityId = capability.Descriptor.Id,
                Arguments = traversalDocument.RootElement.Clone(),
                Services = new FrameworkPluginContext(fixture.RootPath),
                Execution = null!
            };
            var traversal = await capability.Handler(traversalInvocation, CancellationToken.None);
            Assert.False(traversal.Success);
            Assert.Equal("path_outside_project", traversal.ErrorCode);
        }

        /// <summary>Verifies explicit skills win over synthesized skills and invalid contributions fail fast.</summary>
        [Fact]
        public void Add_framework_keeps_explicit_skills_and_validates_metadata()
        {
            var builder = new PluginBuilder();
            builder.AddFramework(new ExplicitSkillFrameworkContributor());
            var skill = Assert.Single(builder.Skills).Descriptor;
            Assert.Equal("custom-framework-expert", skill.Id);
            Assert.Equal("Custom Framework Engineering", builder.Categories[0].Descriptor.Name);
            Assert.Contains("custom-framework-expert", builder.Capabilities[0].Descriptor.Skills);

            Assert.Throws<ArgumentException>(() => new PluginBuilder().AddFramework(new InvalidFrameworkContributor()));
            Assert.Throws<ArgumentException>(() => new PluginBuilder().AddFramework(new MissingHandlerFrameworkContributor()));
        }

        /// <summary>Verifies FrameworkRuntime detects frameworks and the knowledge capability filters contributions.</summary>
        [Fact]
        public async Task Framework_knowledge_capability_reports_contributions_and_detected_frameworks()
        {
            using var fixture = new FrameworkFixture();
            fixture.Write("package.json", """
                {
                  "name": "demo-ui",
                  "dependencies": { "react": "^18.2.0", "react-dom": "^18.2.0" }
                }
                """);
            fixture.Write("src/Button.tsx", """
                import React from "react";
                export function Button() { return <button>Button</button>; }
                """);
            fixture.Write("src/client.ts", """
                import { thing } from "custom-lib";
                export const value = thing;
                """);
            FrameworkRuntime.Reset();
            try
            {
                Assert.True(FrameworkRuntime.Register(new ReactFrameworkContributor()));
                Assert.False(FrameworkRuntime.Register(new ReactFrameworkContributor()));
                Assert.True(FrameworkRuntime.Register(new MarkerFrameworkContributor()));

                var detected = FrameworkRuntime.Detect(fixture.RootPath);
                var detectedIds = detected.Select(entry => entry.Descriptor.Id).ToList();
                Assert.Contains("react", detectedIds);
                Assert.Contains("marker-fw", detectedIds);

                var capability = new FrameworkKnowledgeCapability();
                var all = await fixture.InvokeAsync(capability, "{}");
                Assert.True(all.Success, all.Error);
                Assert.Equal(2, all.Output!["frameworkCount"]!.GetValue<int>());
                Assert.Contains("react", all.Output["detectedFrameworks"]!.AsArray().Select(node => node!.GetValue<string>()));
                Assert.Contains("marker-fw", all.Output["detectedFrameworks"]!.AsArray().Select(node => node!.GetValue<string>()));
                var react = all.Output["frameworks"]!.AsArray()
                    .Select(node => node!.AsObject())
                    .Single(framework => framework["id"]!.GetValue<string>() == "react");
                Assert.Equal("javascript", react["ecosystem"]!.GetValue<string>());
                Assert.Contains("react", react["detection"]!["packages"]!.AsArray().Select(node => node!.GetValue<string>()));
                Assert.Contains("https://react.dev/", react["knowledge"]!.ToJsonString());
                Assert.Contains("codeintelligence.react.component.create", react["capabilities"]!.AsArray().Select(node => node!.GetValue<string>()));
                Assert.Equal(2, react["knowledgeCount"]!.GetValue<int>());
                Assert.Contains("react-engineering", react["skills"]!.AsArray().Select(node => node!.GetValue<string>()));
                Assert.Contains("just-in-time", all.Output["guidance"]!.GetValue<string>());

                var standards = await fixture.InvokeAsync(capability, """{"framework":"react","kind":"standard"}""");
                Assert.True(standards.Success, standards.Error);
                var standardFramework = Assert.Single(standards.Output!["frameworks"]!.AsArray());
                Assert.Equal(1, standardFramework!["knowledgeCount"]!.GetValue<int>());
                var standard = Assert.Single(standardFramework["knowledge"]!.AsArray());
                Assert.Equal("component-standards", standard!["id"]!.GetValue<string>());
                Assert.Equal("standard", standard["kind"]!.GetValue<string>());
                Assert.Contains("## Standards", standard["content"]!.GetValue<string>());

                var compact = await fixture.InvokeAsync(capability, """{"framework":"react","include_content":false}""");
                Assert.True(compact.Success, compact.Error);
                var compactKnowledge = compact.Output!["frameworks"]![0]!["knowledge"]!.AsArray();
                Assert.All(compactKnowledge, item => Assert.Null(item!["content"]));

                var query = await fixture.InvokeAsync(capability, """{"query":"reusable logic"}""");
                Assert.True(query.Success, query.Error);
                var queryReact = query.Output!["frameworks"]!.AsArray()
                    .Select(node => node!.AsObject())
                    .Single(framework => framework["id"]!.GetValue<string>() == "react");
                Assert.Equal(1, queryReact["knowledgeCount"]!.GetValue<int>());
                Assert.Equal("hook-guidelines", queryReact["knowledge"]![0]!["id"]!.GetValue<string>());

                var unknownKind = await fixture.InvokeAsync(capability, """{"kind":"not-a-kind"}""");
                Assert.False(unknownKind.Success);
                Assert.Equal("invalid_arguments", unknownKind.ErrorCode);

                var unknownFramework = await fixture.InvokeAsync(capability, """{"framework":"missing"}""");
                Assert.False(unknownFramework.Success);
                Assert.Equal("framework_not_found", unknownFramework.ErrorCode);
            }
            finally
            {
                FrameworkRuntime.Reset();
            }
        }

        /// <summary>Verifies project profile merges detected framework contributions and just-in-time skill guidance.</summary>
        [Fact]
        public async Task Project_profile_includes_framework_contributions_and_skill_loading_guidance()
        {
            using var fixture = new FrameworkFixture();
            fixture.Write("package.json", """
                {
                  "name": "profile-demo",
                  "dependencies": { "react": "^18.2.0" }
                }
                """);
            fixture.Write("src/App.tsx", "export function App() { return <div />; }\n");
            FrameworkRuntime.Reset();
            try
            {
                FrameworkRuntime.Register(new ReactFrameworkContributor());
                var provider = new CodeIntelligenceProjectProfileProvider();
                var profile = await provider.ProvideAsync(
                    new ProjectContextRequest { RootPath = fixture.RootPath, ProjectName = "profile-demo", Incremental = false },
                    new FrameworkPluginContext(fixture.RootPath),
                    CancellationToken.None);

                Assert.NotNull(profile);
                var ownership = profile!["ownership"]!;
                var skillLoading = ownership["skillLoading"]!.AsArray().Select(node => node!.GetValue<string>()).ToList();
                Assert.Contains(skillLoading, line => line.Contains("just-in-time", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(skillLoading, line => line.Contains("do not load", StringComparison.OrdinalIgnoreCase));
                var workflow = ownership["mandatoryWorkflow"]!.AsArray().Select(node => node!.GetValue<string>()).ToList();
                Assert.Contains(workflow, line => line.Contains("load only the skills you will actually use", StringComparison.OrdinalIgnoreCase));

                var languageStack = profile["languageStack"]!;
                Assert.Contains("react", languageStack["frameworks"]!.AsArray().Select(node => node!.GetValue<string>()));
                var contribution = Assert.Single(languageStack["frameworkContributions"]!.AsArray());
                Assert.Equal("react", contribution!["id"]!.GetValue<string>());
                Assert.Equal(2, contribution["knowledgeCount"]!.GetValue<int>());
                Assert.Equal(1, contribution["standardCount"]!.GetValue<int>());
                Assert.Contains("react-engineering", contribution["skills"]!.AsArray().Select(node => node!.GetValue<string>()));
                Assert.Contains("codeintelligence.react.component.create", contribution["capabilities"]!.AsArray().Select(node => node!.GetValue<string>()));
                Assert.Contains("react-engineering", languageStack["recommendedSkills"]!.AsArray().Select(node => node!.GetValue<string>()));
                Assert.Contains("typescript-engineering", languageStack["recommendedSkills"]!.AsArray().Select(node => node!.GetValue<string>()));
            }
            finally
            {
                FrameworkRuntime.Reset();
            }
        }

        private sealed class ReactFrameworkContributor : IFrameworkContributor
        {
            public FrameworkDescriptor Describe() => new()
            {
                Id = "react",
                Name = "React",
                Description = "Component-based UI library for JavaScript and TypeScript projects.",
                Ecosystem = "javascript",
                Languages = ["typescript", "javascript"],
                Tags = ["ui", "components", "hooks"],
                Version = "1.2.0",
                CategoryId = "software.react-engineering",
                CategoryName = "React Engineering",
                RecommendedSkills = ["typescript-engineering"],
                Examples = ["Create a typed React component", "Review React hooks and state boundaries"]
            };

            public FrameworkDetectionRules GetDetectionRules() => new()
            {
                Packages = ["react", "react-dom", "next"],
                Files = ["vite.config.ts"],
                FileExtensions = [".tsx", ".jsx"],
                ImportMarkers = ["from \"react\"", "from 'react'"]
            };

            public IReadOnlyList<FrameworkKnowledge> GetKnowledge() =>
            [
                new FrameworkKnowledge
                {
                    Id = "component-standards",
                    Kind = FrameworkKnowledgeKind.Standard,
                    Title = "React component standards",
                    Summary = "Use typed function components with pure render logic and explicit props.",
                    Content = "## Standards\n- Prefer function components and hooks over class components.\n- Do not mutate props or state directly.\n## Validation\n- Run type checks, component tests and a production build.",
                    Tags = ["components", "props", "hooks"],
                    References = [new FrameworkReference("React documentation", "https://react.dev/")]
                },
                new FrameworkKnowledge
                {
                    Id = "hook-guidelines",
                    Kind = FrameworkKnowledgeKind.Guideline,
                    Title = "Hook and state guidelines",
                    Summary = "Keep hooks top-level and derive state where possible.",
                    Content = "## Guidelines\n- Do not call hooks conditionally.\n- Extract reusable logic into custom hooks.\n## Validation\n- Test hook behaviour and dependency stability.",
                    Tags = ["hooks", "state"]
                }
            ];

            public IReadOnlyList<FrameworkCapability> GetCapabilities() =>
            [
                new FrameworkCapability(
                    new CapabilityDescriptor
                    {
                        Id = "codeintelligence.react.component.create",
                        Name = "Create React Component",
                        Description = "Creates a typed React function component file.",
                        Tags = ["react", "component", "code.generate"],
                        Categories = ["react"],
                        Inputs = ["project"],
                        Outputs = ["files"],
                        Permissions = [AioPermission.FileSystemRead, AioPermission.FileSystemWrite],
                        InputSchema = JsonNode.Parse(
                            """
                            {
                              "type": "object",
                              "properties": {
                                "name": { "type": "string" },
                                "path": { "type": "string" }
                              },
                              "required": ["name"],
                              "additionalProperties": false
                            }
                            """),
                        OutputSchema = JsonNode.Parse(
                            """
                            {
                              "type": "object",
                              "properties": {
                                "path": { "type": "string" },
                                "componentName": { "type": "string" }
                              }
                            }
                            """)
                    },
                    CreateComponentAsync)
            ];

            private static async Task<CapabilityResult> CreateComponentAsync(
                CapabilityInvocation invocation,
                CancellationToken cancellationToken)
            {
                string? name;
                string? requestedPath;
                try
                {
                    var arguments = invocation.Arguments;
                    name = arguments.TryGetProperty("name", out var nameValue) && nameValue.ValueKind == JsonValueKind.String
                        ? nameValue.GetString()?.Trim()
                        : null;
                    requestedPath = arguments.TryGetProperty("path", out var pathValue) && pathValue.ValueKind == JsonValueKind.String
                        ? pathValue.GetString()?.Trim()
                        : null;
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    return CapabilityResult.Fail("Arguments must be a JSON object.", "invalid_arguments");
                }

                if (string.IsNullOrWhiteSpace(name) ||
                    name.Length > 64 ||
                    !char.IsUpper(name[0]) ||
                    name.Any(character => !char.IsLetterOrDigit(character)))
                {
                    return CapabilityResult.Fail("Argument 'name' must be a PascalCase component name.", "invalid_arguments");
                }

                var relativePath = string.IsNullOrWhiteSpace(requestedPath)
                    ? $"src/components/{name}.tsx"
                    : requestedPath;
                string fullPath;
                try
                {
                    fullPath = invocation.Services.Project.ResolvePath(relativePath);
                }
                catch (UnauthorizedAccessException)
                {
                    return CapabilityResult.Fail("The component path must stay inside the project root.", "path_outside_project");
                }

                var source =
                    "export function " + name + "() {\n" +
                    "    return <button>" + name + "</button>;\n" +
                    "}\n";
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                await File.WriteAllTextAsync(fullPath, source, cancellationToken).ConfigureAwait(false);
                return CapabilityResult.Ok(new JsonObject
                {
                    ["path"] = relativePath.Replace('\\', '/'),
                    ["componentName"] = name
                });
            }
        }

        private sealed class MarkerFrameworkContributor : IFrameworkContributor
        {
            public FrameworkDescriptor Describe() => new()
            {
                Id = "marker-fw",
                Name = "Marker Framework",
                Description = "Test framework detected through import markers.",
                Ecosystem = "library",
                Tags = ["test"]
            };

            public FrameworkDetectionRules GetDetectionRules() => new()
            {
                ImportMarkers = ["from \"custom-lib\""]
            };

            public IReadOnlyList<FrameworkKnowledge> GetKnowledge() =>
            [
                new FrameworkKnowledge
                {
                    Id = "marker-guideline",
                    Kind = FrameworkKnowledgeKind.Guideline,
                    Title = "Marker guideline",
                    Summary = "Import marker framework helpers explicitly.",
                    Content = "## Guideline\n- Keep imports explicit.",
                    Tags = ["imports"]
                }
            ];
        }

        private sealed class ExplicitSkillFrameworkContributor : IFrameworkContributor
        {
            public FrameworkDescriptor Describe() => new()
            {
                Id = "custom-framework",
                Name = "Custom Framework",
                Description = "Framework with an explicit skill.",
                Ecosystem = "custom",
                CategoryName = "Custom Framework Engineering"
            };

            public IReadOnlyList<FrameworkKnowledge> GetKnowledge() =>
            [
                new FrameworkKnowledge { Id = "standard", Kind = FrameworkKnowledgeKind.Standard, Title = "Standard", Summary = "Summary", Content = "Content" }
            ];

            public IReadOnlyList<SkillDescriptor> GetSkills() =>
            [
                new SkillDescriptor
                {
                    Id = "custom-framework-expert",
                    Name = "Custom Framework Expert",
                    Description = "Load only when working with Custom Framework.",
                    Instructions = "# Custom Framework Expert\n\n## Guidance\n- Use the framework idioms.\n\n## Validation\n- Run tests.",
                    Categories = ["custom-framework"]
                }
            ];

            public IReadOnlyList<FrameworkCapability> GetCapabilities() =>
            [
                new FrameworkCapability(
                    new CapabilityDescriptor
                    {
                        Id = "codeintelligence.custom-framework.action",
                        Name = "Custom Action",
                        Description = "Runs a custom framework action.",
                        Tags = ["custom-framework"],
                        Categories = ["custom-framework"],
                        Inputs = ["project"],
                        Outputs = ["files"],
                        InputSchema = JsonNode.Parse("""{"type":"object"}""")
                    },
                    (_, _) => Task.FromResult(CapabilityResult.Ok(new JsonObject())))
            ];
        }

        private sealed class InvalidFrameworkContributor : IFrameworkContributor
        {
            public FrameworkDescriptor Describe() => new() { Id = "", Name = "Invalid" };
        }

        private sealed class MissingHandlerFrameworkContributor : IFrameworkContributor
        {
            public FrameworkDescriptor Describe() => new() { Id = "missing-handler", Name = "Missing Handler" };

            public IReadOnlyList<FrameworkCapability> GetCapabilities() =>
            [
                new FrameworkCapability(
                    new CapabilityDescriptor { Id = "codeintelligence.missing.handler", Name = "Missing Handler" },
                    null!)
            ];
        }

        private sealed class FrameworkFixture : IDisposable
        {
            private readonly string _root;

            public FrameworkFixture()
            {
                _root = Path.Combine(Path.GetTempPath(), "aio-framework-tests-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_root);
            }

            public string RootPath => _root;

            public void Write(string relativePath, string content)
            {
                var fullPath = Path.Combine(_root, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(fullPath, content);
            }

            public string Read(string relativePath) => File.ReadAllText(Path.Combine(_root, relativePath));

            public async Task<CapabilityResult> InvokeAsync(ICapability capability, string json)
            {
                using var document = JsonDocument.Parse(json);
                var services = new FrameworkPluginContext(_root);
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
                try
                {
                    Directory.Delete(_root, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }

        private sealed class FrameworkPluginContext : IPluginContext
        {
            public FrameworkPluginContext(string root)
            {
                Project = new FrameworkProjectContext(root);
            }

            public string PluginId => "aio.code-intelligence";
            public IPluginStorage Storage => null!;
            public IPluginLogger Logger => null!;
            public IProjectContext Project { get; }
            public JsonElement Configuration => default;
            public AIO.Sdk.Eventing.IEventBus Events => null!;
            public bool HasPermission(AioPermission permission) => true;
        }

        private sealed class FrameworkProjectContext : IProjectContext
        {
            public FrameworkProjectContext(string root)
            {
                RootPath = Path.GetFullPath(root);
                Name = "framework-tests";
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
