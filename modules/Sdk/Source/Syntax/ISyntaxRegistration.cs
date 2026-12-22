using System;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Syntax
{
    /// <summary>
    /// System-provided registration surface passed to <see cref="ISyntaxContributor.RegisterTokenKinds"/>.
    /// </summary>
    /// <remarks>
    /// Registrations are collected before tokenisation and compiled into an immutable snapshot. Methods
    /// accept ordinary strings, characters, and delegates only during setup; tokenisation itself remains
    /// allocation-free. Registering the same rule more than once replaces or deduplicates it.
    /// </remarks>
    /// <example>
    /// <code>
    /// registration.When("function", TokenKind.KeywordFunction);
    /// registration.RegisterStringType('"');
    /// registration.AddCustomStringReader("$\"");
    /// registration.AddCustomStringReader("@\"", ReadVerbatimString);
    /// registration.RegisterLineComment("#");
    /// registration.RegisterBlockComment("&lt;!--", "--&gt;");
    /// </code>
    /// </example>
    public interface ISyntaxRegistration
    {
        /// <summary>
        /// Maps an exact, case-sensitive keyword to the token kind emitted when it is encountered.
        /// </summary>
        /// <param name="keyword">The keyword text to recognise.</param>
        /// <param name="tokenKind">The token kind to emit; must not be <see cref="TokenKind.None"/>.</param>
        /// <example>
        /// <code>
        /// registration.When("function", TokenKind.KeywordFunction);
        /// registration.When("class", TokenKind.KeywordClass);
        /// </code>
        /// </example>
        void When(string keyword, TokenKind tokenKind);

        /// <summary>
        /// Registers a delimiter character for standard escaped string literals.
        /// </summary>
        /// <param name="delimiter">The opening and closing delimiter character, such as <c>"</c>.</param>
        /// <remarks>
        /// Backslash escapes are honoured and the literal ends at the matching delimiter or, except
        /// for backticks, at a line break. Use <see cref="AddCustomStringReader(string, CustomStringReader)"/>
        /// for custom rules such as verbatim, raw, or multi-line strings.
        /// </remarks>
        /// <example>
        /// <code>
        /// registration.RegisterStringType('"');
        /// registration.RegisterStringType('\'');
        /// </code>
        /// </example>
        void RegisterStringType(char delimiter);

        /// <summary>
        /// Registers a prefixed string literal using standard escaped scanning.
        /// </summary>
        /// <param name="prefix">
        /// The string prefix including its opening delimiter, such as <c>$"</c> or <c>@"</c>.
        /// The final character of the prefix is used as the closing delimiter.
        /// </param>
        /// <remarks>
        /// This overload is equivalent to <see cref="AddCustomStringReader(string, CustomStringReader)"/>
        /// with a system default reader. For example, <c>AddCustomStringReader("$\"")</c> recognises
        /// interpolated dotnet-style strings and <c>AddCustomStringReader("@\"")</c> recognises a
        /// prefixed quoted literal with default escape handling.
        /// </remarks>
        /// <example>
        /// <code>
        /// registration.AddCustomStringReader("$\"");
        /// </code>
        /// </example>
        void AddCustomStringReader(string prefix);

        /// <summary>
        /// Registers a prefixed string literal and a custom delegate that finds its end.
        /// </summary>
        /// <param name="prefix">
        /// The string prefix including its opening delimiter. The tokeniser checks this prefix before
        /// identifiers, numbers, punctuation, and single-character string delimiters.
        /// </param>
        /// <param name="reader">
        /// The reader invoked when <paramref name="prefix"/> matches. It receives the source span and
        /// the index immediately after the prefix, and returns the exclusive end index of the literal.
        /// </param>
        /// <remarks>
        /// Returning an index outside <c>[contentStart, source.Length]</c>, or returning
        /// <c>-1</c>, falls back to standard escaped scanning using the last prefix character as the
        /// closing delimiter. Indices are offsets into the full source passed to the tokeniser, not
        /// relative offsets.
        /// </remarks>
        /// <example>
        /// <code>
        /// registration.AddCustomStringReader("@\"", static (source, contentStart) =>
        /// {
        ///     var index = contentStart;
        ///     while (index &lt; source.Length)
        ///     {
        ///         if (source[index] == '"')
        ///         {
        ///             if (index + 1 &lt; source.Length &amp;&amp; source[index + 1] == '"')
        ///             {
        ///                 index += 2;
        ///                 continue;
        ///             }
        ///             return index + 1;
        ///         }
        ///         index++;
        ///     }
        ///     return index;
        /// });
        /// </code>
        /// </example>
        void AddCustomStringReader(string prefix, CustomStringReader reader);

        /// <summary>
        /// Registers a line-comment prefix.
        /// </summary>
        /// <param name="prefix">The prefix that begins a line comment, such as <c>#</c> or <c>--</c>.</param>
        /// <remarks>
        /// Line comments run until the next carriage return or line feed and are emitted as
        /// <see cref="TokenKind.LineComment"/>. Default C-style <c>//</c>, <c>///</c>, and <c>//!</c>
        /// rules are always available.
        /// </remarks>
        /// <example>
        /// <code>
        /// registration.RegisterLineComment("#");
        /// registration.RegisterLineComment("--");
        /// </code>
        /// </example>
        void RegisterLineComment(string prefix);

        /// <summary>
        /// Registers a delimited block-comment pair.
        /// </summary>
        /// <param name="open">The text that opens the block comment, such as <c>&lt;!--</c>.</param>
        /// <param name="close">The text that closes the block comment, such as <c>--&gt;</c>.</param>
        /// <remarks>
        /// Block comments are emitted as <see cref="TokenKind.BlockComment"/>; the built-in
        /// <c>/* ... */</c> rule additionally recognises <c>/** ... */</c> as documentation.
        /// </remarks>
        /// <example>
        /// <code>
        /// registration.RegisterBlockComment("&lt;!--", "--&gt;");
        /// registration.RegisterBlockComment("{-", "-}");
        /// </code>
        /// </example>
        void RegisterBlockComment(string open, string close);
    }
}
