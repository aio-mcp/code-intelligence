using System.Collections.Generic;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Tokenisation
{
    /// <summary>
    /// Stack-only scanner state for yielding tokens from a source span one at a time.
    /// </summary>
    /// <remarks>
    /// Optimisations: this is a <see langword="ref struct"/> so it cannot escape to the heap. It captures
    /// a keyword snapshot and a dictionary alternate lookup over character spans, so keyword matching does
    /// not allocate. Strings, line and block comments, and documentation comments are handled by a
    /// single-pass scanner. Tokens longer than <see cref="ushort.MaxValue"/> characters are split into
    /// chunks using the pending-token fields so their length never truncates.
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

        /// <summary>Span-based alternate lookup over the keyword snapshot captured by this context.</summary>
        private readonly Dictionary<string, TokenKind>.AlternateLookup<ReadOnlySpan<char>> _keywords;

        /// <summary>The current scan offset in <see cref="_source"/>.</summary>
        private int _position;

        /// <summary>The end offset of a token whose remaining chunks are still pending.</summary>
        private int _pendingEnd;

        /// <summary>The kind of a token whose remaining chunks are still pending.</summary>
        private TokenKind _pendingKind;

        /// <summary>
        /// Initializes scanner state over <paramref name="source"/> using the supplied keyword snapshot.
        /// </summary>
        /// <param name="source">The source text to scan.</param>
        /// <param name="keywords">The keyword snapshot used for identifier classification.</param>
        internal TokenizerContext(ReadOnlySpan<char> source, Dictionary<string, TokenKind> keywords)
        {
            _source = source;
            _keywords = keywords.GetAlternateLookup<ReadOnlySpan<char>>();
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

            if (c == '/' && i + 1 < length)
            {
                var next = source[i + 1];

                if (next == '/')
                {
                    var isDocumentation = i + 2 < length && (source[i + 2] == '/' || source[i + 2] == '!');
                    i += 2;

                    while (i < length && source[i] != '\n' && source[i] != '\r')
                    {
                        i++;
                    }

                    return isDocumentation ? TokenKind.DocumentationComment : TokenKind.LineComment;
                }

                if (next == '*')
                {
                    var isDocumentation = i + 2 < length
                        && source[i + 2] == '*'
                        && !(i + 3 < length && source[i + 3] == '/');
                    i += 2;

                    while (i < length)
                    {
                        if (source[i] == '*' && i + 1 < length && source[i + 1] == '/')
                        {
                            i += 2;
                            break;
                        }

                        i++;
                    }

                    return isDocumentation ? TokenKind.DocumentationComment : TokenKind.BlockComment;
                }
            }

            if (TryReadString(ref i, out var stringKind))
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
        /// Detects and consumes character, template, verbatim, quoted, and raw string literals.
        /// </summary>
        /// <param name="index">The scan offset; advanced past the literal when detected.</param>
        /// <param name="kind">Receives the string or character token kind when detected.</param>
        /// <returns><see langword="true"/> if a string or character literal starts at <paramref name="index"/>.</returns>
        private bool TryReadString(ref int index, out TokenKind kind)
        {
            var source = _source;
            var length = source.Length;
            var c = source[index];

            if (c == '\'')
            {
                index++;

                while (index < length)
                {
                    var ch = source[index];

                    if (ch == '\\')
                    {
                        index += index + 1 < length ? 2 : 1;
                        continue;
                    }

                    if (ch == '\'')
                    {
                        index++;
                        break;
                    }

                    if (ch == '\n' || ch == '\r')
                    {
                        break;
                    }

                    index++;
                }

                kind = TokenKind.Character;
                return true;
            }

            if (c == '`')
            {
                index++;

                while (index < length)
                {
                    var ch = source[index];

                    if (ch == '\\')
                    {
                        index += index + 1 < length ? 2 : 1;
                        continue;
                    }

                    index++;

                    if (ch == '`')
                    {
                        break;
                    }
                }

                kind = TokenKind.String;
                return true;
            }

            var verbatim = false;
            var quoteIndex = index;

            if (c == '"')
            {
                quoteIndex = index;
            }
            else if (c == '@' || c == '$')
            {
                var prefix = index;

                while (prefix < length && (source[prefix] == '@' || source[prefix] == '$'))
                {
                    if (source[prefix] == '@')
                    {
                        verbatim = true;
                    }

                    prefix++;
                }

                if (prefix >= length || source[prefix] != '"')
                {
                    kind = default;
                    return false;
                }

                quoteIndex = prefix;
            }
            else
            {
                kind = default;
                return false;
            }

            var quoteRun = 0;
            while (quoteIndex + quoteRun < length && source[quoteIndex + quoteRun] == '"')
            {
                quoteRun++;
            }

            if (quoteRun >= 3)
            {
                index = quoteIndex + quoteRun;

                while (index < length)
                {
                    if (source[index] == '"')
                    {
                        var runStart = index;

                        while (index < length && source[index] == '"')
                        {
                            index++;
                        }

                        if (index - runStart >= quoteRun)
                        {
                            index = runStart + quoteRun;
                            break;
                        }
                    }
                    else
                    {
                        index++;
                    }
                }

                kind = TokenKind.String;
                return true;
            }

            index = quoteIndex + 1;

            while (index < length)
            {
                var ch = source[index];

                if (verbatim)
                {
                    if (ch == '"')
                    {
                        if (index + 1 < length && source[index + 1] == '"')
                        {
                            index += 2;
                            continue;
                        }

                        index++;
                        break;
                    }

                    index++;
                    continue;
                }

                if (ch == '\\')
                {
                    index += index + 1 < length ? 2 : 1;
                    continue;
                }

                if (ch == '"')
                {
                    index++;
                    break;
                }

                if (ch == '\n' || ch == '\r')
                {
                    break;
                }

                index++;
            }

            kind = TokenKind.String;
            return true;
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
