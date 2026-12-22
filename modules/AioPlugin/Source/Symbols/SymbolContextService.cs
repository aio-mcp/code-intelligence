using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Symbols
{
    internal sealed record SymbolReferenceInfo(
        string Path,
        int Start,
        int End,
        int Line,
        int Column,
        string Context);

    internal sealed class SymbolContextOutcome
    {
        internal required SymbolReadOutcome Read { get; init; }
        internal List<SymbolInfo> Containers { get; } = [];
        internal List<SymbolInfo> Siblings { get; } = [];
        internal List<SymbolReferenceInfo> References { get; } = [];
        internal int FilesScanned { get; set; }
        internal bool ReferencesTruncated { get; set; }
    }

    internal sealed class SymbolContextResult
    {
        internal SymbolContextOutcome? Outcome { get; init; }
        internal string? ErrorCode { get; init; }
        internal string? Error { get; init; }
    }

    /// <summary>
    /// Provides targeted structural context for one symbol: declaration with comment, containing
    /// namespaces/types, sibling members and identifier references across project files matched by
    /// registered file handlers.
    /// </summary>
    internal static class SymbolContextService
    {
        private const int MaxScannedFiles = 2000;

        internal static async Task<SymbolContextResult> BuildAsync(
            string rootPath,
            string absolutePath,
            string name,
            IReadOnlyList<string> kinds,
            bool includeComment,
            bool includeReferences,
            int maxReferences,
            CancellationToken cancellationToken)
        {
            var read = await SymbolService.ReadAsync(
                rootPath, absolutePath, name, kinds, includeComment, cancellationToken);
            if (read.Outcome is null)
            {
                return new SymbolContextResult { ErrorCode = read.ErrorCode, Error = read.Error };
            }

            var outcome = new SymbolContextOutcome { Read = read.Outcome };
            var source = await File.ReadAllTextAsync(absolutePath, cancellationToken);
            var relativePath = Path.GetRelativePath(rootPath, absolutePath).Replace('\\', '/');
            var parsed = GrammarRuntime.Engine.Parse(source.AsSpan());
            if (parsed.Success && parsed.Root is not null)
            {
                var allSymbols = SymbolService.ExtractSymbols(
                    source.AsSpan(), parsed.Root, relativePath, SymbolService.AllSymbolTypesMask());
                PopulateContainmentAndSiblings(outcome, read.Outcome.Symbol, allSymbols);
            }

            if (includeReferences)
            {
                await PopulateReferencesAsync(
                    rootPath, outcome, read.Outcome.Symbol, maxReferences, cancellationToken);
            }

            return new SymbolContextResult { Outcome = outcome };
        }

        private static void PopulateContainmentAndSiblings(
            SymbolContextOutcome outcome,
            SymbolInfo selected,
            List<SymbolInfo> allSymbols)
        {
            foreach (var candidate in allSymbols)
            {
                if (candidate.Start <= selected.Start && candidate.End >= selected.End &&
                    !ReferenceEquals(candidate, selected) &&
                    (candidate.Start != selected.Start || candidate.End != selected.End))
                {
                    outcome.Containers.Add(candidate);
                }
            }

            outcome.Containers.Sort((left, right) =>
                (left.End - left.Start).CompareTo(right.End - right.Start));

            var directParent = outcome.Containers.FirstOrDefault();
            foreach (var candidate in allSymbols)
            {
                if (ReferenceEquals(candidate, selected) || outcome.Containers.Contains(candidate))
                {
                    continue;
                }

                if (ReferenceEquals(FindDirectParent(candidate, allSymbols), directParent))
                {
                    outcome.Siblings.Add(candidate);
                }
            }

            outcome.Siblings.Sort((left, right) => left.Start.CompareTo(right.Start));
        }

        private static SymbolInfo? FindDirectParent(SymbolInfo symbol, List<SymbolInfo> allSymbols)
        {
            SymbolInfo? parent = null;
            foreach (var candidate in allSymbols)
            {
                if (ReferenceEquals(candidate, symbol) ||
                    candidate.Start > symbol.Start || candidate.End < symbol.End)
                {
                    continue;
                }

                if (candidate.Start == symbol.Start && candidate.End == symbol.End)
                {
                    continue;
                }

                if (parent is null || (candidate.End - candidate.Start) < (parent.End - parent.Start))
                {
                    parent = candidate;
                }
            }

            return parent;
        }

        private static async Task PopulateReferencesAsync(
            string rootPath,
            SymbolContextOutcome outcome,
            SymbolInfo symbol,
            int maxReferences,
            CancellationToken cancellationToken)
        {
            var name = symbol.Name;
            var files = SymbolService.EnumerateCandidateFiles(rootPath, null, null)
                .Where(file => FileExtensionRuntime.IsHandled(file))
                .OrderBy(file => file, StringComparer.Ordinal)
                .ToList();

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (outcome.FilesScanned >= MaxScannedFiles)
                {
                    outcome.ReferencesTruncated = true;
                    break;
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
                var context = Tokenizer.CreateContext(source.AsSpan());
                while (context.TryRead(out var token))
                {
                    if (token.Kind != TokenKind.Identifier || token.Length != name.Length)
                    {
                        continue;
                    }

                    var text = source.AsSpan(token.Start, token.Length);
                    if (!text.Equals(name.AsSpan(), StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var declaredName = symbol.Node.GetField("name");
                    if (string.Equals(relativePath, symbol.Path, StringComparison.Ordinal) &&
                        declaredName is not null &&
                        token.Start >= declaredName.Start &&
                        token.Start + token.Length <= declaredName.End)
                    {
                        continue;
                    }

                    var (line, column) = SymbolService.GetLineColumn(source.AsSpan(), token.Start);
                    outcome.References.Add(new SymbolReferenceInfo(
                        relativePath,
                        token.Start,
                        token.Start + token.Length,
                        line,
                        column,
                        ExtractLineContext(source, token.Start)));

                    if (outcome.References.Count >= maxReferences)
                    {
                        outcome.ReferencesTruncated = true;
                        return;
                    }
                }
            }
        }

        private static string ExtractLineContext(string source, int offset)
        {
            var lineStart = offset;
            while (lineStart > 0 && source[lineStart - 1] is not ('\n' or '\r'))
            {
                lineStart--;
            }

            var lineEnd = offset;
            while (lineEnd < source.Length && source[lineEnd] is not ('\n' or '\r'))
            {
                lineEnd++;
            }

            var line = source[lineStart..lineEnd].Trim();
            return line.Length <= 240 ? line : line[..240] + "...";
        }

        internal static JsonObject SymbolJson(SymbolInfo symbol) => new()
        {
            ["name"] = symbol.Name,
            ["qualifiedName"] = symbol.QualifiedName,
            ["kind"] = symbol.Kind,
            ["path"] = symbol.Path,
            ["start"] = symbol.Start,
            ["end"] = symbol.End,
            ["line"] = symbol.Line,
            ["column"] = symbol.Column
        };
    }
}
