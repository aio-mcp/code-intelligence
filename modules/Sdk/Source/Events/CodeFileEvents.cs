using System.Text.Json.Nodes;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Events
{
    /// <summary>
    /// A language plugin that wants to subscribe to Code Intelligence events implements this
    /// interface alongside its syntax, grammar or file extension contracts.
    /// </summary>
    /// <remarks>
    /// The Code Intelligence core plugin supplies an <see cref="ICodeIntelligenceEvents"/>
    /// instance during startup. Subscriptions are kept inside the core plugin and backed by the
    /// host's shared event bus, so language plugins never reference the AIO MCP SDK directly.
    /// </remarks>
    public interface ICodeIntelligenceEventContributor
    {
        /// <summary>
        /// Registers event subscriptions with the supplied event surface.
        /// </summary>
        /// <param name="events">The event surface provided by the Code Intelligence core plugin.</param>
        void RegisterEvents(ICodeIntelligenceEvents events);
    }

    /// <summary>
    /// Event subscription surface passed to language plugins by the Code Intelligence core plugin.
    /// </summary>
    /// <remarks>
    /// Event names use a colon-delimited convention such as <c>file:csharp:edit</c>. Helpers in
    /// <see cref="CodeFileEvents"/> build standard file event names. Handlers are invoked in
    /// subscription order; notices added to <see cref="CodeResponse"/> are attached to the
    /// capability result.
    /// </remarks>
    /// <example>
    /// <code>
    /// events.On("file:csharp:edit", (file, response) =>
    /// {
    ///     response.Notice("Do not swallow silent exceptions");
    /// });
    /// </code>
    /// </example>
    public interface ICodeIntelligenceEvents
    {
        /// <summary>
        /// Subscribes a synchronous handler to an event.
        /// </summary>
        /// <param name="eventName">The colon-delimited event name, such as <c>file:csharp:edit</c>.</param>
        /// <param name="handler">The handler receiving the file event and mutable response.</param>
        /// <returns>A subscription that unsubscribes the handler when disposed.</returns>
        IDisposable On(string eventName, Action<CodeFileEvent, CodeResponse> handler);

        /// <summary>
        /// Subscribes an asynchronous handler to an event.
        /// </summary>
        /// <param name="eventName">The colon-delimited event name, such as <c>file:csharp:edit</c>.</param>
        /// <param name="handler">The asynchronous handler receiving the file event, response and cancellation token.</param>
        /// <returns>A subscription that unsubscribes the handler when disposed.</returns>
        IDisposable On(string eventName, Func<CodeFileEvent, CodeResponse, CancellationToken, Task> handler);
    }

    /// <summary>
    /// Builds standard Code Intelligence event names.
    /// </summary>
    /// <example>
    /// <code>
    /// string eventName = CodeFileEvents.Edit("csharp"); // "file:csharp:edit"
    /// </code>
    /// </example>
    public static class CodeFileEvents
    {
        /// <summary>The operation name used for file edit events.</summary>
        public const string EditOperation = "edit";

        /// <summary>
        /// Builds a file event name for a language identifier and operation.
        /// </summary>
        /// <param name="languageId">The language identifier, such as <c>csharp</c>.</param>
        /// <param name="operation">The operation name, such as <c>edit</c>.</param>
        /// <returns>The event name in the form <c>file:{languageId}:{operation}</c>.</returns>
        public static string For(string languageId, string operation)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(languageId);
            ArgumentException.ThrowIfNullOrWhiteSpace(operation);
            return $"file:{languageId.Trim().ToLowerInvariant()}:{operation.Trim().ToLowerInvariant()}";
        }

        /// <summary>
        /// Builds the standard file edit event name for a language.
        /// </summary>
        /// <param name="languageId">The language identifier, such as <c>csharp</c>.</param>
        /// <returns>The event name <c>file:{languageId}:edit</c>.</returns>
        public static string Edit(string languageId) => For(languageId, EditOperation);
    }

    /// <summary>
    /// File data supplied to Code Intelligence event handlers.
    /// </summary>
    /// <example>
    /// <code>
    /// events.On("file:csharp:edit", (file, response) =>
    /// {
    ///     if (file.Content?.Contains("catch", StringComparison.Ordinal) == true)
    ///     {
    ///         response.Notice("Check exception handling.");
    ///     }
    /// });
    /// </code>
    /// </example>
    public sealed record CodeFileEvent
    {
        /// <summary>Gets the project-relative path using forward slashes.</summary>
        public required string Path { get; init; }

        /// <summary>Gets the resolved absolute path when available.</summary>
        public string? AbsolutePath { get; init; }

        /// <summary>Gets the language identifier associated with the file, such as <c>csharp</c>.</summary>
        public string LanguageId { get; init; } = "";

        /// <summary>Gets the file operation name, such as <c>edit</c> or an edit sub-operation.</summary>
        public string Operation { get; init; } = CodeFileEvents.EditOperation;

        /// <summary>Gets the file source content after the operation when available.</summary>
        public string? Content { get; init; }

        /// <summary>Gets optional structured operation details supplied by the publisher.</summary>
        public JsonObject? Details { get; init; }
    }

    /// <summary>
    /// A notice contributed to a capability response by an event handler.
    /// </summary>
    public sealed record CodeNotice
    {
        /// <summary>Gets the human-readable notice message.</summary>
        public required string Message { get; init; }

        /// <summary>Gets the severity label, defaulting to <c>info</c>.</summary>
        public string Severity { get; init; } = "info";

        /// <summary>Gets an optional machine-readable notice code.</summary>
        public string? Code { get; init; }
    }

    /// <summary>
    /// Mutable response passed to event handlers so they can attach notices to capability results.
    /// </summary>
    /// <example>
    /// <code>
    /// response.Notice("Do not swallow silent exceptions");
    /// response.Notice("Prefer async all the way", severity: "warning", code: "CS-ASYNC");
    /// </code>
    /// </example>
    public sealed class CodeResponse
    {
        private readonly List<CodeNotice> _notices = [];

        /// <summary>Gets the notices added so far.</summary>
        public IReadOnlyList<CodeNotice> Notices => _notices;

        /// <summary>Gets whether any notices have been added.</summary>
        public bool HasNotices => _notices.Count > 0;

        /// <summary>
        /// Adds a notice to the response.
        /// </summary>
        /// <param name="message">The human-readable notice message.</param>
        /// <param name="severity">Optional severity label; defaults to <c>info</c>.</param>
        /// <param name="code">Optional machine-readable notice code.</param>
        public void Notice(string message, string? severity = null, string? code = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            _notices.Add(new CodeNotice
            {
                Message = message,
                Severity = string.IsNullOrWhiteSpace(severity) ? "info" : severity,
                Code = string.IsNullOrWhiteSpace(code) ? null : code
            });
        }
    }
}
