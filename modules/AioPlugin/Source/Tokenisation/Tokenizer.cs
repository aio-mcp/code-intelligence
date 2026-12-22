using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Tokenisation
{
    /// <summary>
    /// Provides the entry points for non-allocating lexical tokenisation.
    /// </summary>
    /// <remarks>
    /// Optimisations: source is read through <see cref="ReadOnlySpan{T}"/> and tokens are written into a
    /// caller-provided buffer, so scanning allocates nothing. Keyword matching uses a dictionary alternate
    /// lookup over character spans against an immutable snapshot, and token structs use an 8-byte layout.
    /// Strings and line, block, and documentation comments are recognised natively so their contents are
    /// never classified as keywords.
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
        /// Creates a stack-only scanning context over <paramref name="source"/> using the current keyword snapshot.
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
        public static TokenizerContext CreateContext(ReadOnlySpan<char> source) =>
            new(source, KeywordRegistry.Snapshot());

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
        public static int Tokenize(ReadOnlySpan<char> source, Span<Token> destination)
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
        /// Registers a keyword mapping in the internal registry.
        /// </summary>
        /// <param name="keyword">The exact, case-sensitive keyword text.</param>
        /// <param name="kind">The token kind emitted for the keyword.</param>
        /// <remarks>
        /// Internal bridge used by <c>SyntaxMediator</c>; plugins register through the SDK instead.
        /// </remarks>
        internal static void RegisterKeyword(string keyword, TokenKind kind) =>
            KeywordRegistry.Register(keyword, kind);
    }
}
