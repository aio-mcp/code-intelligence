using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using AIO.Sdk;
using AioMcp.Plugins.CodeIntelligence.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Files;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Events;
using AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks;
using AioMcp.Plugins.CodeIntelligence.Syntax;
using AioMcp.Plugins.CodeIntelligence.Frameworks;

namespace AioMcp.Plugins.CodeIntelligence.Plugins
{
    /// <summary>
    /// Discovers and registers language plugins that implement the Code Intelligence SDK contracts.
    /// </summary>
    /// <remarks>
    /// Language plugins can be supplied in three ways: as already loaded assemblies (for example
    /// installed AIO plugins), via the <c>CODE_INTELLIGENCE_LOCAL_PLUGINS</c> environment variable, or
    /// through plugin configuration (<c>localPlugins</c> / <c>languagePlugins</c> strings or arrays).
    /// Local paths may point to a compiled DLL, a build-output directory, or a project directory
    /// containing a <c>bin</c> output folder, allowing development without publishing NuGet packages.
    /// </remarks>
    internal static class LanguagePluginLoader
    {
        private const string EnvironmentVariable = "CODE_INTELLIGENCE_LOCAL_PLUGINS";

        private static readonly object Gate = new();
        private static readonly HashSet<string> ProcessedPaths = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> ScannedAssemblies = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<Type> RegisteredTypes = [];
        private static readonly HashSet<string> ProbeDirectories = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> ConfiguredPaths = [];
        private static readonly List<object> Instances = [];
        private static readonly HashSet<ICodeIntelligenceEventContributor> RegisteredEventContributors = [];
        private static ICodeIntelligenceEvents? s_events;
        private static string s_projectRoot = "";
        private static bool s_resolverInstalled;

        /// <summary>
        /// Sets the Code Intelligence event surface passed to language plugin event contributors.
        /// </summary>
        /// <param name="events">The event bridge supplied by the core plugin, or null to clear it.</param>
        internal static void SetEvents(ICodeIntelligenceEvents? events)
        {
            List<ICodeIntelligenceEventContributor> existing;
            lock (Gate)
            {
                if (ReferenceEquals(s_events, events))
                {
                    return;
                }

                s_events = events;
                RegisteredEventContributors.Clear();
                existing = Instances.OfType<ICodeIntelligenceEventContributor>().ToList();
            }

            if (events is null)
            {
                return;
            }

            foreach (var contributor in existing)
            {
                RegisterEvents(contributor, events, null);
            }
        }

        /// <summary>Sets configured local language plugin paths.</summary>
        /// <param name="paths">Absolute or project-relative plugin/project/output paths.</param>
        /// <param name="projectRoot">The project root used to resolve relative paths.</param>
        internal static void Configure(IEnumerable<string> paths, string projectRoot)
        {
            lock (Gate)
            {
                ConfiguredPaths.Clear();
                foreach (var path in paths)
                {
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        ConfiguredPaths.Add(path.Trim());
                    }
                }

                s_projectRoot = projectRoot;
                ProcessedPaths.Clear();
            }
        }

