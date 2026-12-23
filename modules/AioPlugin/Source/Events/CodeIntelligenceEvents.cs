using System.Text.Json.Nodes;
using AIO.Sdk;
using AIO.Sdk.Eventing;
using AioMcp.Plugins.CodeIntelligence.Files;
using AioMcp.Plugins.CodeIntelligence.Sdk.Events;

namespace AioMcp.Plugins.CodeIntelligence.Events
{
    /// <summary>
    /// Host-bus carrier event that transports named Code Intelligence file events through the
    /// AIO MCP shared event bus without exposing the MCP SDK bus contract to language plugins.
    /// </summary>
    internal sealed record CodeIntelligenceBusEvent : AioEvent
    {
        /// <inheritdoc />
        public override string EventType => "codeintelligence.event";

        /// <summary>Gets the colon-delimited Code Intelligence event name.</summary>
        public required string EventName { get; init; }

        /// <summary>Gets the file data for the event.</summary>
        public required CodeFileEvent File { get; init; }

        /// <summary>Gets the mutable response collecting notices from handlers.</summary>
        public required CodeResponse Response { get; init; }
    }

    /// <summary>
    /// Bridges Code Intelligence SDK event subscriptions onto the host's shared event bus.
    /// </summary>
    internal sealed class CodeIntelligenceEvents : ICodeIntelligenceEvents, IDisposable
    {
        private readonly IEventBus? _bus;
        private readonly IPluginLogger? _logger;
        private readonly IDisposable? _busSubscription;
        private readonly object _gate = new();
        private readonly Dictionary<string, List<Func<CodeFileEvent, CodeResponse, CancellationToken, Task>>> _handlers
            = new(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        /// <summary>Creates an event bridge backed by the supplied host event bus.</summary>
        /// <param name="bus">The host event bus, or null when unavailable in isolated tests.</param>
        /// <param name="logger">Optional logger for handler failures.</param>
        internal CodeIntelligenceEvents(IEventBus? bus, IPluginLogger? logger)
        {
            _bus = bus;
            _logger = logger;
            if (_bus is not null)
            {
                _busSubscription = _bus.Subscribe<CodeIntelligenceBusEvent>(HandleAsync);
            }
        }

        /// <inheritdoc />
        public IDisposable On(string eventName, Action<CodeFileEvent, CodeResponse> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            return RegisterCore(eventName, (file, response, _) =>
            {
                handler(file, response);
                return Task.CompletedTask;
            });
        }

        /// <inheritdoc />
        public IDisposable On(string eventName, Func<CodeFileEvent, CodeResponse, CancellationToken, Task> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            return RegisterCore(eventName, handler);
        }

        private IDisposable RegisterCore(
            string eventName,
            Func<CodeFileEvent, CodeResponse, CancellationToken, Task> handler)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (!_handlers.TryGetValue(eventName, out var handlers))
                {
                    handlers = [];
                    _handlers[eventName] = handlers;
                }

                handlers.Add(handler);
            }

            return new Subscription(this, eventName, handler);
        }

        private async Task HandleAsync(CodeIntelligenceBusEvent busEvent, CancellationToken cancellationToken)
        {
            Func<CodeFileEvent, CodeResponse, CancellationToken, Task>[] snapshot;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                snapshot = _handlers.TryGetValue(busEvent.EventName, out var handlers)
                    ? handlers.ToArray()
                    : [];
            }

            foreach (var handler in snapshot)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await handler(busEvent.File, busEvent.Response, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _logger?.Warn(
                        $"Code Intelligence event handler for '{busEvent.EventName}' failed: {ex.Message}");
                }
            }
        }

        private void Remove(string eventName, Func<CodeFileEvent, CodeResponse, CancellationToken, Task> handler)
        {
            lock (_gate)
            {
                if (_handlers.TryGetValue(eventName, out var handlers))
                {
                    handlers.Remove(handler);
                    if (handlers.Count == 0)
                    {
                        _handlers.Remove(eventName);
                    }
                }
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _handlers.Clear();
            }

            _busSubscription?.Dispose();
        }

        private sealed class Subscription(
            CodeIntelligenceEvents owner,
            string eventName,
            Func<CodeFileEvent, CodeResponse, CancellationToken, Task> handler) : IDisposable
        {
            private int _disposed;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    owner.Remove(eventName, handler);
                }
            }
        }
    }

    /// <summary>
    /// Publishes Code Intelligence file events through the host bus and returns collected notices.
    /// </summary>
    internal static class CodeIntelligenceEventDispatcher
    {
        /// <summary>Dispatches a file edit event and returns the populated response.</summary>
        internal static async Task<CodeResponse> DispatchFileEditAsync(
            IPluginContext services,
            string relativePath,
            string absolutePath,
            string operation,
            string? content,
            JsonObject? details,
            CancellationToken cancellationToken)
        {
            var response = new CodeResponse();
            var bus = services.Events;
            if (bus is null)
            {
                return response;
            }

            var languageId = FileExtensionRuntime.GetLanguageId(relativePath);
            var eventName = CodeFileEvents.For(languageId, CodeFileEvents.EditOperation);
            var busEvent = new CodeIntelligenceBusEvent
            {
                SourcePluginId = services.PluginId,
                EventName = eventName,
                File = new CodeFileEvent
                {
                    Path = relativePath,
                    AbsolutePath = absolutePath,
                    LanguageId = languageId,
                    Operation = operation,
                    Content = content,
                    Details = details
                },
                Response = response
            };

            try
            {
                await bus.PublishAsync(busEvent, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                services.Logger?.Warn($"Code Intelligence event '{eventName}' failed: {ex.Message}");
            }

            return response;
        }
    }
}
