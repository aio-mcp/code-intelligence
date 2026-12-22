using System.Collections.Generic;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Grammar
{
    /// <summary>Compiled rule operations evaluated through a switch table.</summary>
    internal enum GrammarOp : byte
    {
        Empty,
        EndOfInput,
        AnyToken,
        TokenKind,
        TokenKinds,
        TokenKindText,
        TokenText,
        Character,
        Sequence,
        Choice,
        Optional,
        ZeroOrMore,
        OneOrMore,
        Repeat,
        Not,
        Lookahead,
        Ref,
        Alias
    }

    /// <summary>Flat compiled form of one declarative grammar rule, executing via an opcode switch.</summary>
    internal sealed class CompiledRule
    {
        internal GrammarOp Op;
        internal TokenKind Kind;
        internal TokenKind[]? Kinds;
        internal string? Text;
        internal char Character;
        internal int First;
        internal int[]? Items;
        internal int Min;
        internal int Max = -1;
        internal string? Alias;
        internal string? NodeKind;
        internal AstNodeType NodeType;
        internal AstNodeBuilder? Builder;
    }

    /// <summary>Immutable compiled grammar including first-token dispatch buckets.</summary>
    internal sealed class CompiledGrammar
    {
        internal CompiledGrammar(CompiledRule[] rules, int[] rootRules, int[][] triggerBuckets)
        {
            Rules = rules;
            RootRules = rootRules;
            TriggerBuckets = triggerBuckets;
        }

        internal CompiledRule[] Rules { get; }

        internal int[] RootRules { get; }

        internal int[][] TriggerBuckets { get; }
    }

    /// <summary>Compiles declarative rule graphs into flat rule arrays and first-token switch buckets.</summary>
    internal static class GrammarCompiler
    {
        internal static CompiledGrammar Compile(IReadOnlyList<GrammarRule> roots)
        {
            var compiler = new CompilerState(roots.Count);
            var rootIndexes = new int[roots.Count];
            for (var i = 0; i < roots.Count; i++)
            {
                rootIndexes[i] = compiler.CompileRule(roots[i]);
            }

            var rules = compiler.Rules.ToArray();
            var buckets = BuildTriggerBuckets(rules, rootIndexes);
            return new CompiledGrammar(rules, rootIndexes, buckets);
        }

        private static int[][] BuildTriggerBuckets(CompiledRule[] rules, int[] roots)
        {
            var count = rules.Length;
            var first = new bool[count][];
            var nullable = new bool[count];
            for (var i = 0; i < count; i++)
            {
                first[i] = new bool[256];
            }

            var changed = true;
            while (changed)
            {
                changed = false;
                for (var i = 0; i < count; i++)
                {
                    var rule = rules[i];
                    var target = first[i];
                    switch (rule.Op)
                    {
                        case GrammarOp.Empty:
                        case GrammarOp.EndOfInput:
                        case GrammarOp.Not:
                            if (!nullable[i])
                            {
                                nullable[i] = true;
                                changed = true;
                            }

                            if (rule.Op == GrammarOp.Not)
                            {
                                for (var k = 0; k < 256; k++)
                                {
                                    if (!target[k])
                                    {
                                        target[k] = true;
                                        changed = true;
                                    }
                                }
                            }

                            break;
                        case GrammarOp.AnyToken:
                        case GrammarOp.TokenText:
                        case GrammarOp.Character:
                            changed |= SetAll(target);
                            break;
                        case GrammarOp.TokenKind:
                            changed |= SetKind(target, (int)rule.Kind);
                            break;
                        case GrammarOp.TokenKindText:
                            changed |= SetKind(target, (int)rule.Kind);
                            break;
                        case GrammarOp.TokenKinds:
                            if (rule.Kinds is not null)
                            {
                                foreach (var kind in rule.Kinds)
                                {
                                    changed |= SetKind(target, (int)kind);
                                }
                            }

                            break;
                        case GrammarOp.Sequence:
                            if (rule.Items is not null)
                            {
                                for (var child = 0; child < rule.Items.Length; child++)
                                {
                                    var childIndex = rule.Items[child];
                                    changed |= Union(target, first[childIndex]);
                                    if (!nullable[childIndex])
                                    {
                                        break;
                                    }

                                    if (child == rule.Items.Length - 1 && !nullable[i])
                                    {
                                        nullable[i] = true;
                                        changed = true;
                                    }
                                }
                            }
                            else if (!nullable[i])
                            {
                                nullable[i] = true;
                                changed = true;
                            }

                            break;
                        case GrammarOp.Choice:
                            var anyNullable = false;
                            if (rule.Items is not null)
                            {
                                foreach (var childIndex in rule.Items)
                                {
                                    changed |= Union(target, first[childIndex]);
                                    anyNullable |= nullable[childIndex];
                                }
                            }

                            if (anyNullable && !nullable[i])
                            {
                                nullable[i] = true;
                                changed = true;
                            }

                            break;
                        case GrammarOp.Optional:
                        case GrammarOp.ZeroOrMore:
                            changed |= Union(target, first[rule.First]);
                            if (!nullable[i])
                            {
                                nullable[i] = true;
                                changed = true;
                            }

                            break;
                        case GrammarOp.OneOrMore:
                        case GrammarOp.Repeat:
                            changed |= Union(target, first[rule.First]);
                            var repeatNullable = rule.Op == GrammarOp.Repeat
                                ? rule.Min == 0 || nullable[rule.First]
                                : nullable[rule.First];
                            if (repeatNullable && !nullable[i])
                            {
                                nullable[i] = true;
                                changed = true;
                            }

                            break;
                        case GrammarOp.Lookahead:
                            if (nullable[rule.First])
                            {
                                changed |= SetAll(target);
                            }
                            else
                            {
                                changed |= Union(target, first[rule.First]);
                            }

                            if (!nullable[i])
                            {
                                nullable[i] = true;
                                changed = true;
                            }

                            break;
                        case GrammarOp.Ref:
                        case GrammarOp.Alias:
                            changed |= Union(target, first[rule.First]);
                            if (nullable[rule.First] && !nullable[i])
                            {
                                nullable[i] = true;
                                changed = true;
                            }

                            break;
                    }
                }
            }

            var lists = new List<int>[256];
            for (var k = 0; k < 256; k++)
            {
                lists[k] = [];
            }

            foreach (var root in roots)
            {
                if (nullable[root])
                {
                    for (var k = 0; k < 256; k++)
                    {
                        lists[k].Add(root);
                    }
                }

                for (var k = 0; k < 256; k++)
                {
                    if (first[root][k] && !lists[k].Contains(root))
                    {
                        lists[k].Add(root);
                    }
                }
            }

            var buckets = new int[256][];
            for (var k = 0; k < 256; k++)
            {
                buckets[k] = lists[k].ToArray();
            }

            return buckets;
        }

        private static bool SetKind(bool[] target, int kind)
        {
            if (kind < 0 || kind >= target.Length || target[kind])
            {
                return false;
            }

            target[kind] = true;
            return true;
        }

        private static bool SetAll(bool[] target)
        {
            var changed = false;
            for (var i = 0; i < target.Length; i++)
            {
                if (!target[i])
                {
                    target[i] = true;
                    changed = true;
                }
            }

            return changed;
        }

        private static bool Union(bool[] target, bool[] source)
        {
            var changed = false;
            for (var i = 0; i < target.Length; i++)
            {
                if (source[i] && !target[i])
                {
                    target[i] = true;
                    changed = true;
                }
            }

            return changed;
        }

        private sealed class CompilerState
        {
            private readonly Dictionary<GrammarRule, int> _map =
                new(ReferenceEqualityComparer.Instance);

            internal CompilerState(int capacity)
            {
                Rules = new List<CompiledRule>(capacity);
            }

            internal List<CompiledRule> Rules { get; }

            internal int CompileRule(GrammarRule rule)
            {
                if (_map.TryGetValue(rule, out var existing))
                {
                    return existing;
                }

                var index = Rules.Count;
                _map[rule] = index;
                var compiled = new CompiledRule
                {
                    NodeType = rule.BuildInfo?.NodeType ?? AstNodeType.Unknown,
                    NodeKind = rule.BuildInfo?.Kind,
                    Builder = rule.BuildInfo?.Builder
                };
                Rules.Add(compiled);
                FillNode(compiled, rule.Expression);
                return index;
            }

            private void FillNode(CompiledRule compiled, RuleNode node)
            {
                switch (node.Kind)
                {
                    case RuleNodeKind.Empty:
                        compiled.Op = GrammarOp.Empty;
                        break;
                    case RuleNodeKind.EndOfInput:
                        compiled.Op = GrammarOp.EndOfInput;
                        break;
                    case RuleNodeKind.AnyToken:
                        compiled.Op = GrammarOp.AnyToken;
                        break;
                    case RuleNodeKind.TokenKind:
                        compiled.Op = GrammarOp.TokenKind;
                        compiled.Kind = node.TokenKind;
                        break;
                    case RuleNodeKind.TokenKinds:
                        compiled.Op = GrammarOp.TokenKinds;
                        compiled.Kinds = node.TokenKinds;
                        break;
                    case RuleNodeKind.TokenKindText:
                        compiled.Op = GrammarOp.TokenKindText;
                        compiled.Kind = node.TokenKind;
                        compiled.Text = node.Text;
                        break;
                    case RuleNodeKind.TokenText:
                        compiled.Op = GrammarOp.TokenText;
                        compiled.Text = node.Text;
                        break;
                    case RuleNodeKind.Character:
                        compiled.Op = GrammarOp.Character;
                        compiled.Character = node.Character;
                        break;
                    case RuleNodeKind.Sequence:
                        compiled.Op = GrammarOp.Sequence;
                        var sequence = node.Items ?? [];
                        compiled.Items = CompileMany(sequence);
                        break;
                    case RuleNodeKind.Choice:
                        compiled.Op = GrammarOp.Choice;
                        compiled.Items = CompileMany(node.Items ?? []);
                        break;
                    case RuleNodeKind.Optional:
                    case RuleNodeKind.ZeroOrMore:
                    case RuleNodeKind.OneOrMore:
                    case RuleNodeKind.Not:
                    case RuleNodeKind.Lookahead:
                        compiled.Op = node.Kind switch
                        {
                            RuleNodeKind.Optional => GrammarOp.Optional,
                            RuleNodeKind.ZeroOrMore => GrammarOp.ZeroOrMore,
                            RuleNodeKind.OneOrMore => GrammarOp.OneOrMore,
                            RuleNodeKind.Not => GrammarOp.Not,
                            _ => GrammarOp.Lookahead
                        };
                        compiled.First = CompileRule(node.Child!);
                        break;
                    case RuleNodeKind.Repeat:
                        compiled.Op = GrammarOp.Repeat;
                        compiled.First = CompileRule(node.Child!);
                        compiled.Min = node.Min;
                        compiled.Max = node.Max;
                        break;
                    case RuleNodeKind.Recursive:
                        compiled.Op = GrammarOp.Ref;
                        compiled.First = CompileRule(node.Factory!());
                        break;
                    case RuleNodeKind.Alias:
                        compiled.Op = GrammarOp.Alias;
                        compiled.First = CompileRule(node.Child!);
                        compiled.Alias = node.Alias;
                        break;
                }
            }

            private int[] CompileMany(GrammarRule[] rules)
            {
                var result = new int[rules.Length];
                for (var i = 0; i < rules.Length; i++)
                {
                    result[i] = CompileRule(rules[i]);
                }

                return result;
            }
        }
    }
}
