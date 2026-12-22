using System;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Syntax
{
    /// <summary>
    /// Implemented by plugins to contribute language syntax rules to the code intelligence tokeniser.
    /// </summary>
    /// <remarks>
    /// This is the plugin-facing syntax API. During registration the engine supplies an
    /// <see cref="ISyntaxRegistration"/> that lets the plugin describe keywords, string delimiters,
    /// custom string readers, and comment forms without exposing the tokeniser itself.
    /// </remarks>
    /// <example>
    /// <code>
    /// public sealed class DotNetSyntaxContributor : ISyntaxContributor
    /// {
    ///     public void RegisterTokenKinds(ISyntaxRegistration registration)
    ///     {
    ///         registration.When("function", TokenKind.KeywordFunction);
    ///         registration.When("class", TokenKind.KeywordClass);
    ///         registration.RegisterStringType('"');
    ///         registration.AddCustomStringReader("$\"");
    ///     }
    /// }
    /// </code>
    /// </example>
    public interface ISyntaxContributor
    {
        /// <summary>
        /// Registers the plugin's keyword, string, comment, and custom-reader rules.
        /// </summary>
        /// <param name="registration">The system-provided registration surface.</param>
        /// <example>
        /// <code>
        /// registration.When("async", TokenKind.KeywordAsync);
        /// registration.RegisterLineComment("#");
        /// </code>
        /// </example>
        void RegisterTokenKinds(ISyntaxRegistration registration);
    }
}
