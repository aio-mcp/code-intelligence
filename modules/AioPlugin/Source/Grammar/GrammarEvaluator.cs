using System.Collections.Generic;
using System.Collections.ObjectModel;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;
using Token = AioMcp.Plugins.CodeIntelligence.Tokenisation.Token;

namespace AioMcp.Plugins.CodeIntelligence.Grammar
{
    /// <summary>Evaluates compiled grammar rules through an arena-backed switch-table interpreter.</summary>
    internal static class GrammarEvaluator
    {
        private const int MaxDepth = 512;

        private static readonly IReadOnlyDictionary<string, AstNode> EmptyFields =
            new ReadOnlyDictionary<string, AstNode>(new Dictionary<string, AstNode>(System.StringComparer.Ordinal));

        private static readonly string[] TokenKindNames = CreateTokenKindNames();

        internal static bool TryParse(
            CompiledGrammar grammar,
            int ruleIndex,
            ref GrammarParseState state,
            out AstNode? node)
        {
            node = null;
            if (state.Depth >= MaxDepth)
            {
                return false;
            }

            var rule = grammar.Rules[ruleIndex];
            var startPosition = state.Position;
            var captureMark = state.CaptureCount;
            var nodeMark = state.NodeCount;
            state.Depth++;
            var success = false;
            AstNode? directNode = null;
            TokenKind? matchedTokenKind = null;

            switch (rule.Op)
            {
                case GrammarOp.Empty:
                    success = true;
                    break;
                case GrammarOp.EndOfInput:
                    success = state.Position >= state.TokenCount;
                    break;
                case GrammarOp.AnyToken:
                case GrammarOp.TokenKind:
                case GrammarOp.TokenKinds:
                case GrammarOp.TokenKindText:
                case GrammarOp.TokenText:
                case GrammarOp.Character:
                    if (state.Position < state.TokenCount && TokenMatches(rule, state.GetToken(state.Position), state.Source))
                    {
                        var token = state.GetToken(state.Position++);
                        matchedTokenKind = token.Kind;
                        success = true;
                        if (rule.Builder is null && rule.NodeKind is null)
                        {
                            directNode = CreateTokenNode(token);
                        }
                    }

                    break;
                case GrammarOp.Sequence:
                    success = true;
                    if (rule.Items is not null)
                    {
                        for (var i = 0; i < rule.Items.Length; i++)
                        {
                            if (!TryParse(grammar, rule.Items[i], ref state, out var child))
                            {
                                success = false;
                                break;
                            }

                            if (child is not null)
                            {
                                state.PushNode(child);
                            }
                        }
                    }

                    break;
                case GrammarOp.Choice:
                    success = false;
                    if (rule.Items is not null)
                    {
                        for (var i = 0; i < rule.Items.Length; i++)
                        {
                            var position = state.Position;
                            var captures = state.CaptureCount;
                            var nodes = state.NodeCount;
                            if (TryParse(grammar, rule.Items[i], ref state, out var chosen))
                            {
                                success = true;
                                directNode = chosen;
                                break;
                            }

                            state.Position = position;
                            state.CaptureCount = captures;
                            state.NodeCount = nodes;
                        }
                    }

                    break;
                case GrammarOp.Optional:
                    var optionalPosition = state.Position;
                    var optionalCaptures = state.CaptureCount;
                    var optionalNodes = state.NodeCount;
                    if (TryParse(grammar, rule.First, ref state, out var optionalNode))
                    {
                        success = true;
                        directNode = optionalNode;
                    }
                    else
                    {
                        state.Position = optionalPosition;
                        state.CaptureCount = optionalCaptures;
                        state.NodeCount = optionalNodes;
                        success = true;
                        directNode = null;
                    }

                    break;
                case GrammarOp.ZeroOrMore:
                case GrammarOp.OneOrMore:
                case GrammarOp.Repeat:
                    var min = rule.Op == GrammarOp.ZeroOrMore ? 0 : rule.Op == GrammarOp.OneOrMore ? 1 : rule.Min;
                    var max = rule.Op == GrammarOp.Repeat ? rule.Max : -1;
                    var count = 0;
                    success = true;
                    while (max < 0 || count < max)
                    {
                        var beforePosition = state.Position;
                        var beforeCaptures = state.CaptureCount;
                        var beforeNodes = state.NodeCount;
                        if (!TryParse(grammar, rule.First, ref state, out var repeated))
                        {
                            state.Position = beforePosition;
                            state.CaptureCount = beforeCaptures;
                            state.NodeCount = beforeNodes;
                            break;
                        }

                        if (repeated is not null)
                        {
                            state.PushNode(repeated);
                        }

                        count++;
                        if (state.Position == beforePosition)
                        {
                            break;
                        }
                    }

                    if (count < min)
                    {
                        success = false;
                    }

                    break;
                case GrammarOp.Not:
                    var notPosition = state.Position;
                    var notCaptures = state.CaptureCount;
                    var notNodes = state.NodeCount;
                    var notMatched = TryParse(grammar, rule.First, ref state, out _);
                    state.Position = notPosition;
                    state.CaptureCount = notCaptures;
                    state.NodeCount = notNodes;
                    success = !notMatched;
                    break;
                case GrammarOp.Lookahead:
                    var lookPosition = state.Position;
                    var lookCaptures = state.CaptureCount;
                    var lookNodes = state.NodeCount;
                    var lookMatched = TryParse(grammar, rule.First, ref state, out var lookNode);
                    state.Position = lookPosition;
                    state.CaptureCount = lookCaptures;
                    state.NodeCount = lookNodes;
                    success = lookMatched;
                    directNode = lookMatched ? lookNode : null;
                    break;
                case GrammarOp.Ref:
                    success = TryParse(grammar, rule.First, ref state, out directNode);
                    break;
                case GrammarOp.Alias:
                    success = TryParse(grammar, rule.First, ref state, out var aliasNode);
                    if (success && aliasNode is not null)
                    {
                        state.PushCapture(rule.Alias!, aliasNode);
                    }

                    directNode = aliasNode;
                    break;
            }

            if (!success)
            {
                state.Position = startPosition;
                state.CaptureCount = captureMark;
                state.NodeCount = nodeMark;
                state.Depth--;
                return false;
            }

            var endPosition = state.Position;
            var startOffset = GetStartOffset(state, startPosition);
            var endOffset = GetEndOffset(state, startPosition, endPosition, startOffset);
            var childCount = state.NodeCount - nodeMark;
            IReadOnlyList<AstNode> children;
            if (childCount == 0 && directNode is null)
            {
                children = System.Array.Empty<AstNode>();
            }
            else if (childCount == 0)
            {
                children = [directNode!];
            }
            else
            {
                var array = new AstNode[childCount + (directNode is null ? 0 : 1)];
                for (var i = 0; i < childCount; i++)
                {
                    array[i] = state.GetNode(nodeMark + i)!;
                }

                if (directNode is not null)
                {
                    array[childCount] = directNode;
                }

                children = array;
            }

            IReadOnlyDictionary<string, AstNode> fields = EmptyFields;
            var isNodeBoundary = rule.Builder is not null || rule.NodeKind is not null;
            if (isNodeBoundary && state.CaptureCount > captureMark)
            {
                var dictionary = new Dictionary<string, AstNode>(state.CaptureCount - captureMark, System.StringComparer.Ordinal);
                for (var i = captureMark; i < state.CaptureCount; i++)
                {
                    var capture = state.GetCapture(i);
                    dictionary[capture.Alias] = capture.Node;
                }

                fields = dictionary;
            }

            if (isNodeBoundary)
            {
                state.CaptureCount = captureMark;
            }

            state.NodeCount = nodeMark;

            AstNode? result;
            if (rule.Builder is not null)
            {
                var context = new AstParserContext(
                    state.Source,
                    rule.NodeKind,
                    startOffset,
                    endOffset,
                    startPosition,
                    endPosition,
                    children,
                    matchedTokenKind,
                    rule.NodeType);
                result = rule.Builder(context, fields);
                if (result is null)
                {
                    state.Position = startPosition;
                    state.CaptureCount = captureMark;
                    state.NodeCount = nodeMark;
                    state.Depth--;
                    return false;
                }
            }
            else if (rule.NodeKind is not null)
            {
                result = new AstNode(rule.NodeKind, startOffset, endOffset, children, fields, matchedTokenKind, rule.NodeType);
            }
            else if (directNode is not null)
            {
                result = directNode;
            }
            else if (rule.Op == GrammarOp.Sequence)
            {
                result = children.Count switch
                {
                    0 => null,
                    1 => children[0],
                    _ => new AstNode("Sequence", startOffset, endOffset, children)
                };
            }
            else if (rule.Op is GrammarOp.ZeroOrMore or GrammarOp.OneOrMore or GrammarOp.Repeat)
            {
                result = children.Count switch
                {
                    0 => null,
                    1 => children[0],
                    _ => new AstNode("Many", startOffset, endOffset, children)
                };
            }
            else
            {
                result = null;
            }

            node = result;
            state.Depth--;
            return true;
        }

