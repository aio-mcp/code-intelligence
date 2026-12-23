using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AIO.Sdk.Skills;
using AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks;
using AioMcp.Plugins.CodeIntelligence.Symbols;

namespace AioMcp.Plugins.CodeIntelligence.Frameworks
{
    /// <summary>
    /// Registry and detection engine for framework contributors discovered from loaded and local
    /// plugin assemblies. Framework contributors declare detection rules, knowledge and standards,
    /// skills and capabilities; Code Intelligence merges detected frameworks into project profiles
    /// and exposes knowledge through <c>codeintelligence.framework.knowledge</c>.
    /// </summary>
    internal static class FrameworkRuntime
    {
        private static readonly object Gate = new();
        private static readonly List<FrameworkEntry> Entries = [];

        internal sealed record FrameworkEntry(
            FrameworkDescriptor Descriptor,
            FrameworkDetectionRules Detection,
            IReadOnlyList<FrameworkKnowledge> Knowledge,
            IReadOnlyList<SkillDescriptor> Skills,
            IReadOnlyList<FrameworkCapability> Capabilities);

        /// <summary>Registers a framework contributor snapshot. Duplicate framework ids are ignored.</summary>
        internal static bool Register(IFrameworkContributor contributor)
        {
            ArgumentNullException.ThrowIfNull(contributor);
            var descriptor = contributor.Describe()
                ?? throw new ArgumentException("Framework contributor returned no descriptor.", nameof(contributor));
            if (string.IsNullOrWhiteSpace(descriptor.Id) || string.IsNullOrWhiteSpace(descriptor.Name))
            {
                throw new ArgumentException("Framework contributor descriptor requires Id and Name.", nameof(contributor));
            }

            var detection = contributor.GetDetectionRules() ?? FrameworkDetectionRules.Empty;
            var knowledge = contributor.GetKnowledge() ?? [];
            var skills = contributor.GetSkills() ?? [];
            var capabilities = contributor.GetCapabilities() ?? [];
            if (skills.Count == 0 && knowledge.Count > 0)
            {
                skills = [FrameworkKnowledgeSkillBuilder.Build(descriptor, knowledge, capabilities)];
            }

            var entry = new FrameworkEntry(descriptor, detection, knowledge, skills, capabilities);

            lock (Gate)
            {
                if (Entries.Any(existing => string.Equals(existing.Descriptor.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    return false;
                }

                Entries.Add(entry);
                return true;
            }
        }

        /// <summary>Gets a snapshot of registered framework contributors.</summary>
        internal static IReadOnlyList<FrameworkEntry> GetEntries()
        {
            lock (Gate)
            {
                return Entries.ToList();
            }
        }

        /// <summary>Gets framework contributors detected in a project directory.</summary>
        internal static IReadOnlyList<FrameworkEntry> Detect(string rootPath)
        {
            var entries = GetEntries();
            if (entries.Count == 0 || string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            {
                return [];
            }

            var signals = ProjectSignalScanner.Scan(rootPath);
            return entries.Where(entry => IsDetected(entry.Detection, signals)).ToList();
        }

        /// <summary>Clears all registered framework contributors. Intended for isolated tests.</summary>
        internal static void Reset()
        {
            lock (Gate)
            {
                Entries.Clear();
            }
        }

        private static bool IsDetected(FrameworkDetectionRules? rules, ProjectSignals signals)
        {
            if (rules is null)
            {
                return false;
            }

            if (rules.Packages is { Count: > 0 } packages &&
                packages.Any(package => signals.Packages.Contains(NormalizePackage(package))))
            {
                return true;
            }

            if (rules.Files is { Count: > 0 } files)
            {
                foreach (var rawPattern in files)
                {
                    if (string.IsNullOrWhiteSpace(rawPattern))
                    {
                        continue;
                    }

                    var pattern = rawPattern.Trim().Replace('\\', '/').ToLowerInvariant();
                    if (pattern.Contains('/'))
                    {
                        if (signals.RelativeFiles.Any(relative => SymbolService.WildcardMatch(pattern, relative)))
                        {
                            return true;
                        }
                    }
                    else if (signals.FileNames.Any(fileName => SymbolService.WildcardMatch(pattern, fileName)))
                    {
                        return true;
                    }
                }
            }

            if (rules.FileExtensions is { Count: > 0 } extensions)
            {
                foreach (var rawExtension in extensions)
                {
                    if (string.IsNullOrWhiteSpace(rawExtension))
                    {
                        continue;
                    }

                    var extension = rawExtension.Trim().ToLowerInvariant();
                    if (!extension.StartsWith('.'))
                    {
                        extension = "." + extension;
                    }

                    if (signals.Extensions.Contains(extension))
                    {
                        return true;
                    }
                }
            }

            if (rules.ImportMarkers is { Count: > 0 } markers)
            {
                foreach (var sourceFile in signals.SourceFiles)
                {
                    var text = signals.TryReadSource(sourceFile);
                    if (text is null)
                    {
                        continue;
                    }

                    foreach (var marker in markers)
                    {
                        if (!string.IsNullOrEmpty(marker) && text.Contains(marker, StringComparison.Ordinal))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        internal static string NormalizePackage(string value) =>
            value.Trim().Trim('"', '\'').ToLowerInvariant().Replace('_', '-');
    }

    /// <summary>Manifest signals collected once per project for framework detection.</summary>
    internal sealed class ProjectSignals
    {
        private const long MaxSourceFileBytes = 256 * 1024;
        private long _sourceBytesRead;

        internal HashSet<string> Packages { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> FileNames { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> RelativeFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> Extensions { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal List<string> SourceFiles { get; } = [];

        internal void AddPackage(string? package)
        {
            if (string.IsNullOrWhiteSpace(package))
            {
                return;
            }

            var normalized = FrameworkRuntime.NormalizePackage(package);
            if (normalized.Length > 0)
            {
                Packages.Add(normalized);
            }
        }

        internal string? TryReadSource(string path)
        {
            if (_sourceBytesRead > 4 * 1024 * 1024)
            {
                return null;
            }

            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > MaxSourceFileBytes)
                {
                    return null;
                }

                var text = File.ReadAllText(path);
                _sourceBytesRead += Math.Min(info.Length, MaxSourceFileBytes);
                return text;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>Lightweight manifest and file scanner feeding framework detection rules.</summary>
    internal static class ProjectSignalScanner
    {
        private const int MaxScannedEntries = 4000;
        private const int MaxSourceFiles = 300;

        private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".idea", ".vs", ".vscode", "bin", "obj", "node_modules", "packages", "dist", "build",
            "out", "coverage", "target", "vendor", "artifacts", ".next", ".nuxt", ".turbo", ".cache",
            "__pycache__", ".venv", "venv", "env", ".tox", ".nox", ".pytest_cache", ".ruff_cache", ".mypy_cache"
        };

        private static readonly HashSet<string> SourceExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".vue", ".svelte",
            ".cs", ".fs", ".vb", ".py", ".java", ".kt", ".kts", ".go", ".rs",
            ".rb", ".php", ".swift", ".dart", ".scala", ".ex", ".exs"
        };

        private static readonly Regex RequirementName = new(
            @"^\s*([A-Za-z0-9][A-Za-z0-9._-]*)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex TomlQuotedRequirement = new(
            @"""([A-Za-z0-9][A-Za-z0-9._-]*)(?:\[[^\]]*\])?(?:[<>=!~;@\s]|$)""",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex TomlQuotedRequirementSingle = new(
            @"'([A-Za-z0-9][A-Za-z0-9._-]*)(?:\[[^\]]*\])?(?:[<>=!~;@\s]|$)'",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex TomlKey = new(
            @"^\s*""?([A-Za-z0-9@][A-Za-z0-9._/@-]*)""?\s*=",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex GoRequire = new(
            @"(?m)^\s*(?:require\s+)?([A-Za-z0-9][^\s]*\.[^\s]*)\s+v\d",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex GradleCoordinate = new(
            @"(?:implementation|api|compileOnly|runtimeOnly|testImplementation|annotationProcessor|kapt|classpath)\s*[\(\s]*[""']([^""']+)[""']",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal static ProjectSignals Scan(string rootPath)
        {
            var signals = new ProjectSignals();
            var fullRoot = Path.GetFullPath(rootPath);
            var stack = new Stack<string>();
            stack.Push(fullRoot);
            var inspected = 0;
            while (stack.Count > 0 && inspected < MaxScannedEntries)
            {
                var directory = stack.Pop();
                List<string> entries;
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
                    if (inspected >= MaxScannedEntries)
                    {
                        break;
                    }

                    var name = Path.GetFileName(entry);
                    if (Directory.Exists(entry))
                    {
                        if (!IgnoredDirectories.Contains(name))
                        {
                            stack.Push(entry);
                        }

                        continue;
                    }

                    inspected++;
                    var relative = Path.GetRelativePath(fullRoot, entry).Replace('\\', '/');
                    var extension = Path.GetExtension(relative).ToLowerInvariant();
                    signals.FileNames.Add(name.ToLowerInvariant());
                    signals.RelativeFiles.Add(relative.ToLowerInvariant());
                    if (extension.Length > 0)
                    {
                        signals.Extensions.Add(extension);
                    }

                    if (SourceExtensions.Contains(extension) &&
                        signals.SourceFiles.Count < MaxSourceFiles &&
                        SafeLength(entry) <= 256 * 1024)
                    {
                        signals.SourceFiles.Add(entry);
                    }

                    try
                    {
                        InspectManifest(entry, name, extension, signals);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or XmlException or InvalidOperationException)
                    {
                    }
                }
            }

            return signals;
        }

        private static long SafeLength(string path)
        {
            try
            {
                return new FileInfo(path).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return long.MaxValue;
            }
        }

        private static void InspectManifest(string path, string name, string extension, ProjectSignals signals)
        {
            if (name.Equals("package.json", StringComparison.OrdinalIgnoreCase))
            {
                ReadPackageJson(path, signals);
                return;
            }

            if (extension is ".csproj" or ".fsproj" or ".vbproj" ||
                name.Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Directory.Build.targets", StringComparison.OrdinalIgnoreCase))
            {
                ReadXmlPackages(path, signals);
                return;
            }

            if (name.Equals("pom.xml", StringComparison.OrdinalIgnoreCase))
            {
                ReadPom(path, signals);
                return;
            }

            if (name.StartsWith("requirements", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var line in SafeReadLines(path))
                {
                    var trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith('-'))
                    {
                        continue;
                    }

                    var match = RequirementName.Match(trimmed);
                    if (match.Success)
                    {
                        signals.AddPackage(match.Groups[1].Value);
                    }
                }

                return;
            }

            if (name.Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase))
            {
                ReadPyproject(path, signals);
                return;
            }

            if (name.Equals("Pipfile", StringComparison.OrdinalIgnoreCase))
            {
                ReadPipfile(path, signals);
                return;
            }

            if (name.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase))
            {
                ReadCargoToml(path, signals);
                return;
            }

            if (name.Equals("go.mod", StringComparison.OrdinalIgnoreCase))
            {
                ReadGoMod(path, signals);
                return;
            }

            if (name.Equals("build.gradle", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("build.gradle.kts", StringComparison.OrdinalIgnoreCase))
            {
                ReadGradle(path, signals);
            }
        }

        private static void ReadPackageJson(string path, ProjectSignals signals)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var field in new[] { "dependencies", "devDependencies", "peerDependencies", "optionalDependencies" })
            {
                if (!document.RootElement.TryGetProperty(field, out var dependencies) ||
                    dependencies.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var dependency in dependencies.EnumerateObject())
                {
                    signals.AddPackage(dependency.Name);
                }
            }
        }

        private static void ReadXmlPackages(string path, ProjectSignals signals)
        {
            if (SafeLength(path) > 512 * 1024)
            {
                return;
            }

            var document = XDocument.Load(path);
            foreach (var element in document.Descendants())
            {
                var localName = element.Name.LocalName;
                if (localName is "PackageReference" or "FrameworkReference" or "GlobalPackageReference")
                {
                    var include = element.Attribute("Include")?.Value ?? element.Attribute("Update")?.Value;
                    signals.AddPackage(include);
                }
            }
        }

        private static void ReadPom(string path, ProjectSignals signals)
        {
            if (SafeLength(path) > 512 * 1024)
            {
                return;
            }

            var document = XDocument.Load(path);
            foreach (var element in document.Descendants())
            {
                if (element.Name.LocalName is "artifactId" or "groupId")
                {
                    signals.AddPackage(element.Value);
                }
            }
        }

        private static void ReadPyproject(string path, ProjectSignals signals)
        {
            var section = string.Empty;
            foreach (var rawLine in SafeReadLines(path))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    section = line.Trim('[', ']').Trim().ToLowerInvariant();
                    continue;
                }

                var dependencySection = section.Contains("dependencies", StringComparison.Ordinal) ||
                                        section.Contains("dependency-groups", StringComparison.Ordinal) ||
                                        section.Contains("optional-dependencies", StringComparison.Ordinal) ||
                                        section == "packages" ||
                                        section == "dev-packages";
                if (!dependencySection)
                {
                    continue;
                }

                foreach (Match match in TomlQuotedRequirement.Matches(line))
                {
                    signals.AddPackage(match.Groups[1].Value);
                }

                foreach (Match match in TomlQuotedRequirementSingle.Matches(line))
                {
                    signals.AddPackage(match.Groups[1].Value);
                }

                var keyMatch = TomlKey.Match(line);
                if (keyMatch.Success)
                {
                    signals.AddPackage(keyMatch.Groups[1].Value);
                }
            }
        }

        private static void ReadPipfile(string path, ProjectSignals signals)
        {
            var inPackages = false;
            foreach (var rawLine in SafeReadLines(path))
            {
                var line = rawLine.Trim();
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    var section = line.Trim('[', ']').Trim();
                    inPackages = section.Equals("packages", StringComparison.OrdinalIgnoreCase) ||
                                 section.Equals("dev-packages", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inPackages)
                {
                    continue;
                }

                var keyMatch = TomlKey.Match(line);
                if (keyMatch.Success)
                {
                    signals.AddPackage(keyMatch.Groups[1].Value);
                }
            }
        }

        private static void ReadCargoToml(string path, ProjectSignals signals)
        {
            var dependencySection = false;
            foreach (var rawLine in SafeReadLines(path))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    var section = line.Trim('[', ']').Trim().ToLowerInvariant();
                    dependencySection = section.EndsWith("dependencies", StringComparison.Ordinal) ||
                                        section.Contains("dependencies.", StringComparison.Ordinal);
                    if (dependencySection && section.Contains("dependencies.", StringComparison.Ordinal))
                    {
                        var nested = section[(section.IndexOf("dependencies.", StringComparison.Ordinal) + "dependencies.".Length)..];
                        signals.AddPackage(nested.Split('.')[0]);
                    }

                    continue;
                }

                if (!dependencySection)
                {
                    continue;
                }

                var keyMatch = TomlKey.Match(line);
                if (keyMatch.Success)
                {
                    signals.AddPackage(keyMatch.Groups[1].Value);
                }
            }
        }

        private static void ReadGoMod(string path, ProjectSignals signals)
        {
            var text = SafeReadAllText(path);
            if (text is null)
            {
                return;
            }

            foreach (Match match in GoRequire.Matches(text))
            {
                signals.AddPackage(match.Groups[1].Value);
            }
        }

        private static void ReadGradle(string path, ProjectSignals signals)
        {
            var text = SafeReadAllText(path);
            if (text is null)
            {
                return;
            }

            foreach (Match match in GradleCoordinate.Matches(text))
            {
                var coordinate = match.Groups[1].Value;
                if (coordinate.Contains(':'))
                {
                    var parts = coordinate.Split(':');
                    if (parts.Length >= 2)
                    {
                        signals.AddPackage(parts[0] + ":" + parts[1]);
                        signals.AddPackage(parts[1]);
                    }
                }
                else
                {
                    signals.AddPackage(coordinate);
                }
            }
        }

        private static IEnumerable<string> SafeReadLines(string path)
        {
            try
            {
                return File.ReadLines(path).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }

        private static string? SafeReadAllText(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists && info.Length <= 512 * 1024 ? File.ReadAllText(path) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