        /// <summary>
        /// Loads configured and environment-provided local language plugins and scans loaded
        /// assemblies for contract implementations.
        /// </summary>
        /// <param name="logger">Optional plugin logger for load warnings.</param>
        internal static void EnsureLoaded(IPluginLogger? logger = null)
        {
            var paths = new List<string>();
            string projectRoot;
            lock (Gate)
            {
                paths.AddRange(ConfiguredPaths);
                projectRoot = s_projectRoot;
            }

            var env = Environment.GetEnvironmentVariable(EnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(env))
            {
                foreach (var part in env.Split(new[] { Path.PathSeparator, ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    paths.Add(part);
                }
            }

            foreach (var rawPath in paths)
            {
                var fullPath = ResolvePath(rawPath, projectRoot);
                var key = rawPath + "|" + projectRoot;
                lock (Gate)
                {
                    if (!ProcessedPaths.Add(key))
                    {
                        continue;
                    }
                }

                try
                {
                    LoadPath(fullPath, logger);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    logger?.Warn($"Failed to load local language plugin '{rawPath}': {ex.Message}");
                }
            }

            ScanLoadedAssemblies(logger);
        }

        private static string ResolvePath(string rawPath, string projectRoot)
        {
            if (Path.IsPathRooted(rawPath))
            {
                return Path.GetFullPath(rawPath);
            }

            var baseDirectory = string.IsNullOrWhiteSpace(projectRoot) ? Directory.GetCurrentDirectory() : projectRoot;
            return Path.GetFullPath(Path.Combine(baseDirectory, rawPath));
        }

        private static void LoadPath(string path, IPluginLogger? logger)
        {
            if (File.Exists(path))
            {
                if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    LoadAssembly(path, logger);
                }
                else if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    var projectDirectory = Path.GetDirectoryName(path)!;
                    var assemblyName = Path.GetFileNameWithoutExtension(path);
                    foreach (var dll in FindOutputAssemblies(projectDirectory, assemblyName))
                    {
                        LoadAssembly(dll, logger);
                    }
                }

                return;
            }

            if (!Directory.Exists(path))
            {
                logger?.Warn($"Local language plugin path '{path}' was not found.");
                return;
            }

            var directDlls = Directory.EnumerateFiles(path, "*.dll", SearchOption.TopDirectoryOnly)
                .Where(dll => !IsHostAssembly(dll))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToList();
            if (directDlls.Count > 0)
            {
                foreach (var dll in directDlls)
                {
                    LoadAssembly(dll, logger);
                }

                return;
            }

            var outputDlls = FindOutputAssemblies(path, expectedAssemblyName: null);
            if (outputDlls.Count == 0)
            {
                logger?.Warn($"No built language plugin assemblies were found under '{path}'. Build the project first, or point to its build output DLL.");
                return;
            }

            foreach (var dll in outputDlls)
            {
                LoadAssembly(dll, logger);
            }
        }