        private static bool TokenMatches(CompiledRule rule, Token token, ReadOnlySpan<char> source)
        {
            switch (rule.Op)
            {
                case GrammarOp.AnyToken:
                    return true;
                case GrammarOp.TokenKind:
                    return token.Kind == rule.Kind;
                case GrammarOp.TokenKinds:
                    return rule.Kinds is not null && System.Array.IndexOf(rule.Kinds, token.Kind) >= 0;
                case GrammarOp.TokenKindText:
                    return token.Kind == rule.Kind && token.GetText(source).SequenceEqual(rule.Text!.AsSpan());
                case GrammarOp.TokenText:
                    return token.GetText(source).SequenceEqual(rule.Text!.AsSpan());
                case GrammarOp.Character:
                    return token.Length == 1 && source[token.Start] == rule.Character;
                default:
                    return false;
            }
        }

        private static AstNode CreateTokenNode(Token token) =>
            new(TokenKindNames[(byte)token.Kind], token.Start, token.Start + token.Length, tokenKind: token.Kind);

        private static int GetStartOffset(GrammarParseState state, int startPosition) =>
            startPosition < state.TokenCount ? state.GetToken(startPosition).Start : state.Source.Length;

        private static int GetEndOffset(GrammarParseState state, int startPosition, int endPosition, int fallback)
        {
            if (endPosition > startPosition)
            {
                var last = state.GetToken(endPosition - 1);
                return last.Start + last.Length;
            }

            return fallback;
        }

        private static string[] CreateTokenKindNames()
        {
            var names = new string[256];
            var fallback = TokenKind.None.ToString();
            for (var i = 0; i < names.Length; i++)
            {
                names[i] = fallback;
            }

            foreach (var kind in System.Enum.GetValues<TokenKind>())
            {
                names[(byte)kind] = kind.ToString();
            }

            return names;
        }
    }
}
