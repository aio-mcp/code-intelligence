using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Tokenisation
{
    /// <summary>
    /// Holds the current immutable <see cref="SyntaxSnapshot"/> used by the tokeniser.
    /// </summary>
    /// <remarks>
    /// Optimisations and concurrency: registration is not on the hot path and replaces a copied
    /// snapshot under a lock, publishing it with a volatile write. Tokenisers read a snapshot without
    /// locking or allocating. Rules are deduplicated and string/comment prefixes are sorted
    /// longest-first so more specific syntax wins during matching.
    /// </remarks>
    /// <example>
    /// <code>
    /// // Plugins do not call this directly; SyntaxRegistration forwards registrations here.
    /// SyntaxRegistry.RegisterKeyword("function", TokenKind.KeywordFunction);
    /// SyntaxRegistry.RegisterStringType('"');
    /// </code>
    /// </example>
    internal static class SyntaxRegistry
    {
        /// <summary>Synchronizes concurrent syntax registrations.</summary>
        private static readonly object Gate = new();

        /// <summary>The latest published syntax snapshot; replaced on each registration.</summary>
        private static SyntaxSnapshot s_snapshot = SyntaxSnapshot.Default;

        /// <summary>
        /// Returns the current syntax snapshot without locking or allocating.
        /// </summary>
        /// <returns>The current immutable syntax snapshot.</returns>
        internal static SyntaxSnapshot Snapshot() => Volatile.Read(ref s_snapshot);

        /// <summary>
        /// Adds or replaces a keyword mapping and publishes a new snapshot.
        /// </summary>
        /// <param name="keyword">The exact, case-sensitive keyword text.</param>
        /// <param name="kind">The token kind emitted for the keyword.</param>
        internal static void RegisterKeyword(string keyword, TokenKind kind)
        {
            lock (Gate)
            {
                var current = s_snapshot;
                var keywords = new Dictionary<string, TokenKind>(current.Keywords.Count + 1, StringComparer.Ordinal);

                foreach (var pair in current.Keywords)
                {
                    keywords[pair.Key] = pair.Value;
                }

                keywords[keyword] = kind;
                Volatile.Write(ref s_snapshot, current.With(keywords: keywords));
            }
        }

        /// <summary>
        /// Adds a single-character string delimiter and publishes a new snapshot.
        /// </summary>
        /// <param name="delimiter">The delimiter character to register.</param>
        internal static void RegisterStringType(char delimiter)
        {
            lock (Gate)
            {
                var current = s_snapshot;
                if (Array.IndexOf(current.StringTypes, delimiter) >= 0)
                {
                    return;
                }

                var next = new char[current.StringTypes.Length + 1];
                Array.Copy(current.StringTypes, next, current.StringTypes.Length);
                next[^1] = delimiter;
                Volatile.Write(ref s_snapshot, current.With(stringTypes: next));
            }
        }

        /// <summary>
        /// Adds or replaces a prefixed string rule and publishes a new snapshot.
        /// </summary>
        /// <param name="prefix">The prefix including its opening delimiter.</param>
        /// <param name="reader">The optional custom reader for the literal.</param>
        internal static void RegisterCustomStringReader(string prefix, CustomStringReader? reader)
        {
            lock (Gate)
            {
                var current = s_snapshot;
                var existing = current.StringPrefixes;
                var next = new StringPrefixRule[existing.Length + 1];
                var write = 0;
                var replaced = false;

                for (var i = 0; i < existing.Length; i++)
                {
                    if (string.Equals(existing[i].Prefix, prefix, StringComparison.Ordinal))
                    {
                        next[write++] = new StringPrefixRule(prefix, reader);
                        replaced = true;
                    }
                    else
                    {
                        next[write++] = existing[i];
                    }
                }

                if (!replaced)
                {
                    next[write++] = new StringPrefixRule(prefix, reader);
                }

                if (write != next.Length)
                {
                    Array.Resize(ref next, write);
                }

                Array.Sort(next, static (left, right) => right.Prefix.Length.CompareTo(left.Prefix.Length));
                Volatile.Write(ref s_snapshot, current.With(stringPrefixes: next));
            }
        }

        /// <summary>
        /// Adds a line-comment rule and publishes a new snapshot.
        /// </summary>
        /// <param name="prefix">The line-comment prefix, such as <c>#</c> or <c>--</c>.</param>
        internal static void RegisterLineComment(string prefix)
        {
            lock (Gate)
            {
                var current = s_snapshot;
                var existing = current.LineComments;

                for (var i = 0; i < existing.Length; i++)
                {
                    if (string.Equals(existing[i].Prefix, prefix, StringComparison.Ordinal))
                    {
                        return;
                    }
                }

                var next = new LineCommentRule[existing.Length + 1];
                Array.Copy(existing, next, existing.Length);
                next[^1] = new LineCommentRule(prefix, TokenKind.LineComment);
                Array.Sort(next, static (left, right) => right.Prefix.Length.CompareTo(left.Prefix.Length));
                Volatile.Write(ref s_snapshot, current.With(lineComments: next));
            }
        }

        /// <summary>
        /// Adds or replaces a block-comment rule and publishes a new snapshot.
        /// </summary>
        /// <param name="open">The block-comment opening text.</param>
        /// <param name="close">The block-comment closing text.</param>
        internal static void RegisterBlockComment(string open, string close)
        {
            lock (Gate)
            {
                var current = s_snapshot;
                var existing = current.BlockComments;
                var next = new BlockCommentRule[existing.Length + 1];
                var write = 0;
                var replaced = false;

                for (var i = 0; i < existing.Length; i++)
                {
                    if (string.Equals(existing[i].Open, open, StringComparison.Ordinal))
                    {
                        next[write++] = new BlockCommentRule(open, close);
                        replaced = true;
                    }
                    else
                    {
                        next[write++] = existing[i];
                    }
                }

                if (!replaced)
                {
                    next[write++] = new BlockCommentRule(open, close);
                }

                if (write != next.Length)
                {
                    Array.Resize(ref next, write);
                }

                Array.Sort(next, static (left, right) => right.Open.Length.CompareTo(left.Open.Length));
                Volatile.Write(ref s_snapshot, current.With(blockComments: next));
            }
        }
    }
}
