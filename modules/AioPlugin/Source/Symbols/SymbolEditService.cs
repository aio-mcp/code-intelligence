using System.Collections.Generic;
using System.Text;
using System.Text.Json.Nodes;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;
using Token = AioMcp.Plugins.CodeIntelligence.Tokenisation.Token;

namespace AioMcp.Plugins.CodeIntelligence.Symbols
{
    /// <summary>Structured failure raised by symbol edit operations.</summary>
    internal sealed class SymbolEditException : Exception
    {
        internal SymbolEditException(string errorCode, string message)
            : base(message)
        {
            ErrorCode = errorCode;
        }

        internal string ErrorCode { get; }
    }

    internal sealed record ParameterInfo(string Name, string Text, int Start, int End);

    internal readonly record struct ParameterListSpan(int OpenStart, int CloseStart)
    {
        internal int ContentStart => OpenStart + 1;
        internal int ContentEnd => CloseStart;
    }

    /// <summary>
    /// Performs targeted AST/span-based code edits using registered grammar rules and file handlers.
    /// </summary>
    /// <remarks>
    /// Every operation resolves the target symbol through the grammar AST, edits exact source ranges
    /// and writes the resulting file (unless <c>dryRun</c> is set). Rename operations also perform a
    /// dependency lookup across project files that are matched by registered file extension handlers.
    /// </remarks>
    internal static class SymbolEditService
    {
        private static readonly string[] IgnoredDirectories =
            [".git", ".idea", ".vs", "bin", "obj", "node_modules", "packages"];

        internal static async Task<JsonObject> RenameAsync(
            string rootPath,
            string absolutePath,
            string relativePath,
            string name,
            string newName,
            ulong kindMask,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            ValidateReplacementName(newName);
            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var symbol = FindSymbol(rootPath, absolutePath, relativePath, source, name, kindMask, out _);
            var oldName = symbol.Name;

            var references = new List<SymbolReference>();
            var filesChanged = new List<string>();
            var totalOccurrences = 0;
            var files = SymbolService.EnumerateCandidateFiles(rootPath, null, null)
                .Where(file => FileExtensionRuntime.IsHandled(file))
                .OrderBy(file => file, StringComparer.Ordinal);

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string fileSource;
                try
                {
                    fileSource = await File.ReadAllTextAsync(file, cancellationToken);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                var points = FindIdentifierOccurrences(fileSource, oldName, 0, fileSource.Length);
                if (points.Count == 0)
                {
                    continue;
                }

                var rel = Path.GetRelativePath(rootPath, file).Replace('\\', '/');
                foreach (var point in points)
                {
                    var (line, column) = SymbolService.GetLineColumn(fileSource.AsSpan(), point.Start);
                    references.Add(new SymbolReference(rel, point.Start, point.End, line, column));
                }

                totalOccurrences += points.Count;
                var updated = ApplyReplacements(fileSource, points, newName);
                if (!string.Equals(updated, fileSource, StringComparison.Ordinal))
                {
                    filesChanged.Add(rel);
                    if (!dryRun)
                    {
                        await File.WriteAllTextAsync(file, updated, cancellationToken);
                    }
                }
            }

            var referenceArray = new JsonArray();
            foreach (var reference in references)
            {
                referenceArray.Add(new JsonObject
                {
                    ["path"] = reference.Path,
                    ["start"] = reference.Start,
                    ["end"] = reference.End,
                    ["line"] = reference.Line,
                    ["column"] = reference.Column
                });
            }

            return new JsonObject
            {
                ["operation"] = "rename_symbol",
                ["path"] = relativePath,
                ["oldName"] = oldName,
                ["newName"] = newName,
                ["symbolKind"] = symbol.Kind,
                ["changed"] = filesChanged.Count > 0,
                ["dryRun"] = dryRun,
                ["occurrences"] = totalOccurrences,
                ["filesChanged"] = new JsonArray(filesChanged.Select(file => (JsonNode?)file).ToArray()),
                ["references"] = referenceArray
            };
        }

