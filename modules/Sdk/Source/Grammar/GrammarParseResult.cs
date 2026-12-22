using System;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Grammar
{
    /// <summary>
    /// Result of executing a registered grammar rule against a source token stream.
    /// </summary>
    /// <remarks>
    /// A result either contains the root <see cref="AstNode"/> produced by a matching rule or an error
    /// describing why no registered rule matched. Token counts describe the filtered token stream
    /// (comments are skipped as trivia during grammar parsing).
    /// </remarks>
    /// <example>
    /// <code>
    /// GrammarParseResult result = engine.Parse(source);
    /// if (result.Success)
    /// {
    ///     Console.WriteLine(result.Root!.Kind);
    /// }
    /// </code>
    /// </example>
    public sealed class GrammarParseResult
    {
        /// <summary>Initializes a parse result.</summary>
        /// <param name="success">Whether a rule matched.</param>
        /// <param name="root">The produced AST root node.</param>
        /// <param name="start">The inclusive source offset where the match started.</param>
        /// <param name="end">The exclusive source offset where the match ended.</param>
        /// <param name="tokenCount">The number of filtered tokens in the stream.</param>
        /// <param name="consumedTokens">The number of tokens consumed by the match.</param>
        /// <param name="error">An error when parsing failed.</param>
        internal GrammarParseResult(
            bool success,
            AstNode? root,
            int start,
            int end,
            int tokenCount,
            int consumedTokens,
            string? error)
        {
            Success = success;
            Root = root;
            Start = start;
            End = end;
            TokenCount = tokenCount;
            ConsumedTokens = consumedTokens;
            Error = error;
        }

        /// <summary>Gets whether a rule matched successfully.</summary>
        public bool Success { get; }

        /// <summary>Gets the produced AST root node, or <see langword="null"/> on failure or an empty match.</summary>
        public AstNode? Root { get; }

        /// <summary>Gets the inclusive source character offset where the match started.</summary>
        public int Start { get; }

        /// <summary>Gets the exclusive source character offset where the match ended.</summary>
        public int End { get; }

        /// <summary>Gets the source character length consumed by the match.</summary>
        public int Length => End - Start;

        /// <summary>Gets the number of filtered tokens in the source stream.</summary>
        public int TokenCount { get; }

        /// <summary>Gets the number of tokens consumed by the match.</summary>
        public int ConsumedTokens { get; }

        /// <summary>Gets the number of tokens left unconsumed after the match.</summary>
        public int RemainingTokens => TokenCount - ConsumedTokens;

        /// <summary>Gets the error message when parsing failed.</summary>
        public string? Error { get; }

        /// <summary>
        /// Returns the source text covered by the match without allocating.
        /// </summary>
        /// <param name="source">The parsed source text.</param>
        /// <returns>A read-only span over the matched source range.</returns>
        public ReadOnlySpan<char> GetText(ReadOnlySpan<char> source) => source.Slice(Start, Length);

        /// <summary>Creates a successful parse result.</summary>
        /// <param name="root">The produced AST root node.</param>
        /// <param name="start">The inclusive source start offset.</param>
        /// <param name="end">The exclusive source end offset.</param>
        /// <param name="tokenCount">The filtered token count.</param>
        /// <param name="consumedTokens">The number of consumed tokens.</param>
        /// <returns>A successful result.</returns>
        internal static GrammarParseResult Ok(
            AstNode? root,
            int start,
            int end,
            int tokenCount,
            int consumedTokens) =>
            new(true, root, start, end, tokenCount, consumedTokens, null);

        /// <summary>Creates a failed parse result.</summary>
        /// <param name="error">The failure description.</param>
        /// <param name="start">The inclusive source start offset.</param>
        /// <param name="end">The exclusive source end offset.</param>
        /// <param name="tokenCount">The filtered token count.</param>
        /// <param name="consumedTokens">The number of tokens consumed before failure.</param>
        /// <returns>A failed result.</returns>
        internal static GrammarParseResult Failure(
            string error,
            int start,
            int end,
            int tokenCount,
            int consumedTokens) =>
            new(false, null, start, end, tokenCount, consumedTokens, error);
    }
}
