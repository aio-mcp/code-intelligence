using System.Collections.Generic;
using System.IO;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Symbols
{
    /// <summary>One symbol declaration discovered in an AST.</summary>
    internal sealed record SymbolInfo(
        string Name,
        string QualifiedName,
        AstNodeType NodeType,
        string Kind,
        string Path,
        int Start,
        int End,
        int Line,
        int Column,
        AstNode Node);

    /// <summary>Outcome of scanning project files for symbols.</summary>
    internal sealed class SymbolSearchOutcome
    {
        internal List<SymbolInfo> Symbols { get; } = [];
        internal int Total { get; set; }
        internal int FilesScanned { get; set; }
    }

    /// <summary>Resolved context for reading a complete symbol declaration.</summary>
    internal sealed class SymbolReadOutcome
    {
        internal required SymbolInfo Symbol { get; init; }
        internal required string Text { get; init; }
        internal required string SymbolText { get; init; }
        internal int ContextStart { get; init; }
        internal int ContextEnd { get; init; }
        internal int? CommentStart { get; init; }
        internal int? CommentEnd { get; init; }
        internal string? CommentText { get; init; }
    }

    /// <summary>Result wrapper for reading one symbol, carrying success or structured failure details.</summary>
    internal sealed class SymbolReadResult
    {
        internal SymbolReadOutcome? Outcome { get; init; }
        internal string? ErrorCode { get; init; }
        internal string? Error { get; init; }
    }

    /// <summary>
    /// Extracts and searches symbol declarations from grammar-produced AST nodes.
    /// </summary>
    /// <remarks>
    /// Symbol nodes are any node whose <see cref="AstNode.NodeType"/> is a declaration kind (function,
    /// method, procedure, class, interface and similar). The symbol name is taken from a grammar alias
    /// named <c>name</c> when present, falling back to a nested <c>name</c> field or first leaf token.
    /// </remarks>
    internal static class SymbolService
    {
        private const int MaxScannedFiles = 2000;
        private static readonly string[] IgnoredDirectories = [".git", ".idea", ".vs", "bin", "obj", "node_modules", "packages"];

        internal static ulong AllSymbolTypesMask()
        {
            var mask = 0UL;
            foreach (var type in SymbolTypes())
            {
                mask |= 1UL << (int)type;
            }

            return mask;
        }

        internal static bool TryParseKindFilter(IReadOnlyList<string> kinds, out ulong mask, out string? error)
        {
            mask = 0;
            error = null;
            if (kinds.Count == 0)
            {
                mask = AllSymbolTypesMask();
                return true;
            }

            foreach (var raw in kinds)
            {
                var normalized = raw.Trim().ToLowerInvariant().Replace("_", "-");
                foreach (var part in normalized.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (part is "all" or "any" or "symbol" or "symbols" or "declaration" or "declarations")
                    {
                        mask |= AllSymbolTypesMask();
                        continue;
                    }

                    if (!TryMapKind(part, out var type))
                    {
                        error = $"Unknown symbol kind '{raw}'. Use function, method, procedure, class, interface, struct, enum, record, trait, namespace, module, package, constructor, property, field, variable, constant, parameter, delegate, event, macro, lambda or type-alias.";
                        return false;
                    }

                    mask |= 1UL << (int)type;
                }
            }

            if (mask == 0)
            {
                error = "At least one valid symbol kind is required.";
                return false;
            }

            return true;
        }

        internal static async Task<SymbolSearchOutcome> SearchAsync(
            string rootPath,
            string? searchPath,
            string? wildcardPath,
            string? query,
            ulong kindMask,
            int offset,
            int limit,
            CancellationToken cancellationToken)
        {
            var outcome = new SymbolSearchOutcome();
            var files = EnumerateCandidateFiles(rootPath, searchPath, wildcardPath);
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (outcome.FilesScanned >= MaxScannedFiles)
                {
                    break;
                }

                if (!FileExtensionRuntime.IsHandled(file))
                {
                    continue;
                }

                string source;
                try
                {
                    source = await File.ReadAllTextAsync(file, cancellationToken);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                outcome.FilesScanned++;
                var relativePath = Path.GetRelativePath(rootPath, file).Replace('\\', '/');
                var parsed = GrammarRuntime.Engine.Parse(source.AsSpan());
                if (!parsed.Success || parsed.Root is null)
                {
                    continue;
                }

                var fileSymbols = ExtractSymbols(source.AsSpan(), parsed.Root, relativePath, kindMask);
                foreach (var symbol in fileSymbols)
                {
                    if (!MatchesQuery(symbol, query))
                    {
                        continue;
                    }

                    outcome.Total++;
                    if (outcome.Total > offset && outcome.Symbols.Count < limit)
                    {
                        outcome.Symbols.Add(symbol);
                    }
                }
            }

            return outcome;
        }

        internal static async Task<SymbolReadResult> ReadAsync(
            string rootPath,
            string absolutePath,
            string name,
            IReadOnlyList<string> kinds,
            bool includeComment,
            CancellationToken cancellationToken)
        {
            if (!File.Exists(absolutePath))
            {
                return new SymbolReadResult
                {
                    ErrorCode = "file_not_found",
                    Error = "The requested file was not found."
                };
            }

            if (!TryParseKindFilter(kinds, out var kindMask, out var kindError))
            {
                return new SymbolReadResult
                {
                    ErrorCode = "invalid_arguments",
                    Error = kindError
                };
            }

            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var relativePath = Path.GetRelativePath(rootPath, absolutePath).Replace('\\', '/');
            var parsed = GrammarRuntime.Engine.Parse(source.AsSpan());
            if (!parsed.Success || parsed.Root is null)
            {
                return new SymbolReadResult
                {
                    ErrorCode = "parse_failed",
                    Error = parsed.Error ?? "No grammar rule matched the file."
                };
            }

            var symbols = ExtractSymbols(source.AsSpan(), parsed.Root, relativePath, kindMask);
            var selected = SelectSymbol(symbols, name);

            if (selected is null)
            {
                return new SymbolReadResult
                {
                    ErrorCode = "symbol_not_found",
                    Error = $"Symbol '{name}' was not found in '{relativePath}'."
                };
            }

            int? commentStart = null;
            int? commentEnd = null;
            string? commentText = null;
            var contextStart = selected.Start;
            if (includeComment)
            {
                var comment = FindPrecedingComment(source.AsSpan(), selected.Start);
                if (comment.Start is not null && comment.End is not null)
                {
                    commentStart = comment.Start;
                    commentEnd = comment.End;
                    commentText = source[comment.Start.Value..comment.End.Value];
                    contextStart = comment.Start.Value;
                }
            }

            return new SymbolReadResult
            {
                Outcome = new SymbolReadOutcome
                {
                    Symbol = selected,
                    ContextStart = contextStart,
                    ContextEnd = selected.End,
                    Text = source[contextStart..selected.End],
                    SymbolText = source[selected.Start..selected.End],
                    CommentStart = commentStart,
                    CommentEnd = commentEnd,
                    CommentText = commentText
                }
            };
        }

        internal static SymbolInfo? SelectSymbol(IEnumerable<SymbolInfo> symbols, string name)
        {
            SymbolInfo? caseInsensitive = null;
            foreach (var symbol in symbols)
            {
                if (MatchesName(symbol, name))
                {
                    return symbol;
                }

                if (caseInsensitive is null && MatchesName(symbol, name, ignoreCase: true))
                {
                    caseInsensitive = symbol;
                }
            }

            return caseInsensitive;
        }

        internal static bool MatchesName(SymbolInfo symbol, string name, bool ignoreCase = false)
        {
            var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(symbol.QualifiedName, name, comparison) ||
                string.Equals(symbol.Name, name, comparison))
            {
                return true;
            }

            return symbol.QualifiedName.EndsWith("." + name, comparison);
        }

        internal static List<SymbolInfo> ExtractSymbols(
            ReadOnlySpan<char> source,
            AstNode root,
            string relativePath,
            ulong kindMask)
        {
            var results = new List<SymbolInfo>();
            ExtractNode(root, source, relativePath, kindMask, null, results);
            return results;
        }

        private static void ExtractNode(
            AstNode node,
            ReadOnlySpan<char> source,
            string relativePath,
            ulong kindMask,
            string? containerPrefix,
            List<SymbolInfo> results)
        {
            var nextPrefix = containerPrefix;
            if (IsSymbolType(node.NodeType))
            {
                var name = GetSymbolName(node, source);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    var qualifiedName = string.IsNullOrWhiteSpace(containerPrefix) ? name : $"{containerPrefix}.{name}";
                    if ((kindMask & (1UL << (int)node.NodeType)) != 0)
                    {
                        var (line, column) = GetLineColumn(source, node.Start);
                        results.Add(new SymbolInfo(
                            name,
                            qualifiedName,
                            node.NodeType,
                            KindName(node.NodeType),
                            relativePath,
                            node.Start,
                            node.End,
                            line,
                            column,
                            node));
                    }

                    if (IsContainerType(node.NodeType))
                    {
                        nextPrefix = qualifiedName;
                    }
                }
            }

            for (var i = 0; i < node.Children.Count; i++)
            {
                ExtractNode(node.Children[i], source, relativePath, kindMask, nextPrefix, results);
            }
        }

        private static string? GetSymbolName(AstNode node, ReadOnlySpan<char> source)
        {
            if (node.GetField("name") is { } named)
            {
                var text = named.GetText(source).Trim();
                if (!text.IsEmpty)
                {
                    return text.ToString();
                }
            }

            var nested = FindNameField(node, source);
            if (nested is not null)
            {
                return nested;
            }

            var leaf = FindFirstLeaf(node);
            if (leaf is not null)
            {
                var text = leaf.GetText(source).Trim();
                return text.IsEmpty ? null : text.ToString();
            }

            return null;
        }

        private static string? FindNameField(AstNode node, ReadOnlySpan<char> source)
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                var child = node.Children[i];
                if (child.GetField("name") is { } named)
                {
                    var text = named.GetText(source).Trim();
                    if (!text.IsEmpty)
                    {
                        return text.ToString();
                    }
                }

                var nested = FindNameField(child, source);
                if (nested is not null)
                {
                    return nested;
                }
            }

            return null;
        }

        private static AstNode? FindFirstLeaf(AstNode node)
        {
            if (node.IsLeaf)
            {
                return node;
            }

            for (var i = 0; i < node.Children.Count; i++)
            {
                var leaf = FindFirstLeaf(node.Children[i]);
                if (leaf is not null)
                {
                    return leaf;
                }
            }

            return null;
        }

        private static bool MatchesQuery(SymbolInfo symbol, string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            if (query.Contains('*') || query.Contains('?'))
            {
                return WildcardMatch(query, symbol.Name) || WildcardMatch(query, symbol.QualifiedName);
            }

            return symbol.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   symbol.QualifiedName.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool WildcardMatch(string pattern, string value)
        {
            var patternIndex = 0;
            var valueIndex = 0;
            var starIndex = -1;
            var matchIndex = 0;

            while (valueIndex < value.Length)
            {
                if (patternIndex < pattern.Length &&
                    (pattern[patternIndex] == '?' ||
                     char.ToLowerInvariant(pattern[patternIndex]) == char.ToLowerInvariant(value[valueIndex])))
                {
                    patternIndex++;
                    valueIndex++;
                }
                else if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
                {
                    starIndex = patternIndex++;
                    matchIndex = valueIndex;
                }
                else if (starIndex != -1)
                {
                    patternIndex = starIndex + 1;
                    valueIndex = ++matchIndex;
                }
                else
                {
                    return false;
                }
            }

            while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                patternIndex++;
            }

            return patternIndex == pattern.Length;
        }

        internal static (int? Start, int? End) FindPrecedingComment(ReadOnlySpan<char> source, int symbolStart)
        {
            var context = Tokenizer.CreateContext(source);
            var chainStart = -1;
            var chainEnd = -1;
            while (context.TryRead(out var token))
            {
                if (token.Start >= symbolStart)
                {
                    break;
                }

                var tokenEnd = token.Start + token.Length;
                if (token.Kind is TokenKind.LineComment or TokenKind.BlockComment or TokenKind.DocumentationComment)
                {
                    if (chainStart >= 0 && IsWhitespace(source.Slice(chainEnd, token.Start - chainEnd)))
                    {
                        chainEnd = tokenEnd;
                    }
                    else
                    {
                        chainStart = token.Start;
                        chainEnd = tokenEnd;
                    }
                }
                else
                {
                    chainStart = -1;
                    chainEnd = -1;
                }
            }

            if (chainStart >= 0 &&
                chainEnd <= symbolStart &&
                IsWhitespace(source.Slice(chainEnd, symbolStart - chainEnd)))
            {
                return (chainStart, chainEnd);
            }

            return (null, null);
        }

        private static bool IsWhitespace(ReadOnlySpan<char> span)
        {
            for (var i = 0; i < span.Length; i++)
            {
                if (!char.IsWhiteSpace(span[i]))
                {
                    return false;
                }
            }

            return true;
        }

        internal static IEnumerable<string> EnumerateCandidateFiles(string rootPath, string? searchPath, string? wildcardPath)
        {
            var files = new List<string>();
            if (wildcardPath is null && searchPath is not null)
            {
                if (File.Exists(searchPath))
                {
                    files.Add(searchPath);
                }
                else if (Directory.Exists(searchPath))
                {
                    AddDirectoryFiles(rootPath, searchPath, files);
                }

                return files;
            }

            var scanRoot = searchPath ?? rootPath;
            foreach (var file in Directory.EnumerateFiles(scanRoot, "*", SearchOption.AllDirectories))
            {
                if (IsIgnored(rootPath, file))
                {
                    continue;
                }

                if (wildcardPath is not null)
                {
                    var relative = Path.GetRelativePath(rootPath, file).Replace('\\', '/');
                    if (!WildcardMatch(wildcardPath, relative))
                    {
                        continue;
                    }
                }

                files.Add(file);
            }

            files.Sort(StringComparer.Ordinal);
            return files;
        }

        private static void AddDirectoryFiles(string rootPath, string directory, List<string> files)
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                if (!IsIgnored(rootPath, file))
                {
                    files.Add(file);
                }
            }

            files.Sort(StringComparer.Ordinal);
        }

        private static bool IsIgnored(string rootPath, string file)
        {
            var relative = Path.GetRelativePath(rootPath, file);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var segment in segments)
            {
                foreach (var ignored in IgnoredDirectories)
                {
                    if (string.Equals(segment, ignored, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        internal static (int Line, int Column) GetLineColumn(ReadOnlySpan<char> source, int offset)
        {
            var line = 1;
            var column = 1;
            var end = Math.Min(offset, source.Length);
            for (var i = 0; i < end; i++)
            {
                if (source[i] == '\n')
                {
                    line++;
                    column = 1;
                }
                else
                {
                    column++;
                }
            }

            return (line, column);
        }

        private static bool IsSymbolType(AstNodeType type) => type switch
        {
            AstNodeType.Namespace or AstNodeType.Module or AstNodeType.Package or
            AstNodeType.Class or AstNodeType.Interface or AstNodeType.Struct or AstNodeType.Enum or
            AstNodeType.Record or AstNodeType.Trait or AstNodeType.Function or AstNodeType.Method or
            AstNodeType.Procedure or AstNodeType.Constructor or AstNodeType.Destructor or
            AstNodeType.Property or AstNodeType.Field or AstNodeType.Variable or AstNodeType.Constant or
            AstNodeType.Parameter or AstNodeType.Delegate or AstNodeType.Event or AstNodeType.Macro or
            AstNodeType.Lambda or AstNodeType.TypeAlias => true,
            _ => false
        };

        private static bool IsContainerType(AstNodeType type) => type switch
        {
            AstNodeType.Namespace or AstNodeType.Module or AstNodeType.Package or AstNodeType.Class or
            AstNodeType.Interface or AstNodeType.Struct or AstNodeType.Enum or AstNodeType.Record or
            AstNodeType.Trait => true,
            _ => false
        };

        private static IEnumerable<AstNodeType> SymbolTypes()
        {
            yield return AstNodeType.Namespace;
            yield return AstNodeType.Module;
            yield return AstNodeType.Package;
            yield return AstNodeType.Class;
            yield return AstNodeType.Interface;
            yield return AstNodeType.Struct;
            yield return AstNodeType.Enum;
            yield return AstNodeType.Record;
            yield return AstNodeType.Trait;
            yield return AstNodeType.Function;
            yield return AstNodeType.Method;
            yield return AstNodeType.Procedure;
            yield return AstNodeType.Constructor;
            yield return AstNodeType.Destructor;
            yield return AstNodeType.Property;
            yield return AstNodeType.Field;
            yield return AstNodeType.Variable;
            yield return AstNodeType.Constant;
            yield return AstNodeType.Parameter;
            yield return AstNodeType.Delegate;
            yield return AstNodeType.Event;
            yield return AstNodeType.Macro;
            yield return AstNodeType.Lambda;
            yield return AstNodeType.TypeAlias;
        }

        private static bool TryMapKind(string kind, out AstNodeType type)
        {
            type = kind switch
            {
                "function" or "functions" or "func" or "fn" => AstNodeType.Function,
                "method" or "methods" => AstNodeType.Method,
                "procedure" or "procedures" or "proc" or "sub" or "subroutine" or "subroutines" => AstNodeType.Procedure,
                "class" or "classes" => AstNodeType.Class,
                "interface" or "interfaces" => AstNodeType.Interface,
                "struct" or "structs" or "structure" or "structures" => AstNodeType.Struct,
                "enum" or "enums" => AstNodeType.Enum,
                "record" or "records" => AstNodeType.Record,
                "trait" or "traits" => AstNodeType.Trait,
                "namespace" or "namespaces" => AstNodeType.Namespace,
                "module" or "modules" => AstNodeType.Module,
                "package" or "packages" => AstNodeType.Package,
                "constructor" or "constructors" or "ctor" => AstNodeType.Constructor,
                "destructor" or "destructors" or "dtor" => AstNodeType.Destructor,
                "property" or "properties" => AstNodeType.Property,
                "field" or "fields" => AstNodeType.Field,
                "variable" or "variables" or "var" => AstNodeType.Variable,
                "constant" or "constants" or "const" => AstNodeType.Constant,
                "parameter" or "parameters" or "param" => AstNodeType.Parameter,
                "delegate" or "delegates" => AstNodeType.Delegate,
                "event" or "events" => AstNodeType.Event,
                "macro" or "macros" => AstNodeType.Macro,
                "lambda" or "lambdas" => AstNodeType.Lambda,
                "type-alias" or "typealias" or "type-aliases" or "typealiases" => AstNodeType.TypeAlias,
                _ => AstNodeType.Unknown
            };

            return type != AstNodeType.Unknown;
        }

        internal static string KindName(AstNodeType type) => type switch
        {
            AstNodeType.Namespace => "namespace",
            AstNodeType.Module => "module",
            AstNodeType.Package => "package",
            AstNodeType.Class => "class",
            AstNodeType.Interface => "interface",
            AstNodeType.Struct => "struct",
            AstNodeType.Enum => "enum",
            AstNodeType.Record => "record",
            AstNodeType.Trait => "trait",
            AstNodeType.Function => "function",
            AstNodeType.Method => "method",
            AstNodeType.Procedure => "procedure",
            AstNodeType.Constructor => "constructor",
            AstNodeType.Destructor => "destructor",
            AstNodeType.Property => "property",
            AstNodeType.Field => "field",
            AstNodeType.Variable => "variable",
            AstNodeType.Constant => "constant",
            AstNodeType.Parameter => "parameter",
            AstNodeType.Delegate => "delegate",
            AstNodeType.Event => "event",
            AstNodeType.Macro => "macro",
            AstNodeType.Lambda => "lambda",
            AstNodeType.TypeAlias => "type-alias",
            _ => type.ToString().ToLowerInvariant()
        };
    }
}