        internal static async Task<JsonObject> AddMethodAsync(
            string rootPath,
            string absolutePath,
            string relativePath,
            string className,
            string sourceToInsert,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(sourceToInsert))
            {
                throw new SymbolEditException("invalid_arguments", "Argument 'source' is required and must be non-empty.");
            }

            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var containerMask = BuildContainerKindMask();
            var symbol = FindSymbol(rootPath, absolutePath, relativePath, source, className, containerMask, out var root);
            var insertion = FindMethodInsertion(source, symbol, sourceToInsert);
            var updated = source.Insert(insertion.Offset, insertion.Text);
            if (!dryRun)
            {
                await File.WriteAllTextAsync(absolutePath, updated, cancellationToken);
            }

            return new JsonObject
            {
                ["operation"] = "add_method",
                ["path"] = relativePath,
                ["className"] = symbol.Name,
                ["qualifiedName"] = symbol.QualifiedName,
                ["changed"] = true,
                ["dryRun"] = dryRun,
                ["insertedAt"] = insertion.Offset,
                ["insertedLength"] = insertion.Text.Length,
                ["line"] = SymbolService.GetLineColumn(source.AsSpan(), insertion.Offset).Line
            };
        }

        internal static async Task<JsonObject> GetParametersAsync(
            string rootPath,
            string absolutePath,
            string relativePath,
            string name,
            ulong kindMask,
            CancellationToken cancellationToken)
        {
            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var symbol = FindSymbol(rootPath, absolutePath, relativePath, source, name, kindMask, out _);
            var parameters = ExtractParameters(source, symbol, out var list);
            return new JsonObject
            {
                ["operation"] = "get_parameters",
                ["path"] = relativePath,
                ["symbol"] = SymbolJson(symbol),
                ["changed"] = false,
                ["parameterList"] = list is null
                    ? null
                    : new JsonObject { ["start"] = list.Value.OpenStart, ["end"] = list.Value.CloseStart + 1 },
                ["parameters"] = ParametersJson(parameters)
            };
        }

        internal static async Task<JsonObject> AddParameterAsync(
            string rootPath,
            string absolutePath,
            string relativePath,
            string name,
            string parameterText,
            int? index,
            ulong kindMask,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(parameterText))
            {
                throw new SymbolEditException("invalid_arguments", "Argument 'parameter' is required and must be non-empty.");
            }

            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var symbol = FindSymbol(rootPath, absolutePath, relativePath, source, name, kindMask, out _);
            var parameters = ExtractParameters(source, symbol, out var list);
            if (list is null)
            {
                throw new SymbolEditException("unsupported_operation", $"Symbol '{symbol.Name}' does not have a parameter list.");
            }

            var trimmed = parameterText.Trim();
            int start;
            int end;
            string replacement;
            if (index is not null)
            {
                if (index < 0 || index > parameters.Count)
                {
                    throw new SymbolEditException("invalid_arguments", $"Parameter index {index} is out of range (0..{parameters.Count}).");
                }

                if (parameters.Count == 0)
                {
                    start = list.Value.ContentStart;
                    end = list.Value.ContentEnd;
                    replacement = trimmed;
                }
                else if (index == 0)
                {
                    start = parameters[0].Start;
                    end = start;
                    replacement = trimmed + ", ";
                }
                else if (index == parameters.Count)
                {
                    start = parameters[^1].End;
                    end = start;
                    replacement = ", " + trimmed;
                }
                else
                {
                    start = parameters[index.Value].Start;
                    end = start;
                    replacement = trimmed + ", ";
                }
            }
            else if (parameters.Count == 0)
            {
                start = list.Value.ContentStart;
                end = list.Value.ContentEnd;
                replacement = trimmed;
            }
            else
            {
                start = parameters[^1].End;
                end = start;
                replacement = ", " + trimmed;
            }

