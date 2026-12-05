// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using PullRequestReviewer.Configuration;
using ReactiveUI.Primitives.Signals;

namespace PullRequestReviewer.Security;

/// <summary>Pure managed outbound WebSocket relay client requiring zero external CLI binaries on Windows or Linux.</summary>
[DebuggerDisplay("OutboundRelayTunnelProvider: Endpoint={_options.ManagedRelayEndpoint}")]
public sealed class OutboundRelayTunnelProvider : IRemoteAccessProvider
{
    /// <summary>Tunnel options.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Factory producing an <see cref="HttpClient"/> targeting local Kestrel.</summary>
    private readonly Func<HttpClient> _localHttpClientFactory;

    /// <summary>Initializes a new instance of the <see cref="OutboundRelayTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    public OutboundRelayTunnelProvider(TunnelOptions options)
        : this(options, static () => new HttpClient())
    {
    }

    /// <summary>Initializes a new instance of the <see cref="OutboundRelayTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="localHttpClientFactory">Creates the local loopback forwarding <see cref="HttpClient"/>.</param>
    public OutboundRelayTunnelProvider(TunnelOptions options, Func<HttpClient> localHttpClientFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(localHttpClientFactory);
        _options = options;
        _localHttpClientFactory = localHttpClientFactory;
    }

    /// <inheritdoc/>
    public TunnelProviderKind Kind => TunnelProviderKind.ManagedRelay;

    /// <inheritdoc/>
    public string DisplayName => "Managed Outbound WebSocket Relay (pure .NET, no CLI binary)";

    /// <inheritdoc/>
    public bool SupportsServerSentEvents => false;

    /// <inheritdoc/>
    public TunnelProviderAvailability CheckAvailability()
    {
        var validUri = Uri.TryCreate(_options.ManagedRelayEndpoint, UriKind.Absolute, out var uri)
            && uri.Scheme is "wss" or "ws";
        const string hint = "Set Tunnel:ManagedRelayEndpoint (wss://...) and Tunnel:ManagedRelayToken to connect to a self-hosted relay.";
        return new(Kind, DisplayName, validUri, SupportsServerSentEvents, _options.ManagedRelayEndpoint, hint);
    }

    /// <inheritdoc/>
    public async Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        if (!Uri.TryCreate(_options.ManagedRelayEndpoint, UriKind.Absolute, out var relayUri))
        {
            throw new InvalidOperationException("TunnelOptions.ManagedRelayEndpoint must be a valid ws:// or wss:// URI.");
        }

        var socket = new ClientWebSocket();
        if (!string.IsNullOrWhiteSpace(_options.ManagedRelayToken))
        {
            socket.Options.SetRequestHeader("Authorization", $"Bearer {_options.ManagedRelayToken.Trim()}");
        }

