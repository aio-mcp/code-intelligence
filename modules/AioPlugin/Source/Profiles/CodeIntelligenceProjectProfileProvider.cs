using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using AIO.Sdk;
using AIO.Sdk.Context;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Frameworks;
using AioMcp.Plugins.CodeIntelligence.Plugins;
using AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks;

namespace AioMcp.Plugins.CodeIntelligence.Profiles
{
    /// <summary>
    /// Contributes the CodeIntelligence ownership contract and an authoritative language/technology
    /// stack profile to project context. The profile goes beyond file extensions: it combines
    /// handled source languages with frameworks, runtime/SDK versions, build systems and conventions
    /// discovered from project files so AIO-MCP can enforce coding-workflow gates.
    /// </summary>
    public sealed class CodeIntelligenceProjectProfileProvider : IContextProvider
    {
        /// <summary>The stable context-provider identifier.</summary>
        public const string ProviderId = "codeintelligence.project.profile";

        private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".idea", ".vs", ".vscode", "bin", "obj", "node_modules", "packages", "dist", "build",
            "target", "coverage", "__pycache__", ".venv", "venv", "env", ".tox", ".nox", ".pytest_cache",
            ".ruff_cache", ".mypy_cache", ".next", ".nuxt", ".turbo", "artifacts"
        };

        private static readonly (string Package, string Label)[] FrameworkDetectors =
        [
            ("react", "react"), ("react-dom", "react"), ("next", "next"), ("vue", "vue"),
            ("@angular/core", "angular"), ("svelte", "svelte"), ("express", "express"), ("fastify", "fastify"),
            ("@nestjs/core", "nestjs"), ("typescript", "typescript"), ("vite", "vite"), ("webpack", "webpack"),
            ("django", "django"), ("flask", "flask"), ("fastapi", "fastapi"), ("pydantic", "pydantic"),
            ("sqlalchemy", "sqlalchemy"), ("pytest", "pytest"), ("numpy", "numpy"), ("pandas", "pandas"),
            ("torch", "pytorch"), ("tensorflow", "tensorflow"), ("xunit", "xunit"), ("nunit", "nunit"),
            ("mstest.testframework", "mstest"), ("microsoft.net.test.sdk", "dotnet-test"),
            ("microsoft.aspnetcore.app", "aspnetcore"), ("microsoft.entityframeworkcore", "entityframeworkcore")
        ];

        /// <summary>Describes the CodeIntelligence project profile context provider.</summary>
        public ContextProviderDescriptor Describe() => new()
        {
            Id = ProviderId,
            Name = "Code Intelligence Project Profile",
            Description =
                "Contributes CodeIntelligence coding ownership guidance plus detected language/technology stack: primary/secondary languages, " +
                "handled file extensions, frameworks, runtime/SDK versions, build systems, project files and conventions.",
            Categories = ["codeintelligence"],
            Permissions = [AioPermission.FileSystemRead]
        };

        /// <summary>Builds the ownership and language-stack profile for the current project.</summary>
        public async Task<JsonNode?> ProvideAsync(
            ProjectContextRequest request,
            IPluginContext services,
            CancellationToken cancellationToken)
        {
            LanguagePluginLoader.EnsureLoaded(services.Logger);
            var rootPath = Path.GetFullPath(request.RootPath);
            var languages = new Dictionary<string, LanguageCount>(StringComparer.OrdinalIgnoreCase);
            var frameworks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var runtimeAndSdk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var buildSystems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var projectFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var configFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var testDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sourceFileCount = 0;

            if (Directory.Exists(rootPath))
            {
                var stack = new Stack<string>();
                stack.Push(rootPath);
                var inspected = 0;
                while (stack.Count > 0 && inspected < 4000)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var directory = stack.Pop();
                    IEnumerable<string> entries;
                    try
                    {
                        entries = Directory.EnumerateFileSystemEntries(directory)
                            .OrderBy(entry => entry, StringComparer.OrdinalIgnoreCase)
                            .ToList();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        continue;
                    }

                    foreach (var entry in entries)
                    {
                        if (inspected >= 4000)
                        {
                            break;
                        }

                        if (Directory.Exists(entry))
                        {
                            var name = Path.GetFileName(entry);
                            if (!IgnoredDirectories.Contains(name))
                            {
                                if (name is "test" or "tests" or "__tests__" or "spec" or "specs")
                                {
                                    testDirectories.Add(Path.GetRelativePath(rootPath, entry).Replace('\\', '/'));
                                }

                                stack.Push(entry);
                            }

                            continue;
                        }

                        inspected++;
                        var relative = Path.GetRelativePath(rootPath, entry).Replace('\\', '/');
                        cancellationToken.ThrowIfCancellationRequested();
                        if (FileExtensionRuntime.FindHandler(relative) is not null)
                        {
                            sourceFileCount++;
                            var languageId = FileExtensionRuntime.GetLanguageId(relative);
                            if (!languages.TryGetValue(languageId, out var count))
                            {
                                count = new LanguageCount();
                                languages[languageId] = count;
                            }

                            count.FileCount++;
                            var extension = Path.GetExtension(relative).ToLowerInvariant();
                            if (extension.Length > 0)
                            {
                                count.Extensions.Add(extension);
                            }
                        }

                        InspectProjectFile(
                            entry,
                            relative,
                            frameworks,
                            runtimeAndSdk,
                            buildSystems,
                            projectFiles,
                            configFiles,
                            cancellationToken);
                    }
                }
            }

