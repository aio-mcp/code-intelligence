using AIO.Sdk.Capabilities;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Frameworks
{
    /// <summary>
    /// A capability contributed by a framework plugin, such as creating a React component or
    /// generating a framework-specific configuration file.
    /// </summary>
    /// <param name="Descriptor">The capability descriptor exposed to AIO MCP discovery.</param>
    /// <param name="Handler">The capability handler executed by AIO MCP.</param>
    public sealed record FrameworkCapability(CapabilityDescriptor Descriptor, CapabilityHandler Handler);
}