        try
        {
            await socket.ConnectAsync(relayUri, cancellationToken).ConfigureAwait(false);
            return new RelaySession(socket, localOrigin, _options.ConfiguredPublicUrl, _localHttpClientFactory());
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Active outbound WebSocket pump forwarding relay requests to <c>localOrigin</c>.</summary>
    private sealed class RelaySession : IRemoteAccessSession
    {
        /// <summary>Receive buffer byte size for WebSocket frames.</summary>
        private const int ReceiveChunkSize = 16_384;

        /// <summary>Header added to locally forwarded relay requests so Kestrel treats them as external.</summary>
        private const string RelayMarkerHeader = "X-Forwarded-Proto";

        /// <summary>Connected WebSocket.</summary>
        private readonly ClientWebSocket _socket;

        /// <summary>Local Kestrel base URI.</summary>
        private readonly Uri _localOrigin;

        /// <summary>HTTP client talking to local Kestrel.</summary>
        private readonly HttpClient _httpClient;

        /// <summary>Public URL signal.</summary>
        private readonly BehaviorSignal<string?> _publicUrls;

        /// <summary>Pump cancellation source.</summary>
        private readonly CancellationTokenSource _pumpCts = new();

        /// <summary>Background pump task.</summary>
        private readonly Task<int> _pumpTask;

        /// <summary>Atomic disposal guard.</summary>
        private int _disposed;

        /// <summary>Initializes a new instance of the <see cref="RelaySession"/> class.</summary>
        /// <param name="socket">Input socket value.</param>
        /// <param name="localOrigin">Input local origin value.</param>
        /// <param name="configuredUrl">Input configured url value.</param>
        /// <param name="httpClient">Input http client value.</param>
        public RelaySession(ClientWebSocket socket, Uri localOrigin, string? configuredUrl, HttpClient httpClient)
        {
            _socket = socket;
            _localOrigin = localOrigin;
            _httpClient = httpClient;
            _publicUrls = new(string.IsNullOrWhiteSpace(configuredUrl) ? null : configuredUrl.Trim());
            _pumpTask = RunPumpAsync(_pumpCts.Token);
        }

        /// <inheritdoc/>
        public IObservable<string?> PublicUrls => _publicUrls;

        /// <inheritdoc/>
        public Task<int> Completion => _pumpTask;

        /// <inheritdoc/>
        public async Task StopAsync(CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            await _pumpCts.CancelAsync().ConfigureAwait(false);
            if (_socket.State == WebSocketState.Open)
            {
                try
                {
                    await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", cancellationToken).ConfigureAwait(false);
                }
                catch (WebSocketException)
                {
                    // Socket closed concurrently.
                }
            }

            _ = await _pumpTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            await _pumpCts.CancelAsync().ConfigureAwait(false);
            _socket.Dispose();
            _ = await _pumpTask.ConfigureAwait(false);
            _httpClient.Dispose();
            _pumpCts.Dispose();
            _publicUrls.Dispose();
        }

        /// <summary>Reads JSON frames from the relay and dispatches local Kestrel calls.</summary>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>A task resolving to the operation outcome.</returns>
        private async Task<int> RunPumpAsync(CancellationToken cancellationToken)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(ReceiveChunkSize);
            try
            {
                while (!cancellationToken.IsCancellationRequested && _socket.State == WebSocketState.Open)
                {
                    var messageJson = await ReadNextTextFrameAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (messageJson is null)
                    {
                        return 0;
                    }

                    await HandleFrameAsync(messageJson, cancellationToken).ConfigureAwait(false);
                }

                return 0;
            }
            catch (OperationCanceledException)
            {
                return 0;
            }
            catch (WebSocketException)
            {
                return 1;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        /// <summary>Reads a single complete UTF-8 text WebSocket message.</summary>
        /// <param name="buffer">Input buffer value.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>A task resolving to the operation outcome.</returns>
        private async Task<string?> ReadNextTextFrameAsync(byte[] buffer, CancellationToken cancellationToken)
        {
            await using var memory = new MemoryStream();
            while (true)
            {
                var result = await _socket.ReceiveAsync(buffer.AsMemory(0, ReceiveChunkSize), cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                await memory.WriteAsync(buffer.AsMemory(0, result.Count), cancellationToken).ConfigureAwait(false);
                if (result.EndOfMessage)
                {
                    return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
                }
            }
        }

        /// <summary>Processes a decoded relay frame.</summary>
        /// <param name="json">Input json value.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        private async Task HandleFrameAsync(string json, CancellationToken cancellationToken)
        {
            var frame = JsonSerializer.Deserialize(json, RelayTunnelJsonContext.Default.RelayTunnelMessage);
            if (frame is null)
            {
                return;
            }

            if (string.Equals(frame.Kind, "welcome", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(frame.PublicUrl))
            {
                _publicUrls.OnNext(frame.PublicUrl.Trim());
                return;
            }

            if (!string.Equals(frame.Kind, "request", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(frame.RequestId))
            {
                return;
            }

            var reply = await ForwardToLocalKestrelAsync(frame, cancellationToken).ConfigureAwait(false);
            var payload = JsonSerializer.SerializeToUtf8Bytes(reply, RelayTunnelJsonContext.Default.RelayTunnelMessage);
            await _socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Forwards an incoming relay HTTP request to local Kestrel, marking it as external.</summary>
        /// <param name="incoming">Input incoming value.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>A task resolving to the operation outcome.</returns>
        private async Task<RelayTunnelMessage> ForwardToLocalKestrelAsync(
            RelayTunnelMessage incoming,
            CancellationToken cancellationToken)
        {
            var targetUri = new Uri(_localOrigin, incoming.PathAndQuery ?? "/");
            using var request = new HttpRequestMessage(new HttpMethod(incoming.Method ?? "GET"), targetUri);
            _ = request.Headers.TryAddWithoutValidation(RelayMarkerHeader, "https");

            if (incoming.Headers is not null)
            {
                foreach (var header in incoming.Headers)
                {
                    _ = request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            if (!string.IsNullOrEmpty(incoming.BodyBase64))
            {
                request.Content = new ByteArrayContent(Convert.FromBase64String(incoming.BodyBase64));
            }

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var bodyBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var replyHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var header in response.Headers)
            {
                replyHeaders[header.Key] = string.Join(",", header.Value);
            }

            foreach (var header in response.Content.Headers)
            {
                replyHeaders[header.Key] = string.Join(",", header.Value);
            }

            return new()
            {
                Kind = "response",
                RequestId = incoming.RequestId,
                StatusCode = (int)response.StatusCode,
                Headers = replyHeaders,
                BodyBase64 = bodyBytes.Length == 0 ? null : Convert.ToBase64String(bodyBytes),
            };
        }
    }
}