            var detectedFrameworks = FrameworkRuntime.Detect(rootPath);
            var frameworkContributions = new JsonArray();
            var recommendedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in detectedFrameworks)
            {
                frameworks.Add(entry.Descriptor.Id);
                var skillIds = entry.Skills.Select(skill => skill.Id).ToList();
                var capabilityIds = entry.Capabilities
                    .Select(capability => capability.Descriptor?.Id)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => id!)
                    .ToList();
                foreach (var skill in skillIds.Concat(entry.Descriptor.RecommendedSkills ?? []))
                {
                    if (!string.IsNullOrWhiteSpace(skill))
                    {
                        recommendedSkills.Add(skill);
                    }
                }

                frameworkContributions.Add(new JsonObject
                {
                    ["id"] = entry.Descriptor.Id,
                    ["name"] = entry.Descriptor.Name,
                    ["description"] = entry.Descriptor.Description,
                    ["ecosystem"] = entry.Descriptor.Ecosystem,
                    ["languages"] = ToArray(entry.Descriptor.Languages ?? []),
                    ["skills"] = ToArray(skillIds),
                    ["capabilities"] = ToArray(capabilityIds),
                    ["recommendedSkills"] = ToArray((entry.Descriptor.RecommendedSkills ?? []).Concat(skillIds)),
                    ["knowledgeCount"] = entry.Knowledge.Count,
                    ["standardCount"] = entry.Knowledge.Count(item => item.Kind == FrameworkKnowledgeKind.Standard)
                });
            }

            var languageArray = new JsonArray();
            foreach (var (id, count) in languages
                         .OrderByDescending(pair => pair.Value.FileCount)
                         .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                languageArray.Add(new JsonObject
                {
                    ["id"] = id,
                    ["name"] = id,
                    ["fileCount"] = count.FileCount,
                    ["extensions"] = ToArray(count.Extensions)
                });
            }

            var secondary = languages
                .OrderByDescending(pair => pair.Value.FileCount)
                .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Skip(1)
                .Select(pair => pair.Key)
                .ToList();
            var primary = languages
                .OrderByDescending(pair => pair.Value.FileCount)
                .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => pair.Key)
                .FirstOrDefault();

            var profile = new JsonObject
            {
                ["ownership"] = new JsonObject
                {
                    ["owner"] = "aio.code-intelligence",
                    ["role"] = "authoritative coding interface",
                    ["mandatoryForCodingTasks"] = true,
                    ["lifecycleCoordinator"] = "AIO-MCP",
                    ["owns"] = new JsonArray(
                        "language and technology stack identification",
                        "symbol discovery and targeted source retrieval",
                        "reference and call-context analysis",
                        "diagnostics interpretation and project metadata inspection",
                        "targeted code modifications"),
                    ["toolSelection"] = new JsonArray(
                        "Prefer CodeIntelligence capabilities over generic grep/sed/awk/cat/full-file reads for source inspection.",
                        "Prefer codeintelligence.code.edit over generic text manipulation for source changes.",
                        "Use generic tools only for builds/tests/scripts or after confirming no AIO-MCP capability exists; report material limitations."),
                    ["mandatoryWorkflow"] = new JsonArray(
                        "Use prepare_task/get_project_context to establish the actual technology stack.",
                        "Search for relevant skills when the current stage or task needs specialist guidance, and load only the skills you will actually use at that stage; do not preload every matching skill.",
                        "Respect AIO-MCP stage gates and record check_in evidence."),
                    ["skillLoading"] = new JsonArray(
                        "Load skills just-in-time at the stage where they are needed; do not load skills for later stages or unrelated frameworks.",
                        "Use search_skills with the current task, language or framework, then load only the focused skill(s) you will use.",
                        "When a framework is detected, load its framework skill only when working on that framework's code, standards or capabilities.")
                },
                ["languageStack"] = new JsonObject
                {
                    ["primaryLanguage"] = primary,
                    ["secondaryLanguages"] = ToArray(secondary),
                    ["languages"] = languageArray,
                    ["sourceFileCount"] = sourceFileCount,
                    ["registeredFilePatterns"] = ToArray(FileExtensionRuntime.GetSupportedPatterns()),
                    ["frameworks"] = ToArray(frameworks),
                    ["frameworkContributions"] = frameworkContributions,
                    ["recommendedSkills"] = ToArray(recommendedSkills),
                    ["runtimeAndSdk"] = ToArray(runtimeAndSdk),
                    ["buildSystems"] = ToArray(buildSystems),
                    ["projectFiles"] = ToArray(projectFiles),
                    ["conventions"] = new JsonObject
                    {
                        ["configurationFiles"] = ToArray(configFiles),
                        ["testDirectories"] = ToArray(testDirectories),
                        ["editorConfigPresent"] = configFiles.Contains(".editorconfig")
                    }
                }
            };

            await Task.CompletedTask;
            return profile;
        }

        private static void InspectProjectFile(
            string fullPath,
            string relativePath,
            HashSet<string> frameworks,
            HashSet<string> runtimeAndSdk,
            HashSet<string> buildSystems,
            HashSet<string> projectFiles,
            HashSet<string> configFiles,
            CancellationToken cancellationToken)
        {
            var fileName = Path.GetFileName(relativePath);
            var name = fileName.ToLowerInvariant();
            var extension = Path.GetExtension(relativePath).ToLowerInvariant();
            if (extension is ".csproj" or ".fsproj" or ".vbproj" or ".sln" or ".slnx" or ".props" or ".targets")
            {
                buildSystems.Add("dotnet");
                frameworks.Add(".NET");
                projectFiles.Add(relativePath);
                if (extension is ".csproj" or ".fsproj" or ".vbproj")
                {
                    TryReadProjectXml(fullPath, frameworks, runtimeAndSdk, cancellationToken);
                }

                return;
            }

            switch (name)
            {
                case "package.json":
                    buildSystems.Add("node");
                    projectFiles.Add(relativePath);
                    TryReadPackageJson(fullPath, frameworks, runtimeAndSdk, buildSystems, configFiles);
                    break;
                case "tsconfig.json":
                    runtimeAndSdk.Add("typescript");
                    configFiles.Add(relativePath);
                    break;
                case "global.json":
                    runtimeAndSdk.Add(".NET SDK pinned by global.json");
                    configFiles.Add(relativePath);
                    break;
                case "pyproject.toml":
                case "requirements.txt":
                case "setup.py":
                case "setup.cfg":
                case "pipfile":
                    buildSystems.Add("python");
                    frameworks.Add("Python");
                    projectFiles.Add(relativePath);
                    TryReadPythonConfig(fullPath, frameworks, runtimeAndSdk, buildSystems, configFiles);
                    break;
                case "go.mod":
                    buildSystems.Add("go-modules");
                    frameworks.Add("Go");
                    projectFiles.Add(relativePath);
                    break;
                case "cargo.toml":
                    buildSystems.Add("cargo");
                    frameworks.Add("Rust");
                    projectFiles.Add(relativePath);
                    break;
                case ".editorconfig":
                case "eslint.config.js":
                case "eslint.config.mjs":
                case ".eslintrc":
                case ".prettierrc":
                    configFiles.Add(relativePath);
                    break;
                case "pytest.ini":
                case "tox.ini":
                case "ruff.toml":
                case ".ruff.toml":
                case "mypy.ini":
                case "pyrightconfig.json":
                case ".flake8":
                    configFiles.Add(relativePath);
                    break;
            }
        }

        private static void TryReadProjectXml(
            string path,
            HashSet<string> frameworks,
            HashSet<string> runtimeAndSdk,
            CancellationToken cancellationToken)
        {
            try
            {
                if (new FileInfo(path).Length > 256 * 1024)
                {
                    return;
                }

                var document = XDocument.Load(path);
                foreach (var element in document.Descendants())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var name = element.Name.LocalName;
                    var value = element.Value.Trim();
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }

                    if (name is "TargetFramework" or "TargetFrameworks" or "LangVersion" or "Nullable" or "OutputType")
                    {
                        runtimeAndSdk.Add($"{name}={value}");
                    }
                    else if (name is "PackageReference" or "FrameworkReference")
                    {
                        var include = element.Attribute("Include")?.Value ?? element.Attribute("Update")?.Value;
                        if (!string.IsNullOrWhiteSpace(include) &&
                            FrameworkDetectors.FirstOrDefault(detector => detector.Package.Equals(include, StringComparison.OrdinalIgnoreCase)) is { Label: not null } match)
                        {
                            frameworks.Add(match.Label);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
            }
        }

        private static void TryReadPackageJson(
            string path,
            HashSet<string> frameworks,
            HashSet<string> runtimeAndSdk,
            HashSet<string> buildSystems,
            HashSet<string> configFiles)
        {
            try
            {
                if (new FileInfo(path).Length > 256 * 1024)
                {
                    return;
                }

                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var root = document.RootElement;
                if (root.TryGetProperty("packageManager", out var manager) && manager.ValueKind == JsonValueKind.String)
                {
                    buildSystems.Add(manager.GetString() ?? "node");
                }

                if (root.TryGetProperty("engines", out var engines) && engines.ValueKind == JsonValueKind.Object &&
                    engines.TryGetProperty("node", out var node) && node.ValueKind == JsonValueKind.String)
                {
                    runtimeAndSdk.Add($"Node.js {node.GetString()}");
                }

                foreach (var field in new[] { "dependencies", "devDependencies", "peerDependencies" })
                {
                    if (root.TryGetProperty(field, out var deps) && deps.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var dependency in deps.EnumerateObject())
                        {
                            var detector = FrameworkDetectors.FirstOrDefault(item =>
                                item.Package.Equals(dependency.Name, StringComparison.OrdinalIgnoreCase));
                            if (!string.IsNullOrWhiteSpace(detector.Label))
                            {
                                frameworks.Add(detector.Label);
                            }
                        }
                    }
                }

                if (root.TryGetProperty("scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Object)
                {
                    if (scripts.TryGetProperty("test", out _))
                    {
                        configFiles.Add("package.json#scripts.test");
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
            }
        }

        private static void TryReadPythonConfig(
            string path,
            HashSet<string> frameworks,
            HashSet<string> runtimeAndSdk,
            HashSet<string> buildSystems,
            HashSet<string> configFiles)
        {
            try
            {
                if (new FileInfo(path).Length > 256 * 1024)
                {
                    return;
                }

                var text = File.ReadAllText(path);
                if (Directory.Exists(Path.GetDirectoryName(path)) &&
                    File.Exists(Path.Combine(Path.GetDirectoryName(path)!, ".python-version")))
                {
                    var version = File.ReadLines(Path.Combine(Path.GetDirectoryName(path)!, ".python-version")).FirstOrDefault()?.Trim();
                    if (!string.IsNullOrWhiteSpace(version))
                    {
                        runtimeAndSdk.Add($".python-version={version}");
                    }
                }

                foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("requires-python", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("python_requires", StringComparison.OrdinalIgnoreCase))
                    {
                        runtimeAndSdk.Add(trimmed);
                    }
                    else if (trimmed.StartsWith("build-backend", StringComparison.OrdinalIgnoreCase))
                    {
                        buildSystems.Add(trimmed);
                    }
                }

                var lower = text.ToLowerInvariant();
                foreach (var (package, label) in FrameworkDetectors)
                {
                    if (lower.Contains(package, StringComparison.Ordinal))
                    {
                        frameworks.Add(label);
                    }
                }

                if (File.Exists(path) && Path.GetFileName(path).Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase))
                {
                    configFiles.Add(Path.GetFileName(path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        private static JsonArray ToArray(IEnumerable<string> values) =>
            new(values
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.Ordinal)
                .Select(value => (JsonNode?)value)
                .ToArray());

        private sealed class LanguageCount
        {
            internal int FileCount { get; set; }
            internal HashSet<string> Extensions { get; } = new(StringComparer.OrdinalIgnoreCase);
        }
    }
}