            return await ApplySingleEditAsync(
                absolutePath,
                relativePath,
                source,
                symbol,
                "add_parameter",
                start,
                end,
                replacement,
                dryRun,
                cancellationToken);
        }

        internal static async Task<JsonObject> RenameParameterAsync(
            string rootPath,
            string absolutePath,
            string relativePath,
            string name,
            string? parameterName,
            int? index,
            string newName,
            ulong kindMask,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            ValidateReplacementName(newName);
            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var symbol = FindSymbol(rootPath, absolutePath, relativePath, source, name, kindMask, out _);
            var parameters = ExtractParameters(source, symbol, out _);
            var parameter = SelectParameter(parameters, parameterName, index);
            var points = FindIdentifierOccurrences(source, parameter.Name, symbol.Start, symbol.End);
            if (points.Count == 0)
            {
                throw new SymbolEditException("parameter_not_found", $"Parameter '{parameter.Name}' has no identifier occurrences inside '{symbol.Name}'.");
            }

            var updated = ApplyReplacements(source, points, newName);
            if (!dryRun)
            {
                await File.WriteAllTextAsync(absolutePath, updated, cancellationToken);
            }

            var referenceArray = new JsonArray();
            foreach (var point in points)
            {
                var (line, column) = SymbolService.GetLineColumn(source.AsSpan(), point.Start);
                referenceArray.Add(new JsonObject
                {
                    ["start"] = point.Start,
                    ["end"] = point.End,
                    ["line"] = line,
                    ["column"] = column
                });
            }

            return new JsonObject
            {
                ["operation"] = "rename_parameter",
                ["path"] = relativePath,
                ["symbol"] = SymbolJson(symbol),
                ["oldName"] = parameter.Name,
                ["newName"] = newName,
                ["changed"] = !string.Equals(updated, source, StringComparison.Ordinal),
                ["dryRun"] = dryRun,
                ["occurrences"] = points.Count,
                ["references"] = referenceArray
            };
        }

        internal static async Task<JsonObject> EditParameterAsync(
            string rootPath,
            string absolutePath,
            string relativePath,
            string name,
            string? parameterName,
            int? index,
            string? replacement,
            string? newName,
            ulong kindMask,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            if (replacement is not null)
            {
                var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
                var symbol = FindSymbol(rootPath, absolutePath, relativePath, source, name, kindMask, out _);
                var parameters = ExtractParameters(source, symbol, out _);
                var parameter = SelectParameter(parameters, parameterName, index);
                if (string.IsNullOrWhiteSpace(replacement))
                {
                    throw new SymbolEditException("invalid_arguments", "Argument 'replacement' must not be empty.");
                }

                return await ApplySingleEditAsync(
                    absolutePath,
                    relativePath,
                    source,
                    symbol,
                    "edit_parameter",
                    parameter.Start,
                    parameter.End,
                    replacement.Trim(),
                    dryRun,
                    cancellationToken);
            }

            if (newName is not null)
            {
                return await RenameParameterAsync(
                    rootPath,
                    absolutePath,
                    relativePath,
                    name,
                    parameterName,
                    index,
                    newName,
                    kindMask,
                    dryRun,
                    cancellationToken);
            }

            throw new SymbolEditException("invalid_arguments", "Provide 'replacement' or 'new_name' for edit_parameter.");
        }

        internal static async Task<JsonObject> DeleteParameterAsync(
            string rootPath,
            string absolutePath,
            string relativePath,
            string name,
            string? parameterName,
            int? index,
            ulong kindMask,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var symbol = FindSymbol(rootPath, absolutePath, relativePath, source, name, kindMask, out _);
            var parameters = ExtractParameters(source, symbol, out var list);
            if (list is null)
            {
                throw new SymbolEditException("unsupported_operation", $"Symbol '{symbol.Name}' does not have a parameter list.");
            }

            var parameter = SelectParameter(parameters, parameterName, index);
            var selectedIndex = parameters.IndexOf(parameter);
            int start;
            int end;
            if (parameters.Count == 1)
            {
                start = list.Value.ContentStart;
                end = list.Value.ContentEnd;
            }
            else if (selectedIndex == 0)
            {
                start = parameter.Start;
                end = parameters[1].Start;
            }
            else
            {
                start = parameters[selectedIndex - 1].End;
                end = parameter.End;
            }

            return await ApplySingleEditAsync(
                absolutePath,
                relativePath,
                source,
                symbol,
                "delete_parameter",
                start,
                end,
                string.Empty,
                dryRun,
                cancellationToken);
        }

        internal static async Task<JsonObject> ReplaceSymbolAsync(
            string rootPath,
            string absolutePath,
            string relativePath,
            string name,
            string replacement,
            ulong kindMask,
            bool includeComment,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(replacement))
            {
                throw new SymbolEditException("invalid_arguments", "Argument 'source' is required and must be non-empty.");
            }

            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var symbol = FindSymbol(rootPath, absolutePath, relativePath, source, name, kindMask, out _);
            var start = symbol.Start;
            if (includeComment)
            {
                var comment = SymbolService.FindPrecedingComment(source.AsSpan(), symbol.Start);
                if (comment.Start is not null)
                {
                    start = comment.Start.Value;
                }
            }

            var updated = source.Remove(start, symbol.End - start).Insert(start, replacement);
            if (!dryRun)
            {
                await File.WriteAllTextAsync(absolutePath, updated, cancellationToken);
            }

            return new JsonObject
            {
                ["operation"] = "replace_symbol",
                ["path"] = relativePath,
                ["symbol"] = SymbolJson(symbol),
                ["changed"] = !string.Equals(updated, source, StringComparison.Ordinal),
                ["dryRun"] = dryRun,
                ["replacedStart"] = start,
                ["replacedEnd"] = symbol.End,
                ["replacedLength"] = symbol.End - start,
                ["newLength"] = replacement.Length,
                ["includedComment"] = includeComment
            };
        }

        private static async Task<JsonObject> ApplySingleEditAsync(
            string absolutePath,
            string relativePath,
            string source,
            SymbolInfo symbol,
            string operation,
            int start,
            int end,
            string replacement,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            var updated = source.Remove(start, end - start).Insert(start, replacement);
            if (!dryRun)
            {
                await File.WriteAllTextAsync(absolutePath, updated, cancellationToken);
            }

            return new JsonObject
            {
                ["operation"] = operation,
                ["path"] = relativePath,
                ["symbol"] = SymbolJson(symbol),
                ["changed"] = !string.Equals(updated, source, StringComparison.Ordinal),
                ["dryRun"] = dryRun,
                ["change"] = new JsonObject
                {
                    ["start"] = start,
                    ["end"] = end,
                    ["replacement"] = replacement,
                    ["line"] = SymbolService.GetLineColumn(source.AsSpan(), start).Line,
                    ["column"] = SymbolService.GetLineColumn(source.AsSpan(), start).Column
                }
            };
        }

        private static SymbolInfo FindSymbol(
            string rootPath,
            string absolutePath,
            string relativePath,
            string source,
            string name,
            ulong kindMask,
            out AstNode root)
        {
            var parsed = GrammarRuntime.Engine.Parse(source.AsSpan());
            if (!parsed.Success || parsed.Root is null)
            {
                throw new SymbolEditException("parse_failed", parsed.Error ?? $"File '{relativePath}' could not be parsed.");
            }

            root = parsed.Root;
            var symbols = SymbolService.ExtractSymbols(source.AsSpan(), parsed.Root, relativePath, kindMask);
            foreach (var symbol in symbols)
            {
                if (string.Equals(symbol.QualifiedName, name, StringComparison.Ordinal) ||
                    string.Equals(symbol.Name, name, StringComparison.Ordinal))
                {
                    return symbol;
                }
            }

            foreach (var symbol in symbols)
            {
                if (string.Equals(symbol.QualifiedName, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(symbol.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return symbol;
                }
            }

            throw new SymbolEditException("symbol_not_found", $"Symbol '{name}' was not found in '{relativePath}'.");
        }

        private static void ValidateReplacementName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsWhiteSpace))
            {
                throw new SymbolEditException("invalid_arguments", "A valid replacement name is required.");
            }
        }

        private static List<ParameterInfo> ExtractParameters(string source, SymbolInfo symbol, out ParameterListSpan? parameterList)
        {
            parameterList = FindParameterList(source, symbol);
            var astParameters = new List<ParameterInfo>();
            CollectParameterNodes(symbol.Node, source.AsSpan(), astParameters);
            if (astParameters.Count > 0)
            {
                astParameters.Sort((left, right) => left.Start.CompareTo(right.Start));
                return astParameters;
            }

            if (parameterList is null)
            {
                return astParameters;
            }

            var contentStart = parameterList.Value.ContentStart;
            var contentEnd = parameterList.Value.ContentEnd;
            var result = new List<ParameterInfo>();
            if (contentEnd <= contentStart)
            {
                return result;
            }

            var tokens = new List<Token>();
            var context = Tokenizer.CreateContext(source.AsSpan(contentStart, contentEnd - contentStart));
            while (context.TryRead(out var token))
            {
                if (token.Kind is TokenKind.LineComment or TokenKind.BlockComment or TokenKind.DocumentationComment)
                {
                    continue;
                }

                tokens.Add(token);
            }

            var segmentStart = 0;
            var depth = 0;
            foreach (var token in tokens)
            {
                var c = token.Length == 1 ? source[contentStart + token.Start] : '\0';
                if (c == ',' && depth == 0)
                {
                    AddParameterSegment(source, contentStart, segmentStart, token.Start, result);
                    segmentStart = token.Start + 1;
                    continue;
                }

                if (c is '(' or '[' or '{' or '<')
                {
                    depth++;
                }
                else if (c is ')' or ']' or '}' or '>')
                {
                    depth = Math.Max(0, depth - 1);
                }
            }

            AddParameterSegment(source, contentStart, segmentStart, contentEnd - contentStart, result);
            return result;
        }

        private static void AddParameterSegment(
            string source,
            int contentStart,
            int relativeStart,
            int relativeEnd,
            List<ParameterInfo> result)
        {
            var start = contentStart + relativeStart;
            var end = contentStart + relativeEnd;
            while (start < end && char.IsWhiteSpace(source[start]))
            {
                start++;
            }

            while (end > start && char.IsWhiteSpace(source[end - 1]))
            {
                end--;
            }

            if (start >= end)
            {
                return;
            }

            var text = source[start..end];
            var name = ExtractParameterName(source.AsSpan(start, end - start));
            result.Add(new ParameterInfo(name, text, start, end));
        }

        private static string ExtractParameterName(ReadOnlySpan<char> segment)
        {
            var context = Tokenizer.CreateContext(segment);
            var depth = 0;
            string? lastIdentifier = null;
            string? firstIdentifier = null;
            while (context.TryRead(out var token))
            {
                if (!IsIdentifierLike(token.Kind))
                {
                    if (token.Length == 1)
                    {
                        var c = segment[token.Start];
                        if (c == '=' && depth == 0)
                        {
                            break;
                        }

                        if (c is '(' or '[' or '{' or '<')
                        {
                            depth++;
                        }
                        else if (c is ')' or ']' or '}' or '>')
                        {
                            depth = Math.Max(0, depth - 1);
                        }
                    }

                    continue;
                }

                var text = segment.Slice(token.Start, token.Length).ToString();
                firstIdentifier ??= text;
                lastIdentifier = text;
            }

            return lastIdentifier ?? firstIdentifier ?? "param";
        }

        private static void CollectParameterNodes(AstNode node, ReadOnlySpan<char> source, List<ParameterInfo> results)
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                var child = node.Children[i];
                if (child.NodeType == AstNodeType.Parameter)
                {
                    var text = child.GetText(source).ToString();
                    var name = child.GetField("name") is { } named
                        ? named.GetText(source).Trim().ToString()
                        : ExtractParameterName(source.Slice(child.Start, child.Length));
                    results.Add(new ParameterInfo(name, text, child.Start, child.End));
                    continue;
                }

                CollectParameterNodes(child, source, results);
            }
        }

        private static ParameterListSpan? FindParameterList(string source, SymbolInfo symbol)
        {
            var span = source.AsSpan(symbol.Start, symbol.End - symbol.Start);
            var context = Tokenizer.CreateContext(span);
            var foundOpen = false;
            var depth = 0;
            var openOffset = 0;
            while (context.TryRead(out var token))
            {
                if (token.Kind is TokenKind.LineComment or TokenKind.BlockComment or TokenKind.DocumentationComment or TokenKind.String or TokenKind.Character)
                {
                    continue;
                }

                if (token.Length != 1)
                {
                    continue;
                }

                var c = span[token.Start];
                if (!foundOpen)
                {
                    if (c == '(')
                    {
                        foundOpen = true;
                        depth = 1;
                        openOffset = symbol.Start + token.Start;
                    }

                    continue;
                }

                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return new ParameterListSpan(openOffset, symbol.Start + token.Start);
                    }
                }
            }

            return null;
        }

        private static ParameterInfo SelectParameter(List<ParameterInfo> parameters, string? parameterName, int? index)
        {
            if (index is not null)
            {
                if (index < 0 || index >= parameters.Count)
                {
                    throw new SymbolEditException("invalid_arguments", $"Parameter index {index} is out of range (0..{Math.Max(0, parameters.Count - 1)}).");
                }

                return parameters[index.Value];
            }

            if (string.IsNullOrWhiteSpace(parameterName))
            {
                throw new SymbolEditException("invalid_arguments", "Provide 'parameter' or 'index'.");
            }

            foreach (var parameter in parameters)
            {
                if (string.Equals(parameter.Name, parameterName, StringComparison.OrdinalIgnoreCase))
                {
                    return parameter;
                }
            }

            throw new SymbolEditException("parameter_not_found", $"Parameter '{parameterName}' was not found.");
        }

        private static List<EditPoint> FindIdentifierOccurrences(string source, string name, int rangeStart, int rangeEnd)
        {
            var points = new List<EditPoint>();
            var context = Tokenizer.CreateContext(source.AsSpan());
            while (context.TryRead(out var token))
            {
                if (token.Start < rangeStart)
                {
                    continue;
                }

                if (token.Start >= rangeEnd)
                {
                    break;
                }

                if (!IsIdentifierLike(token.Kind))
                {
                    continue;
                }

                if (token.GetText(source.AsSpan()).SequenceEqual(name.AsSpan()))
                {
                    points.Add(new EditPoint(token.Start, token.Start + token.Length));
                }
            }

            return points;
        }

        private static bool IsIdentifierLike(TokenKind kind) =>
            kind is TokenKind.Identifier or TokenKind.Keyword ||
            (int)kind >= (int)TokenKind.KeywordFunction;

        private static string ApplyReplacements(string source, List<EditPoint> points, string replacement)
        {
            var builder = new StringBuilder(source.Length + points.Count * Math.Max(1, replacement.Length));
            var position = 0;
            foreach (var point in points)
            {
                builder.Append(source, position, point.Start - position);
                builder.Append(replacement);
                position = point.End;
            }

            builder.Append(source, position, source.Length - position);
            return builder.ToString();
        }

        private static MethodInsertion FindMethodInsertion(string source, SymbolInfo symbol, string methodSource)
        {
            var context = Tokenizer.CreateContext(source.AsSpan(symbol.Start, symbol.End - symbol.Start));
            var lastTokenRelativeStart = -1;
            while (context.TryRead(out var token))
            {
                if (token.Kind is TokenKind.LineComment or TokenKind.BlockComment or TokenKind.DocumentationComment)
                {
                    continue;
                }

                lastTokenRelativeStart = token.Start;
            }

            if (lastTokenRelativeStart < 0)
            {
                throw new SymbolEditException("unsupported_operation", $"Class '{symbol.Name}' has no body tokens to insert into.");
            }

            var closingOffset = symbol.Start + lastTokenRelativeStart;
            var newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var lineStart = source.LastIndexOf('\n', Math.Max(0, symbol.Start - 1)) + 1;
            var classIndent = ReadIndent(source, lineStart, symbol.Start);
            var memberIndent = classIndent + "    ";
            var indented = IndentSource(methodSource, memberIndent, newline);
            var closingLineStart = source.LastIndexOf('\n', Math.Max(0, closingOffset - 1)) + 1;
            var beforeClosing = source[closingLineStart..closingOffset];
            var closingOnlyWhitespace = string.IsNullOrWhiteSpace(beforeClosing);
            int insertOffset;
            string insertText;
            if (closingOnlyWhitespace)
            {
                insertOffset = closingLineStart;
                insertText = indented + newline;
            }
            else
            {
                insertOffset = closingOffset;
                insertText = newline + indented + newline + classIndent;
            }

            return new MethodInsertion(insertOffset, insertText);
        }

        private static string ReadIndent(string source, int lineStart, int position)
        {
            var index = lineStart;
            var builder = new StringBuilder();
            while (index < position && char.IsWhiteSpace(source[index]) && source[index] != '\r' && source[index] != '\n')
            {
                builder.Append(source[index++]);
            }

            return builder.ToString();
        }

        private static string IndentSource(string source, string indent, string newline)
        {
            var normalized = source.Replace("\r\n", "\n").Trim('\r', '\n', ' ', '\t');
            var lines = normalized.Split('\n');
            var builder = new StringBuilder();
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(newline);
                }

                var line = lines[i].TrimEnd('\r');
                if (line.Length > 0)
                {
                    builder.Append(indent);
                    builder.Append(line.TrimStart(' ', '\t'));
                }
            }

            return builder.ToString();
        }

        private static ulong BuildContainerKindMask()
        {
            var mask = 0UL;
            foreach (var type in new[]
                     {
                         AstNodeType.Namespace,
                         AstNodeType.Module,
                         AstNodeType.Package,
                         AstNodeType.Class,
                         AstNodeType.Interface,
                         AstNodeType.Struct,
                         AstNodeType.Enum,
                         AstNodeType.Record,
                         AstNodeType.Trait
                     })
            {
                mask |= 1UL << (int)type;
            }

            return mask;
        }

        private static JsonObject SymbolJson(SymbolInfo symbol) => new()
        {
            ["name"] = symbol.Name,
            ["qualifiedName"] = symbol.QualifiedName,
            ["kind"] = symbol.Kind,
            ["start"] = symbol.Start,
            ["end"] = symbol.End,
            ["line"] = symbol.Line,
            ["column"] = symbol.Column
        };

        private static JsonArray ParametersJson(List<ParameterInfo> parameters)
        {
            var array = new JsonArray();
            foreach (var parameter in parameters)
            {
                array.Add(new JsonObject
                {
                    ["name"] = parameter.Name,
                    ["text"] = parameter.Text,
                    ["start"] = parameter.Start,
                    ["end"] = parameter.End
                });
            }

            return array;
        }

        private readonly record struct EditPoint(int Start, int End);

        private readonly record struct SymbolReference(string Path, int Start, int End, int Line, int Column);

        private readonly record struct MethodInsertion(int Offset, string Text);
    }
}
