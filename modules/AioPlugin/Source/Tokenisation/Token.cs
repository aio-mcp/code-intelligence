using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Tokenisation
{
    /// <summary>
    /// Represents a single lexical token as a character slice into its source text.
    /// </summary>
    /// <remarks>
    /// A token stores offsets rather than a string, so tokenisation never allocates.
    /// Optimisations: <see cref="Kind"/> is a <see cref="byte"/>-backed enum, <see cref="Length"/>
    /// is 16-bit unsigned, and <see cref="Start"/> is 32-bit. With field ordering this produces
    /// an 8-byte naturally aligned struct instead of 12 bytes when all three fields were 32-bit.
    /// Tokens longer than <see cref="ushort.MaxValue"/> characters are emitted in chunks by the tokeniser.
    /// </remarks>
    /// <example>
    /// <code>
    /// var buffer = new Token[64];
    /// var count = Tokenizer.Tokenize(source, buffer);
    ///
    /// for (var i = 0; i &lt; count; i++)
    /// {
    ///     var token = buffer[i];
    ///     var text = token.GetText(source);
    /// }
    /// </code>
    /// </example>
    internal readonly struct Token
    {
        /// <summary>The lexical classification of the token.</summary>
        public readonly TokenKind Kind;

        /// <summary>The token length in characters, which is at most <see cref="ushort.MaxValue"/>.</summary>
        public readonly ushort Length;

        /// <summary>The zero-based character offset at which the token starts.</summary>
        public readonly int Start;

        /// <summary>
        /// Initializes a new <see cref="Token"/> from its classification, start offset, and length.
        /// </summary>
        /// <param name="kind">The lexical classification of the token.</param>
        /// <param name="start">The zero-based character offset at which the token starts.</param>
        /// <param name="length">The token length in characters.</param>
        public Token(TokenKind kind, int start, ushort length)
        {
            Kind = kind;
            Start = start;
            Length = length;
        }

        /// <summary>
        /// Returns the text covered by this token without allocating.
        /// </summary>
        /// <param name="source">The source text the token was produced from.</param>
        /// <returns>A read-only span over the token's characters.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The token's range does not fit within <paramref name="source"/>.
        /// </exception>
        public ReadOnlySpan<char> GetText(ReadOnlySpan<char> source) => source.Slice(Start, Length);
    }
}
