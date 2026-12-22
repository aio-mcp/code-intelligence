using System;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Syntax
{
    /// <summary>
    /// Implemented by plugins to contribute language keyword classifications to the code intelligence engine.
    /// </summary>
    /// <remarks>
    /// This is the only syntax plugin API. Contributors receive a registration callback rather than the
    /// tokeniser, keeping tokenisation internals hidden. A plugin can implement this alongside other
    /// SDK capability interfaces as the intelligence engine grows.
    /// </remarks>
    /// <example>
    /// <code>
    /// public sealed class JavaScriptSyntaxContributor : ISyntaxContributor
    /// {
    ///     public void RegisterTokenKinds(Action&lt;string, TokenKind&gt; on)
    ///     {
    ///         on("function", TokenKind.KeywordFunction);
    ///         on("class", TokenKind.KeywordClass);
    ///     }
    /// }
    /// </code>
    /// </example>
    public interface ISyntaxContributor
    {
        /// <summary>
        /// Registers the plugin's keyword-to-token-kind mappings.
        /// </summary>
        /// <param name="on">The callback that publishes a keyword and its token kind.</param>
        /// <example>
        /// <code>
        /// on("async", TokenKind.KeywordAsync);
        /// on("await", TokenKind.KeywordAwait);
        /// </code>
        /// </example>
        void RegisterTokenKinds(Action<string, TokenKind> on);
    }
}
