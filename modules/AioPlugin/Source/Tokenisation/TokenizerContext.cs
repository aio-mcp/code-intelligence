using System.Collections.Generic;
using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Tokenisation
{
    /// <summary>
    /// Stack-only scanner state for yielding tokens from a source span one at a time.
    /// </summary>
    /// <remarks>
    /// Optimisations: this is a <see langword="ref struct"/> so it cannot escape to the heap. It captures
    /// an immutable syntax snapshot and a keyword alternate lookup over character spans, so matching does
    /// not allocate. Comment, string-delimiter, and custom-prefix matching use snapshot arrays with
    /// longest-prefix ordering. Tokens longer than <see cref="ushort.MaxValue"/> characters are split
    /// into chunks using the pending-token fields so their length never truncates.
    /// </remarks>
    /// <example>
    /// <code>
    /// var context = Tokenizer.CreateContext(source);
    /// while (context.TryRead(out var token))
    /// {
    ///     var text = token.GetText(source);
    /// }
    /// </code>
    /// </example>
    internal ref struct TokenizerContext
    {
        /// <summary>The source text being scanned.</summary>
        private readonly ReadOnlySpan<char> _source;

        /// <summary>The syntax snapshot captured when the context was created.</summary>
        private readonly SyntaxSnapshot _syntax;

        /// <summary>Span-based alternate lookup over the snapshot's keyword map.</summary>
        private readonly Dictionary<string, TokenKind>.AlternateLookup<ReadOnlySpan<char>> _keywords;

        /// <summary>The current scan offset in <see cref="_source"/>.</summary>
        private int _position;

        /// <summary>The end offset of a token whose remaining chunks are still pending.</summary>
        private int _pendingEnd;

        /// <summary>The kind of a token whose remaining chunks are still pending.</summary>
        private TokenKind _pendingKind;

        /// <summary>
        /// Initializes scanner state over <paramref name="source"/> using the supplied syntax snapshot.
        /// </summary>
        /// <param name="source">The source text to scan.</param>
        /// <param name="syntax">The immutable syntax rules captured for this scan.</param>
        internal TokenizerContext(ReadOnlySpan<char> source, SyntaxSnapshot syntax)
        {
            _source = source;
            _syntax = syntax;
            _keywords = syntax.Keywords.GetAlternateLookup<ReadOnlySpan<char>>();
            _position = 0;
            _pendingEnd = 0;
            _pendingKind = TokenKind.None;
        }

        /// <summary>
        /// Reads the next token from the source, skipping whitespace between tokens.
        /// </summary>
        /// <param name="token">Receives the next token when the method returns <see langword="true"/>.</param>
        /// <returns>
        /// <see langword="true"/> if a token was read; <see langword="false"/> when the source is exhausted.
        /// </returns>
        /// <example>
        /// <code>
        /// if (context.TryRead(out var token))
        /// {
        ///     var isKeyword = token.Kind == TokenKind.KeywordFunction;
        /// }
        /// </code>
        /// </example>
        public bool TryRead(out Token token)
        {
            if (_pendingEnd > _position)
            {
                return EmitPending(out token);
            }

            var source = _source;
            var length = source.Length;
            var i = _position;

            while (i < length && char.IsWhiteSpace(source[i]))
            {
                i++;
            }

            if (i >= length)
            {
                _position = length;
                token = default;
                return false;
            }

            var start = i;
            var kind = Scan(source, ref i);
            token = Emit(kind, start, i);
            return true;
        }

        /// <summary>
        /// Creates a token for the scanned range, or the first chunk if it exceeds the length limit.
        /// </summary>
        /// <param name="kind">The token kind returned by the scanner.</param>
        /// <param name="start">The token's start offset.</param>
        /// <param name="end">The token's end offset.</param>
        /// <returns>The token to emit to the caller.</returns>
        private Token Emit(TokenKind kind, int start, int end)
        {
            var tokenLength = end - start;

            if (tokenLength > ushort.MaxValue)
            {
                _pendingKind = kind;
                _pendingEnd = end;
                _position = start + ushort.MaxValue;
                return new Token(kind, start, ushort.MaxValue);
            }

            _position = end;
            return new Token(kind, start, (ushort)tokenLength);
        }

        /// <summary>
        /// Emits the next chunk of a token that exceeded the maximum stored length.
        /// </summary>
        /// <param name="token">Receives the next chunk token.</param>
        /// <returns>Always <see langword="true"/> while a pending token exists.</returns>
        private bool EmitPending(out Token token)
        {
            var start = _position;
            var remaining = _pendingEnd - start;
            var chunk = remaining > ushort.MaxValue ? ushort.MaxValue : remaining;
            var kind = _pendingKind;

            _position = start + chunk;

            if (_position >= _pendingEnd)
            {
                _pendingEnd = 0;
                _pendingKind = TokenKind.None;
            }

            token = new Token(kind, start, (ushort)chunk);
            return true;
        }

        /// <summary>
        /// Scans one non-whitespace token starting at <paramref name="i"/>.
        /// </summary>
        /// <param name="source">The source text being scanned.</param>
        /// <param name="i">The scan offset; advanced to the end of the token.</param>
        /// <returns>The token kind for the scanned range.</returns>
        private TokenKind Scan(ReadOnlySpan<char> source, ref int i)
        {
            var length = source.Length;
            var c = source[i];

            var lineComments = _syntax.LineComments;
            for (var ruleIndex = 0; ruleIndex < lineComments.Length; ruleIndex++)
            {
                var rule = lineComments[ruleIndex];
                if (!StartsWith(source, i, rule.Prefix))
                {
                    continue;
                }

                i += rule.Prefix.Length;
                while (i < length && source[i] != '\n' && source[i] != '\r')
                {
                    i++;
                }

                return rule.Kind;
            }

            var blockComments = _syntax.BlockComments;
            for (var ruleIndex = 0; ruleIndex < blockComments.Length; ruleIndex++)
            {
                var rule = blockComments[ruleIndex];
                if (!StartsWith(source, i, rule.Open))
                {
                    continue;
                }

                var openEnd = i + rule.Open.Length;
                var isDocumentation = rule.Open == "/*"
                    && openEnd < length
                    && source[openEnd] == '*'
                    && !(openEnd + 1 < length && source[openEnd + 1] == '/');
                i = openEnd;

                while (i < length)
                {
                    if (StartsWith(source, i, rule.Close))
                    {
                        i += rule.Close.Length;
                        break;
                    }

                    i++;
                }

                return isDocumentation ? TokenKind.DocumentationComment : TokenKind.BlockComment;
            }

            if (TryReadString(source, ref i, out var stringKind))
            {
                return stringKind;
            }

            if (char.IsDigit(c) || (c == '.' && i + 1 < length && char.IsDigit(source[i + 1])))
            {
                i++;
                var previous = c;

                while (i < length)
                {
                    var ch = source[i];

                    if (char.IsLetterOrDigit(ch) || ch == '_')
                    {
                        previous = ch;
                        i++;
                        continue;
                    }

                    if (ch == '.' && i + 1 < length && char.IsDigit(source[i + 1]))
                    {
                        previous = ch;
                        i++;
                        continue;
                    }

                    if ((previous == 'e' || previous == 'E' || previous == 'p' || previous == 'P')
                        && (ch == '+' || ch == '-'))
                    {
                        previous = ch;
                        i++;
                        continue;
                    }

                    break;
                }

                return TokenKind.Number;
            }

            var wordStart = i;
            var escapedIdentifier = false;

            if (c == '@' && i + 1 < length && IsIdentifierStart(source[i + 1]))
            {
                escapedIdentifier = true;
                i++;
                c = source[i];
            }

            if (IsIdentifierStart(c))
            {
                i++;

                while (i < length && IsIdentifierPart(source[i]))
                {
                    i++;
                }

                if (!escapedIdentifier
                    && _keywords.TryGetValue(source.Slice(wordStart, i - wordStart), out var registeredKind))
                {
                    return registeredKind;
                }

                return TokenKind.Identifier;
            }

            i++;
            return IsPunctuation(c) ? TokenKind.Punctuation : TokenKind.Operator;
        }

        /// <summary>
        /// Detects and consumes registered string types and prefixed string literals.
        /// </summary>
        /// <param name="source">The source text being scanned.</param>
        /// <param name="index">The scan offset; advanced past the literal when detected.</param>
        /// <param name="kind">Receives the string or character token kind when detected.</param>
        /// <returns><see langword="true"/> if a string or character literal starts at <paramref name="index"/>.</returns>
        private bool TryReadString(ReadOnlySpan<char> source, ref int index, out TokenKind kind)
        {
            var length = source.Length;
            var prefixes = _syntax.StringPrefixes;

            for (var ruleIndex = 0; ruleIndex < prefixes.Length; ruleIndex++)
            {
                var rule = prefixes[ruleIndex];
                if (!StartsWith(source, index, rule.Prefix))
                {
                    continue;
                }

                var contentStart = index + rule.Prefix.Length;

                if (rule.Reader is not null)
                {
                    var customEnd = rule.Reader(source, contentStart);
                    if (customEnd >= contentStart && customEnd <= length)
                    {
                        index = customEnd;
                        kind = TokenKind.String;
                        return true;
                    }
                }

                index = ScanDelimitedString(source, contentStart, rule.Prefix[^1]);
                kind = TokenKind.String;
                return true;
            }

            var c = source[index];
            if (_syntax.StringTypes.AsSpan().IndexOf(c) < 0)
            {
                kind = default;
                return false;
            }

            if (c == '"')
            {
                var quoteRun = 0;
                while (index + quoteRun < length && source[index + quoteRun] == '"')
                {
                    quoteRun++;
                }

                if (quoteRun >= 3)
                {
                    index = ScanRawString(source, index + quoteRun, quoteRun);
                    kind = TokenKind.String;
                    return true;
                }
            }

            index = ScanDelimitedString(source, index + 1, c);
            kind = c == '\'' ? TokenKind.Character : TokenKind.String;
            return true;
        }

        /// <summary>
        /// Scans a standard escaped literal until its delimiter or an unescaped line break.
        /// </summary>
        /// <param name="source">The source text being scanned.</param>
        /// <param name="index">The index immediately after the opening delimiter or prefix.</param>
        /// <param name="delimiter">The closing delimiter character.</param>
        /// <returns>The exclusive end index of the literal.</returns>
        private static int ScanDelimitedString(ReadOnlySpan<char> source, int index, char delimiter)
        {
            var length = source.Length;
            var allowNewLines = delimiter == '`';

            while (index < length)
            {
                var ch = source[index];

                if (ch == '\\')
                {
                    index += index + 1 < length ? 2 : 1;
                    continue;
                }

                if (ch == delimiter)
                {
                    index++;
                    break;
                }

                if (!allowNewLines && (ch == '\n' || ch == '\r'))
                {
                    break;
                }

                index++;
            }

            return index;
        }

        /// <summary>
        /// Scans a raw string literal delimited by a run of quotes.
        /// </summary>
        /// <param name="source">The source text being scanned.</param>
        /// <param name="index">The index immediately after the opening quote run.</param>
        /// <param name="quoteCount">The number of quotes that opened the literal.</param>
        /// <returns>The exclusive end index of the literal, including its closing quote run.</returns>
        private static int ScanRawString(ReadOnlySpan<char> source, int index, int quoteCount)
        {
            var length = source.Length;

            while (index < length)
            {
                if (source[index] == '"')
                {
                    var runStart = index;
                    while (index < length && source[index] == '"')
                    {
                        index++;
                    }

                    if (index - runStart >= quoteCount)
                    {
                        return runStart + quoteCount;
                    }
                }
                else
                {
                    index++;
                }
            }

            return index;
        }

        /// <summary>
        /// Checks whether <paramref name="source"/> contains <paramref name="value"/> at an offset.
        /// </summary>
        /// <param name="source">The source text being scanned.</param>
        /// <param name="index">The zero-based offset to test.</param>
        /// <param name="value">The text to compare.</param>
        /// <returns><see langword="true"/> when the text matches exactly at <paramref name="index"/>.</returns>
        private static bool StartsWith(ReadOnlySpan<char> source, int index, string value)
        {
            var valueSpan = value.AsSpan();
            return index + valueSpan.Length <= source.Length
                && source.Slice(index, valueSpan.Length).SequenceEqual(valueSpan);
        }

        /// <summary>
        /// Determines whether a character can begin an identifier.
        /// </summary>
        /// <param name="c">The character to test.</param>
        /// <returns><see langword="true"/> if the character can start an identifier.</returns>
        private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_' || c == '$';

        /// <summary>
        /// Determines whether a character can continue an identifier.
        /// </summary>
        /// <param name="c">The character to test.</param>
        /// <returns><see langword="true"/> if the character can continue an identifier.</returns>
        private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$';

        /// <summary>
        /// Determines whether a character is classified as structural punctuation.
        /// </summary>
        /// <param name="c">The character to test.</param>
        /// <returns><see langword="true"/> for punctuation; <see langword="false"/> for operators.</returns>
        private static bool IsPunctuation(char c) =>
            c is '('
                or ')' or '{'
                or '}' or '[' or ']'
                or ',' or ';' or ':' or '.'
                or '\\' or '#' or '@' or '$'
                or '"' or '\'' or '`';
    }
}
