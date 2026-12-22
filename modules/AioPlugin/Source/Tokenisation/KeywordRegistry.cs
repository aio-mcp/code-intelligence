using System.Collections.Generic;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Tokenisation
{
    /// <summary>
    /// Holds the current keyword-to-token-kind snapshot used by the tokeniser.
    /// </summary>
    /// <remarks>
    /// Optimisations and concurrency: registration is not on the hot path and replaces a copied dictionary
    /// under a lock, publishing the new instance with a volatile write. Tokenisers read a snapshot without
    /// locking or allocating, and match identifiers using an ordinal span lookup. Keyword matching is
    /// case-sensitive.
    /// </remarks>
    /// <example>
    /// <code>
    /// // Plugins do not call this directly; SyntaxMediator.On forwards to Register.
    /// KeywordRegistry.Register("function", TokenKind.KeywordFunction);
    /// </code>
    /// </example>
    internal static class KeywordRegistry
    {
        /// <summary>Synchronises concurrent registrations.</summary>
        private static readonly object Gate = new();

        /// <summary>The latest published keyword snapshot; replaced on each registration.</summary>
        private static Dictionary<string, TokenKind> s_keywords = new(StringComparer.Ordinal);

        /// <summary>
        /// Returns the current keyword snapshot without locking or allocating.
        /// </summary>
        /// <returns>The current keyword dictionary snapshot.</returns>
        internal static Dictionary<string, TokenKind> Snapshot() => Volatile.Read(ref s_keywords);

        /// <summary>
        /// Adds or replaces a keyword mapping and publishes a new snapshot.
        /// </summary>
        /// <param name="keyword">The exact, case-sensitive keyword text.</param>
        /// <param name="kind">The token kind emitted for the keyword.</param>
        /// <remarks>
        /// Registration allocates a copy of the dictionary; tokenisation itself remains allocation-free.
        /// </remarks>
        internal static void Register(string keyword, TokenKind kind)
        {
            lock (Gate)
            {
                var current = s_keywords;
                var next = new Dictionary<string, TokenKind>(current.Count + 1, StringComparer.Ordinal);

                foreach (var pair in current)
                {
                    next[pair.Key] = pair.Value;
                }

                next[keyword] = kind;
                Volatile.Write(ref s_keywords, next);
            }
        }
    }
}
