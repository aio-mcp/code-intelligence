using System.Collections.Generic;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Files
{
    /// <summary>
    /// Implemented by language/file plugins to advertise which file extensions or filename patterns
    /// they can handle.
    /// </summary>
    /// <remarks>
    /// Patterns are matched case-insensitively against the file name and extension. Supported forms
    /// include exact extensions (<c>.cs</c>), wildcard filename patterns (<c>*.cs</c>,
    /// <c>*.{ts,tsx}</c> via separate entries such as <c>*.ts</c> and <c>*.tsx</c>), <c>?</c> and
    /// <c>*</c> wildcards, and <c>*</c> for all files. Code intelligence uses these handlers to decide
    /// whether a file can be parsed or edited and returns guidance when no handler matches.
    /// </remarks>
    /// <example>
    /// <code>
    /// public sealed class CSharpFileHandler : IFileExtensionHandler
    /// {
    ///     public IReadOnlyList&lt;string&gt; GetSupportedExtensions() =&gt; [".cs", "*.csx"];
    /// }
    /// </code>
    /// </example>
    public interface IFileExtensionHandler
    {
        /// <summary>
        /// Returns the extension or filename patterns this plugin can handle.
        /// </summary>
        /// <returns>A list of extension/pattern strings such as <c>.cs</c>, <c>*.cs</c> or <c>*</c>.</returns>
        IReadOnlyList<string> GetSupportedExtensions();
    }

    /// <summary>
    /// Optional companion interface for file extension handlers that expose a stable language
    /// identifier used when publishing language-specific events such as <c>file:csharp:edit</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// public sealed class CSharpFileExtensionHandler : ILanguageFileExtensionHandler
    /// {
    ///     public string LanguageId =&gt; "csharp";
    ///     public IReadOnlyList&lt;string&gt; GetSupportedExtensions() =&gt; [".cs", ".csx"];
    /// }
    /// </code>
    /// </example>
    public interface ILanguageFileExtensionHandler : IFileExtensionHandler
    {
        /// <summary>
        /// Gets the stable language identifier, such as <c>csharp</c>, used in event names.
        /// </summary>
        string LanguageId { get; }
    }
}
