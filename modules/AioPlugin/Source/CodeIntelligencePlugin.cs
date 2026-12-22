using AIO.Sdk;
using AIO.Sdk.Categories;
using AioMcp.Plugins.CodeIntelligence.Capabilities;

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
    public sealed class CodeIntelligencePlugin : IAioPlugin
    {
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
            builder
                .AddCategory(new TaskCategoryDescriptor
                {
                    Id = "codeintelligence",
                    Name = "Code Intelligence",
                    Description = "Read, parse and understand source files through lexical analysis and grammar ASTs.",
                    Tags = ["file.read", "file.parse", "file.write", "tokens", "symbols", "code.search", "code.edit"],
                    Capabilities =
                    [
                        ReadFileTokensCapability.CapabilityId,
                        SearchSymbolsCapability.CapabilityId,
                        ReadSymbolCapability.CapabilityId,
                        EditCodeCapability.CapabilityId
                    ]
                })
                .AddCapability<ReadFileTokensCapability>()
                .AddCapability<SearchSymbolsCapability>()
                .AddCapability<ReadSymbolCapability>()
                .AddCapability<EditCodeCapability>();
        }
    }
}
