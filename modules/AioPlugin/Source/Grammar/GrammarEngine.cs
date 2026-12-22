using System.Buffers;
using System.Collections.Generic;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;
using Token = AioMcp.Plugins.CodeIntelligence.Tokenisation.Token;

namespace AioMcp.Plugins.CodeIntelligence.Grammar
{
    /// <summary>
    /// Hidden grammar rule engine that compiles registered rules and parses token streams.
    /// </summary>
    /// <remarks>
    /// Registration is not on the parse hot path and rebuilds the immutable compiled grammar lazily.
    /// Parsing rents token buffers, grammar capture stacks and child-node stacks from
    /// <see cref="ArrayPool{T}"/> and evaluates compiled rules through a switch table keyed by opcode
    /// and first-token dispatch buckets.
    /// </remarks>
    internal sealed class GrammarEngine : IGrammarEngine
    {
        private readonly object _gate = new();
        private readonly List<GrammarRule> _rules = [];
        private CompiledGrammar? _compiled;

        /// <inheritdoc />
        public void Register(GrammarRule rule)
        {
            System.ArgumentNullException.ThrowIfNull(rule);
            lock (_gate)
            {
                _rules.Add(rule);
                _compiled = null;
            }
        }

        /// <inheritdoc />
        public GrammarParseResult Parse(ReadOnlySpan<char> source)
        {
            var grammar = GetCompiled();
            if (grammar.RootRules.Length == 0)
            {
                return GrammarParseResult.Failure("No grammar rules are registered.", 0, 0, 0, 0);
            }

            var tokenBuffer = ArrayPool<Token>.Shared.Rent(64);
            try
            {
                var tokenCount = Tokenize(source, ref tokenBuffer);
                var state = new GrammarParseState(tokenBuffer, tokenCount, source);
                try
                {
                    var rootStart = tokenCount > 0 ? tokenBuffer[0].Start : 0;
                    if (tokenCount > 0)
                    {
                        var candidates = grammar.TriggerBuckets[(byte)tokenBuffer[0].Kind];
                        if (TryRoots(grammar, candidates, ref state, out var result))
                        {
                            return result;
                        }

                        if (TryRoots(grammar, grammar.RootRules, ref state, out result))
                        {
                            return result;
                        }
                    }
                    else if (TryRoots(grammar, grammar.RootRules, ref state, out var emptyResult))
                    {
                        return emptyResult;
                    }

                    return GrammarParseResult.Failure(
                        "No grammar rule matched the token stream.",
                        rootStart,
                        rootStart,
                        tokenCount,
                        0);
                }
                finally
                {
                    state.Dispose();
                }
            }
            finally
            {
                ArrayPool<Token>.Shared.Return(tokenBuffer);
            }
        }

        private static bool TryRoots(
            CompiledGrammar grammar,
            int[] roots,
            ref GrammarParseState state,
            out GrammarParseResult result)
        {
            for (var i = 0; i < roots.Length; i++)
            {
                state.Position = 0;
                state.CaptureCount = 0;
                state.NodeCount = 0;
                state.Depth = 0;
                if (!GrammarEvaluator.TryParse(grammar, roots[i], ref state, out var node))
                {
                    continue;
                }

                var start = state.TokenCount > 0 ? state.GetToken(0).Start : 0;
                var end = state.Position > 0
                    ? state.GetToken(state.Position - 1).Start + state.GetToken(state.Position - 1).Length
                    : start;
                result = GrammarParseResult.Ok(node, start, end, state.TokenCount, state.Position);
                return true;
            }

            result = GrammarParseResult.Failure("No grammar rule matched the token stream.", 0, 0, state.TokenCount, 0);
            return false;
        }

        private static int Tokenize(ReadOnlySpan<char> source, ref Token[] buffer)
        {
            var context = Tokenizer.CreateContext(source);
            var count = 0;
            while (context.TryRead(out var token))
            {
                if (token.Kind is TokenKind.LineComment or TokenKind.BlockComment or TokenKind.DocumentationComment)
                {
                    continue;
                }

                if (count == buffer.Length)
                {
                    var next = ArrayPool<Token>.Shared.Rent(buffer.Length * 2);
                    System.Array.Copy(buffer, next, buffer.Length);
                    ArrayPool<Token>.Shared.Return(buffer);
                    buffer = next;
                }

                buffer[count++] = token;
            }

            return count;
        }

        private CompiledGrammar GetCompiled()
        {
            lock (_gate)
            {
                return _compiled ??= GrammarCompiler.Compile(_rules);
            }
        }
    }
}
