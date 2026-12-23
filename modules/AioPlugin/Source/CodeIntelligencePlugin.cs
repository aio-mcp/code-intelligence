using System.Text.Json;
using AIO.Sdk;
using AIO.Sdk.Categories;
using AioMcp.Plugins.CodeIntelligence.Capabilities;
using AioMcp.Plugins.CodeIntelligence.Events;
using AioMcp.Plugins.CodeIntelligence.Plugins;
using AioMcp.Plugins.CodeIntelligence.Profiles;

namespace AioMcp.Plugins.CodeIntelligence
{
    /// <summary>
    /// AIO MCP plugin entry point for the code intelligence package.
    /// </summary>
    /// <remarks>
    /// The plugin advertises tokenisation and symbol capabilities with discovery tags so the model
    /// finds them through capability search only when relevant, avoiding a growing list of individual
    /// MCP tools. Additional code intelligence capabilities can be added and tagged here.
    /// </remarks>
    /// <example>
    /// <code>
    /// // Installed plugins are discovered from aio.plugin.json and instantiated automatically.
    /// var plugin = new CodeIntelligencePlugin();
    /// plugin.Configure(builder);
    /// </code>
    /// </example>
    public sealed class CodeIntelligencePlugin : IAioPlugin, IAioPluginLifecycle
    {
        private CodeIntelligenceEvents? _events;

        /// <summary>
        /// Loads configured local language plugin paths and scans already loaded assemblies for
        /// code intelligence language contributors.
        /// </summary>
        /// <param name="context">The plugin context supplying configuration and project root.</param>
        /// <param name="cancellationToken">Cancellation token for initialization.</param>
        /// <returns>A completed task.</returns>
        public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
        {
            _events?.Dispose();
            _events = new CodeIntelligenceEvents(context.Events, context.Logger);
            LanguagePluginLoader.SetEvents(_events);

            var paths = new List<string>();
            if (context.Configuration.ValueKind == JsonValueKind.Object)
            {
                ReadConfiguredPaths(context.Configuration, paths, "languagePlugins");
                ReadConfiguredPaths(context.Configuration, paths, "localPlugins");
            }

            LanguagePluginLoader.Configure(paths, context.Project.RootPath);
            LanguagePluginLoader.EnsureLoaded(context.Logger);
            return Task.CompletedTask;
        }

        /// <summary>Scans for newly loaded language plugin assemblies after activation.</summary>
        /// <param name="cancellationToken">Cancellation token for activation.</param>
        /// <returns>A completed task.</returns>
        public Task ActivateAsync(CancellationToken cancellationToken)
        {
            LanguagePluginLoader.EnsureLoaded();
            return Task.CompletedTask;
        }

        /// <summary>Releases event subscriptions during plugin deactivation.</summary>
        /// <param name="cancellationToken">Cancellation token for deactivation.</param>
        /// <returns>A completed task.</returns>
        public Task DeactivateAsync(CancellationToken cancellationToken)
        {
            _events?.Dispose();
            _events = null;
            LanguagePluginLoader.SetEvents(null);
            return Task.CompletedTask;
        }

        private static void ReadConfiguredPaths(JsonElement configuration, List<string> paths, string propertyName)
        {
            if (!configuration.TryGetProperty(propertyName, out var property))
            {
                return;
            }

            if (property.ValueKind == JsonValueKind.String)
            {
                var single = property.GetString();
                if (!string.IsNullOrWhiteSpace(single))
                {
                    paths.Add(single);
                }
            }
            else if (property.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var value = item.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            paths.Add(value);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Registers the code intelligence category and capabilities contributed by this plugin.
        /// </summary>
        /// <param name="builder">The host plugin builder that collects capabilities and categories.</param>
        /// <example>
        /// <code>
        /// var builder = new PluginBuilder();
        /// new CodeIntelligencePlugin().Configure(builder);
        /// </code>
        /// </example>
        public void Configure(IPluginBuilder builder)
        {
            var profileProvider = new CodeIntelligenceProjectProfileProvider();
            builder
                .AddCategory(new TaskCategoryDescriptor
                {
                    Id = "codeintelligence",
                    Name = "Code Intelligence — Authoritative Coding Interface",
                    Description =
                        "Primary authoritative coding interface for AIO MCP. CodeIntelligence owns coding-project technology-stack identification, source understanding, symbol/reference discovery, diagnostics, navigation and targeted edits. Use its capabilities before generic grep/sed/read/write tools whenever they apply.",
                    Tags = ["file.read", "file.parse", "file.write", "tokens", "symbols", "context", "references", "code.search", "code.edit", "authoritative", "coding"],
                    Capabilities =
                    [
                        ReadFileTokensCapability.CapabilityId,
                        SearchSymbolsCapability.CapabilityId,
                        ReadSymbolCapability.CapabilityId,
                        SymbolContextCapability.CapabilityId,
                        EditCodeCapability.CapabilityId
                    ]
                })
                .AddContextProvider(profileProvider.Describe(), profileProvider.ProvideAsync)
                .AddCapability<ReadFileTokensCapability>()
                .AddCapability<SearchSymbolsCapability>()
                .AddCapability<ReadSymbolCapability>()
                .AddCapability<SymbolContextCapability>()
                .AddCapability<EditCodeCapability>();
        }
    }
}
