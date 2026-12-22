using System.Collections.Generic;
using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Tokenisation
{
    /// <summary>
    /// Describes a prefixed string-literal rule and its optional custom reader.
    /// </summary>
    /// <param name="Prefix">
    /// The literal prefix including its opening delimiter, such as <c>$"</c> or <c>@"</c>.
    /// </param>
    /// <param name="Reader">
    /// The optional reader invoked after the prefix; <see langword="null"/> uses default escaped scanning.
    /// </param>
    internal readonly record struct StringPrefixRule(string Prefix, CustomStringReader? Reader);

    /// <summary>
    /// Describes a line-comment rule and the token kind it emits.
    /// </summary>
    /// <param name="Prefix">The text that begins the line comment.</param>
    /// <param name="Kind">The token kind emitted for the comment.</param>
    internal readonly record struct LineCommentRule(string Prefix, TokenKind Kind);

    /// <summary>
    /// Describes a delimited block-comment rule.
    /// </summary>
    /// <param name="Open">The text that opens the block comment.</param>
    /// <param name="Close">The text that closes the block comment.</param>
    internal readonly record struct BlockCommentRule(string Open, string Close);

    /// <summary>
    /// Immutable snapshot of all syntax rules used by one tokenisation pass.
    /// </summary>
    /// <remarks>
    /// Optimisations: snapshots are replaced copy-on-write when registration changes and published with
    /// volatile writes. Tokenisation captures one snapshot and reads its dictionaries and arrays without
    /// locking or allocating. Keyword lookup uses a span-based alternate lookup; string prefixes are
    /// sorted longest-first so the most specific prefix wins.
    /// </remarks>
    /// <example>
    /// <code>
    /// var snapshot = SyntaxRegistry.Snapshot();
    /// var context = new TokenizerContext(source, snapshot);
    /// </code>
    /// </example>
    internal sealed class SyntaxSnapshot
    {
        /// <summary>
        /// The default snapshot with built-in string delimiters, prefixed dotnet string readers,
        /// and C-style line and block comments.
        /// </summary>
        internal static readonly SyntaxSnapshot Default = new(
            new Dictionary<string, TokenKind>(StringComparer.Ordinal),
            ['"', '\'', '`'],
            [
                new StringPrefixRule("$@\"", ReadVerbatimString),
                new StringPrefixRule("@$\"", ReadVerbatimString),
                new StringPrefixRule("@\"", ReadVerbatimString),
                new StringPrefixRule("$\"", null)
            ],
            [
                new LineCommentRule("///", TokenKind.DocumentationComment),
                new LineCommentRule("//!", TokenKind.DocumentationComment),
                new LineCommentRule("//", TokenKind.LineComment)
            ],
            [
                new BlockCommentRule("/*", "*/")
            ]);

        /// <summary>
        /// Initializes a syntax snapshot from its constituent rule collections.
        /// </summary>
        /// <param name="keywords">The keyword-to-token-kind map.</param>
        /// <param name="stringTypes">The registered single-character string delimiters.</param>
        /// <param name="stringPrefixes">The prefixed string rules, ordered longest-first.</param>
        /// <param name="lineComments">The line-comment rules, ordered longest-first.</param>
        /// <param name="blockComments">The block-comment rules, ordered longest-first.</param>
        internal SyntaxSnapshot(
            Dictionary<string, TokenKind> keywords,
            char[] stringTypes,
            StringPrefixRule[] stringPrefixes,
            LineCommentRule[] lineComments,
            BlockCommentRule[] blockComments)
        {
            Keywords = keywords;
            StringTypes = stringTypes;
            StringPrefixes = stringPrefixes;
            LineComments = lineComments;
            BlockComments = blockComments;
        }

        /// <summary>Gets the keyword-to-token-kind map for this snapshot.</summary>
        internal Dictionary<string, TokenKind> Keywords { get; }

        /// <summary>Gets the registered single-character string delimiters.</summary>
        internal char[] StringTypes { get; }

        /// <summary>Gets the prefixed string rules ordered longest-first.</summary>
        internal StringPrefixRule[] StringPrefixes { get; }

        /// <summary>Gets the line-comment rules ordered longest-first.</summary>
        internal LineCommentRule[] LineComments { get; }

        /// <summary>Gets the block-comment rules ordered longest-first.</summary>
        internal BlockCommentRule[] BlockComments { get; }

        /// <summary>
        /// Creates a new snapshot by replacing selected collections and reusing the others.
        /// </summary>
        /// <param name="keywords">Replacement keywords map, or <see langword="null"/> to reuse the current map.</param>
        /// <param name="stringTypes">Replacement string delimiters, or <see langword="null"/> to reuse the current array.</param>
        /// <param name="stringPrefixes">Replacement string prefixes, or <see langword="null"/> to reuse the current array.</param>
        /// <param name="lineComments">Replacement line comments, or <see langword="null"/> to reuse the current array.</param>
        /// <param name="blockComments">Replacement block comments, or <see langword="null"/> to reuse the current array.</param>
        /// <returns>A new immutable snapshot that shares all unspecified collections.</returns>
        internal SyntaxSnapshot With(
            Dictionary<string, TokenKind>? keywords = null,
            char[]? stringTypes = null,
            StringPrefixRule[]? stringPrefixes = null,
            LineCommentRule[]? lineComments = null,
            BlockCommentRule[]? blockComments = null) =>
            new(
                keywords ?? Keywords,
                stringTypes ?? StringTypes,
                stringPrefixes ?? StringPrefixes,
                lineComments ?? LineComments,
                blockComments ?? BlockComments);

        /// <summary>
        /// Reads a verbatim string literal beginning at <paramref name="contentStart"/>.
        /// </summary>
        /// <param name="source">The full source span being tokenised.</param>
        /// <param name="contentStart">The index immediately after the opening prefix and quote.</param>
        /// <returns>The exclusive end index of the verbatim literal.</returns>
        /// <remarks>
        /// Backslashes are literal characters, doubled quotes are treated as an escaped quote, and
        /// line breaks are permitted inside the literal.
        /// </remarks>
        internal static int ReadVerbatimString(ReadOnlySpan<char> source, int contentStart)
        {
            var index = contentStart;
            var length = source.Length;

            while (index < length)
            {
                if (source[index] == '"')
                {
                    if (index + 1 < length && source[index + 1] == '"')
                    {
                        index += 2;
                        continue;
                    }

                    return index + 1;
                }

                index++;
            }

            return index;
        }
    }
}