        private static List<string> FindOutputAssemblies(string projectDirectory, string? expectedAssemblyName)
        {
            var binDirectories = new List<string>();
            var directBin = Path.Combine(projectDirectory, "bin");
            if (Directory.Exists(directBin))
            {
                binDirectories.Add(directBin);
            }
            else
            {
                try
                {
                    foreach (var nested in Directory.EnumerateDirectories(projectDirectory, "bin", SearchOption.AllDirectories))
                    {
                        binDirectories.Add(nested);
                    }
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            var candidates = new List<string>();
            foreach (var bin in binDirectories)
            {
                try
                {
                    foreach (var dll in Directory.EnumerateFiles(bin, "*.dll", SearchOption.AllDirectories))
                    {
                        if (IsHostAssembly(dll))
                        {
                            continue;
                        }

                        if (expectedAssemblyName is not null &&
                            !string.Equals(Path.GetFileNameWithoutExtension(dll), expectedAssemblyName, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        candidates.Add(dll);
                    }
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return candidates
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
        }

        private static bool IsHostAssembly(string path)
        {
            var name = Path.GetFileName(path);
            return string.Equals(name, "AIO.Sdk.dll", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "AIO.Core.dll", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "AioMcp.Plugins.CodeIntelligence.dll", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "AioMcp.Plugins.CodeIntelligence.Sdk.dll", StringComparison.OrdinalIgnoreCase);
        }

        private static void LoadAssembly(string path, IPluginLogger? logger)
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath)!;
            InstallResolver();
            lock (Gate)
            {
                ProbeDirectories.Add(directory);
            }

            try
            {
                var name = AssemblyName.GetAssemblyName(fullPath);
                var existing = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(assembly => string.Equals(assembly.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    return;
                }

                AssemblyLoadContext.Default.LoadFromAssemblyPath(fullPath);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger?.Warn($"Could not load language plugin assembly '{fullPath}': {ex.Message}");
            }
        }

        private static void InstallResolver()
        {
            lock (Gate)
            {
                if (s_resolverInstalled)
                {
                    return;
                }

                s_resolverInstalled = true;
            }

            AssemblyLoadContext.Default.Resolving += (context, assemblyName) =>
            {
                if (assemblyName.Name is null)
                {
                    return null;
                }

                var loaded = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(assembly => string.Equals(assembly.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase));
                if (loaded is not null)
                {
                    return loaded;
                }

                List<string> directories;
                lock (Gate)
                {
                    directories = ProbeDirectories.ToList();
                }

                foreach (var directory in directories)
                {
                    var candidate = Path.Combine(directory, assemblyName.Name + ".dll");
                    if (File.Exists(candidate))
                    {
                        try
                        {
                            return context.LoadFromAssemblyPath(candidate);
                        }
                        catch (FileLoadException)
                        {
                        }
                    }
                }

                return null;
            };
        }

        private static void ScanLoadedAssemblies(IPluginLogger? logger)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic)
                {
                    continue;
                }

                var name = assembly.GetName().Name ?? string.Empty;
                if (string.Equals(name, "AioMcp.Plugins.CodeIntelligence", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "AioMcp.Plugins.CodeIntelligence.Sdk", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("System.", StringComparison.Ordinal) ||
                    name.StartsWith("Microsoft.", StringComparison.Ordinal) ||
                    string.Equals(name, "System", StringComparison.Ordinal) ||
                    string.Equals(name, "mscorlib", StringComparison.Ordinal) ||
                    string.Equals(name, "netstandard", StringComparison.Ordinal))
                {
                    continue;
                }

                var identity = assembly.FullName ?? name;
                lock (Gate)
                {
                    if (!ScannedAssemblies.Add(identity))
                    {
                        continue;
                    }
                }

                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(type => type is not null).Select(type => type!).ToArray();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    continue;
                }

                foreach (var type in types)
                {
                    if (!type.IsClass || type.IsAbstract || type.IsGenericType || !(type.IsPublic || type.IsNestedPublic))
                    {
                        continue;
                    }

                    if (!typeof(ISyntaxContributor).IsAssignableFrom(type) &&
                        !typeof(IGrammarContributor).IsAssignableFrom(type) &&
                        !typeof(IFileExtensionHandler).IsAssignableFrom(type) &&
                        !typeof(ICodeIntelligenceEventContributor).IsAssignableFrom(type) &&
                        !typeof(IFrameworkContributor).IsAssignableFrom(type))
                    {
                        continue;
                    }

                    lock (Gate)
                    {
                        if (!RegisteredTypes.Add(type))
                        {
                            continue;
                        }
                    }

                    try
                    {
                        var instance = Activator.CreateInstance(type);
                        if (instance is null)
                        {
                            continue;
                        }

                        ICodeIntelligenceEvents? events;
                        lock (Gate)
                        {
                            Instances.Add(instance);
                            events = s_events;
                        }

                        if (instance is ISyntaxContributor syntax)
                        {
                            new SyntaxRegistration().Register(syntax);
                        }

                        if (instance is IGrammarContributor grammar)
                        {
                            GrammarRuntime.Register(grammar);
                        }
                        else if (instance is IFileExtensionHandler handler)
                        {
                            GrammarRuntime.RegisterFileHandler(handler);
                        }

                        if (instance is IFrameworkContributor frameworkContributor)
                        {
                            FrameworkRuntime.Register(frameworkContributor);
                        }

                        RegisterEvents(instance, events, logger);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        logger?.Warn($"Failed to activate language plugin type '{type.FullName}': {ex.Message}");
                    }
                }
            }
        }

        private static void RegisterEvents(
            object instance,
            ICodeIntelligenceEvents? events,
            IPluginLogger? logger)
        {
            if (events is null || instance is not ICodeIntelligenceEventContributor contributor)
            {
                return;
            }

            lock (Gate)
            {
                if (!RegisteredEventContributors.Add(contributor))
                {
                    return;
                }
            }

            try
            {
                contributor.RegisterEvents(events);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger?.Warn($"Failed to register events for language plugin type '{instance.GetType().FullName}': {ex.Message}");
            }
        }
    }
}
