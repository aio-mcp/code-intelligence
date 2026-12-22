using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Tokenisation
{
    /// <summary>
    /// Provides the entry points for non-allocating lexical tokenisation.
    /// </summary>
    /// <remarks>
    /// Optimisations: source is read through <see cref="ReadOnlySpan{T}"/> and tokens are written into a
    /// caller-provided buffer, so scanning allocates nothing. Keyword matching uses a dictionary alternate
    /// lookup over character spans against an immutable syntax snapshot, and token structs use an 8-byte
    /// layout. Strings, numbers, operators, punctuation, and registered line/block comments are recognised
    /// natively so their contents are never classified as keywords.
    /// </remarks>
    /// <example>
    /// <code>
    /// var source = "class Foo { function bar() {} }";
    /// var buffer = new Token[32];
    /// var count = Tokenizer.Tokenize(source, buffer);
    /// var tokens = buffer.AsSpan(0, count);
    ///
    /// foreach (var token in tokens)
    /// {
    ///     var text = token.GetText(source);
    /// }
    /// </code>
    /// </example>
    internal static class Tokenizer
    {
        /// <summary>
        /// Creates a stack-only scanning context over <paramref name="source"/> using the current syntax snapshot.
        /// </summary>
        /// <param name="source">The source text to tokenise.</param>
        /// <returns>A context that yields tokens one at a time without allocating.</returns>
        /// <example>
        /// <code>
        /// var context = Tokenizer.CreateContext(source);
        /// while (context.TryRead(out var token))
        /// {
        ///     var text = token.GetText(source);
        /// }
        /// </code>
        /// </example>
        internal static TokenizerContext CreateContext(ReadOnlySpan<char> source) =>
            new(source, SyntaxRegistry.Snapshot());

        /// <summary>
        /// Tokenises <paramref name="source"/> into <paramref name="destination"/>.
        /// </summary>
        /// <param name="source">The source text to tokenise.</param>
        /// <param name="destination">The caller-provided buffer that receives the tokens.</param>
        /// <returns>
        /// The number of tokens written. This is capped by the length of <paramref name="destination"/>.
        /// </returns>
        /// <remarks>
        /// Optimisations: performs no heap allocation. If the destination may be too small, use
        /// <see cref="CreateContext"/> and drain <see cref="TokenizerContext.TryRead"/> instead.
        /// </remarks>
        /// <example>
        /// <code>
        /// var buffer = new Token[64];
        /// var count = Tokenizer.Tokenize(source, buffer);
        /// </code>
        /// </example>
        internal static int Tokenize(ReadOnlySpan<char> source, Span<Token> destination)
        {
            var context = CreateContext(source);
            var count = 0;

            while (count < destination.Length && context.TryRead(out var token))
            {
                destination[count] = token;
                count++;
            }

            return count;
        }

        /// <summary>
        /// Registers a keyword mapping in the internal syntax registry.
        /// </summary>
        /// <param name="keyword">The exact, case-sensitive keyword text.</param>
        /// <param name="kind">The token kind emitted for the keyword.</param>
        /// <remarks>Internal bridge used by <c>SyntaxRegistration</c>; plugins register through the SDK instead.</remarks>
        internal static void RegisterKeyword(string keyword, TokenKind kind) =>
            SyntaxRegistry.RegisterKeyword(keyword, kind);

        /// <summary>
        /// Registers a single-character string delimiter in the internal syntax registry.
        /// </summary>
        /// <param name="delimiter">The delimiter character to register.</param>
        /// <remarks>Internal bridge used by <c>SyntaxRegistration</c>.</remarks>
        internal static void RegisterStringType(char delimiter) =>
            SyntaxRegistry.RegisterStringType(delimiter);

        /// <summary>
        /// Registers a prefixed string rule in the internal syntax registry.
        /// </summary>
        /// <param name="prefix">The string prefix including its opening delimiter.</param>
        /// <param name="reader">The optional custom reader for the literal.</param>
        /// <remarks>Internal bridge used by <c>SyntaxRegistration</c>.</remarks>
        internal static void RegisterCustomStringReader(string prefix, CustomStringReader? reader) =>
            SyntaxRegistry.RegisterCustomStringReader(prefix, reader);

        /// <summary>
        /// Registers a line-comment prefix in the internal syntax registry.
        /// </summary>
        /// <param name="prefix">The line-comment prefix.</param>
        /// <remarks>Internal bridge used by <c>SyntaxRegistration</c>.</remarks>
        internal static void RegisterLineComment(string prefix) =>
            SyntaxRegistry.RegisterLineComment(prefix);

        /// <summary>
        /// Registers a block-comment pair in the internal syntax registry.
        /// </summary>
        /// <param name="open">The block-comment opening text.</param>
        /// <param name="close">The block-comment closing text.</param>
        /// <remarks>Internal bridge used by <c>SyntaxRegistration</c>.</remarks>
        internal static void RegisterBlockComment(string open, string close) =>
            SyntaxRegistry.RegisterBlockComment(open, close);
    }
}
