using System.Collections.Generic;
using System.Linq;
using AioMcp.Plugins.CodeIntelligence.Sdk.Files;
using AioMcp.Plugins.CodeIntelligence.Symbols;

namespace AioMcp.Plugins.CodeIntelligence.Files
{
    /// <summary>
    /// Tracks registered file-extension handlers and matches project files to capable handlers.
    /// </summary>
    /// <remarks>
    /// Handler patterns support exact extensions (<c>.cs</c>), filename wildcards (<c>*.cs</c>),
    /// <c>?</c> wildcards and <c>*</c>. Matching is case-insensitive. This is the central place that
    /// decides whether code intelligence can edit or parse a given file.
    /// </remarks>
    internal static class FileExtensionRuntime
    {
        private const string LanguageSupportUrl = "https://aio-mcp.github.io/code-intelligence/language-support/";

        private static readonly object Gate = new();
        private static readonly List<IFileExtensionHandler> Handlers = [];

        /// <summary>Gets whether any file extension handler is registered.</summary>
        internal static bool HasHandlers
        {
            get
            {
                lock (Gate)
                {
                    return Handlers.Count > 0;
                }
            }
        }

        /// <summary>Returns the distinct file extension/pattern strings advertised by registered handlers.</summary>
        internal static IReadOnlyList<string> GetSupportedPatterns()
        {
            lock (Gate)
            {
                return Handlers
                    .SelectMany(handler => handler.GetSupportedExtensions() ?? [])
                    .Where(pattern => !string.IsNullOrWhiteSpace(pattern))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(pattern => pattern, StringComparer.Ordinal)
                    .ToList();
            }
        }

        /// <summary>Registers a file extension handler.</summary>
        /// <param name="handler">The handler to register.</param>
        internal static void Register(IFileExtensionHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            lock (Gate)
            {
                if (!Handlers.Contains(handler))
                {
                    Handlers.Add(handler);
                }
            }
        }

        /// <summary>Clears all registered handlers. Intended for isolated tests.</summary>
        internal static void Reset()
        {
            lock (Gate)
            {
                Handlers.Clear();
            }
        }

        /// <summary>Returns the first handler whose patterns match the supplied path, if any.</summary>
        /// <param name="path">The file path or filename to test.</param>
        /// <returns>A matching handler, or <see langword="null"/> when none supports the file.</returns>
        internal static IFileExtensionHandler? FindHandler(string path)
        {
            IFileExtensionHandler[] snapshot;
            lock (Gate)
            {
                if (Handlers.Count == 0)
                {
                    return null;
                }

                snapshot = Handlers.ToArray();
            }

            foreach (var handler in snapshot)
            {
                if (MatchesHandler(handler, path))
                {
                    return handler;
                }
            }

            return null;
        }

        /// <summary>Determines whether any registered handler supports the supplied path.</summary>
        /// <param name="path">The file path or filename to test.</param>
        /// <returns><see langword="true"/> when at least one handler matches.</returns>
        internal static bool IsHandled(string path) => FindHandler(path) is not null;

        /// <summary>
        /// Gets the language identifier used in Code Intelligence event names for a file.
        /// </summary>
        /// <param name="path">The project-relative file path.</param>
        /// <returns>The handler's declared language id, or the lowercase extension fallback.</returns>
        internal static string GetLanguageId(string path)
        {
            var handler = FindHandler(path);
            if (handler is ILanguageFileExtensionHandler languageHandler &&
                !string.IsNullOrWhiteSpace(languageHandler.LanguageId))
            {
                return languageHandler.LanguageId.Trim().ToLowerInvariant();
            }

            var extension = Path.GetExtension(path).TrimStart('.');
            return string.IsNullOrWhiteSpace(extension) ? "unknown" : extension.ToLowerInvariant();
        }

        /// <summary>
        /// Builds a user-facing message explaining that no registered module handles a file type.
        /// </summary>
        /// <param name="path">The unsupported file path.</param>
        /// <returns>A message with documentation guidance and an offer to create a handler module.</returns>
        internal static string BuildNoHandlerMessage(string path)
        {
            var extension = Path.GetExtension(path);
            var display = string.IsNullOrWhiteSpace(extension) ? Path.GetFileName(path) : extension;
            var supported = GetSupportedPatternSummary();
            return $"No registered code intelligence module can handle file type '{display}'. " +
                   $"{supported}Find or install a language module that implements IFileExtensionHandler for this extension, " +
                   $"or review the language support documentation at {LanguageSupportUrl}. " +
                   "Would you like to create a file handler module for this file type?";
        }

        private static string GetSupportedPatternSummary()
        {
            var patterns = new List<string>();
            lock (Gate)
            {
                foreach (var handler in Handlers)
                {
                    var supported = handler.GetSupportedExtensions();
                    if (supported is null)
                    {
                        continue;
                    }

                    foreach (var pattern in supported)
                    {
                        if (!string.IsNullOrWhiteSpace(pattern) && !patterns.Contains(pattern, StringComparer.OrdinalIgnoreCase))
                        {
                            patterns.Add(pattern);
                        }
                    }
                }
            }

            return patterns.Count == 0
                ? "No file extension handlers are currently registered. "
                : $"Currently supported patterns: {string.Join(", ", patterns)}. ";
        }

        private static bool MatchesHandler(IFileExtensionHandler handler, string path)
        {
            var patterns = handler.GetSupportedExtensions();
            if (patterns is null)
            {
                return false;
            }

            var fileName = Path.GetFileName(path);
            var extension = Path.GetExtension(path);
            foreach (var raw in patterns)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var pattern = raw.Trim().Replace('\\', '/');
                if (pattern == "*")
                {
                    return true;
                }

                if (pattern.Contains('/'))
                {
                    var normalizedPath = path.Replace('\\', '/');
                    if (SymbolService.WildcardMatch(pattern, normalizedPath) ||
                        SymbolService.WildcardMatch(pattern, fileName))
                    {
                        return true;
                    }

                    continue;
                }

                if (pattern.Contains('*') || pattern.Contains('?'))
                {
                    if (SymbolService.WildcardMatch(pattern, fileName) ||
                        SymbolService.WildcardMatch(pattern, extension))
                    {
                        return true;
                    }

                    continue;
                }

                if (pattern.StartsWith('.'))
                {
                    if (string.Equals(extension, pattern, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                else if (string.Equals(extension, "." + pattern, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(fileName, pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
