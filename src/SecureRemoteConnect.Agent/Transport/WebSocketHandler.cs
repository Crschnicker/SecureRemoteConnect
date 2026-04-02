using System.Net.WebSockets;
using System.Threading.Channels;
using SecureRemoteConnect.Agent.Auth;
using SecureRemoteConnect.Agent.Capture;
using SecureRemoteConnect.Agent.Input;

namespace SecureRemoteConnect.Agent.Transport;

/// <summary>
/// Handles WebSocket authentication and bidirectional message routing.
/// </summary>
public static class WebSocketHandler
{
    /// <summary>
    /// Handles an already-accepted WebSocket connection.
    /// Performs token authentication, then runs concurrent send/receive loops.
    /// </summary>
    public static async Task HandleAsync(
        WebSocket ws,
        AuthService authService,
        ConnectionManager connectionManager,
        InputInjector inputInjector,
        IScreenCapture screenCapture,
        IConfiguration configuration,
        ILogger logger,
        string clientIp,
        CancellationToken appStopping)
    {
        logger.LogInformation("AUDIT: WebSocket handler started. ClientIp={ClientIp}", clientIp);

        string? sessionToken = null;
        try
        {
            // 1. Authenticate: first message must be AUTH_TOKEN
            sessionToken = await AuthenticateAsync(ws, authService, clientIp, logger, appStopping);
            if (sessionToken is null)
            {
                await CloseWebSocketAsync(ws, WebSocketCloseStatus.PolicyViolation, "Authentication failed.");
                return;
            }

            // 2. Register connection
            if (!connectionManager.AddConnection(sessionToken, ws, clientIp))
            {
                logger.LogWarning("AUDIT: Duplicate session connection rejected. ClientIp={ClientIp}", clientIp);
                await CloseWebSocketAsync(ws, WebSocketCloseStatus.PolicyViolation, "Session already connected.");
                return;
            }

            // 3. Create outbound message channel
            var outboundChannel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            });

            var connInfo = connectionManager.GetConnection(sessionToken);
            if (connInfo is null)
            {
                logger.LogError("AUDIT: Connection info missing after registration. ClientIp={ClientIp}", clientIp);
                return;
            }

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                appStopping, connInfo.CancellationTokenSource.Token);
            var ct = linkedCts.Token;

            // 4. Run concurrent send/receive loops
            var receiveTask = ReceiveLoopAsync(ws, sessionToken, inputInjector, screenCapture,
                outboundChannel.Writer, logger, ct);
            var sendTask = SendLoopAsync(ws, outboundChannel.Reader, logger, ct);

            // Wait for either task to complete (disconnect or error)
            await Task.WhenAny(receiveTask, sendTask);

            // Cancel the other task
            await linkedCts.CancelAsync();

            // Allow tasks to finish gracefully
            await Task.WhenAll(
                receiveTask.ContinueWith(_ => { }, TaskScheduler.Default),
                sendTask.ContinueWith(_ => { }, TaskScheduler.Default));
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("AUDIT: WebSocket session cancelled. ClientIp={ClientIp}", clientIp);
        }
        catch (WebSocketException ex)
        {
            logger.LogWarning(ex, "AUDIT: WebSocket error. ClientIp={ClientIp}", clientIp);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AUDIT: Unexpected error in WebSocket handler. ClientIp={ClientIp}", clientIp);
        }
        finally
        {
            // 5. Cleanup
            if (sessionToken is not null)
            {
                connectionManager.RemoveConnection(sessionToken);
                logger.LogInformation("AUDIT: Session cleaned up. ClientIp={ClientIp}", clientIp);
            }

            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await CloseWebSocketAsync(ws, WebSocketCloseStatus.NormalClosure, "Session ended.");
            }

            ws.Dispose();
        }
    }

    /// <summary>
    /// Writes a message to the outbound channel for delivery to the client.
    /// Can be called from external code (e.g., AgentWorker pushing frames).
    /// </summary>
    public static async ValueTask QueueOutboundMessageAsync(
        ChannelWriter<byte[]> writer, byte[] message, CancellationToken ct = default)
    {
        await writer.WriteAsync(message, ct);
    }

    #region Authentication

    private static async Task<string?> AuthenticateAsync(
        WebSocket ws, AuthService authService, string clientIp,
        ILogger logger, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        var result = await ws.ReceiveAsync(buffer, ct);

        if (result.MessageType == WebSocketMessageType.Close)
        {
            logger.LogInformation("AUDIT: Client disconnected before authentication. ClientIp={ClientIp}", clientIp);
            return null;
        }

        if (result.Count < 2)
        {
            logger.LogWarning("AUDIT: Auth message too short. ClientIp={ClientIp}", clientIp);
            await SendAuthResult(ws, false, ct);
            return null;
        }

        byte msgType = buffer[0];

        if (msgType != MessageProtocol.MSG_AUTH_TOKEN)
        {
            logger.LogWarning("AUDIT: Expected AUTH_TOKEN (0x11), got 0x{Type:X2}. ClientIp={ClientIp}",
                msgType, clientIp);
            await SendAuthResult(ws, false, ct);
            return null;
        }

        string token = MessageProtocol.ParseAuthToken(new ReadOnlySpan<byte>(buffer, 0, result.Count));

        var session = authService.ValidateToken(token);
        if (session is null)
        {
            logger.LogWarning("AUDIT: Invalid auth token. ClientIp={ClientIp}", clientIp);
            await SendAuthResult(ws, false, ct);
            return null;
        }

        logger.LogInformation("AUDIT: WebSocket authenticated. ClientIp={ClientIp}", clientIp);
        await SendAuthResult(ws, true, ct);
        return token;
    }

    private static async Task SendAuthResult(WebSocket ws, bool success, CancellationToken ct)
    {
        byte[] response = MessageProtocol.SerializeAuthResult(success);
        await ws.SendAsync(response, WebSocketMessageType.Binary, true, ct);
    }

    #endregion

    #region Receive Loop

    private static async Task ReceiveLoopAsync(
        WebSocket ws, string sessionToken, InputInjector inputInjector,
        IScreenCapture screenCapture, ChannelWriter<byte[]> outboundWriter,
        ILogger logger, CancellationToken ct)
    {
        byte[] buffer = new byte[8192];

        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var result = await ws.ReceiveAsync(buffer, ct);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    logger.LogInformation("AUDIT: Client initiated close. Token={TokenPrefix}...",
                        sessionToken[..Math.Min(8, sessionToken.Length)]);
                    break;
                }

                if (result.Count < 1)
                    continue;

                byte msgType = buffer[0];

                switch (msgType)
                {
                    case MessageProtocol.MSG_INPUT:
                        var inputMsg = MessageProtocol.ParseInputMessage(new ReadOnlySpan<byte>(buffer, 0, result.Count));
                        inputInjector.InjectInput(inputMsg);
                        break;

                    case MessageProtocol.MSG_MONITOR_SELECT:
                        byte monitorIndex = buffer[1];
                        logger.LogInformation("AUDIT: Monitor select requested. Index={Index}", monitorIndex);
                        screenCapture.Initialize(monitorIndex);
                        break;

                    case MessageProtocol.MSG_CLIPBOARD_DATA:
                        string clipText = MessageProtocol.ParseClipboardData(new ReadOnlySpan<byte>(buffer, 0, result.Count));
                        logger.LogInformation("AUDIT: Clipboard data received. Length={Length}", clipText.Length);
                        // Clipboard set must run on an STA thread
                        var thread = new Thread(() =>
                        {
                            try
                            {
                                System.Windows.Forms.Clipboard.SetText(clipText);
                            }
                            catch (Exception ex)
                            {
                                logger.LogError(ex, "Failed to set clipboard text.");
                            }
                        });
                        thread.SetApartmentState(ApartmentState.STA);
                        thread.Start();
                        break;

                    case MessageProtocol.MSG_PING:
                        long timestamp = MessageProtocol.ParsePingTimestamp(new ReadOnlySpan<byte>(buffer, 0, result.Count));
                        byte[] pong = MessageProtocol.SerializePing(timestamp);
                        await outboundWriter.WriteAsync(pong, ct);
                        break;

                    default:
                        logger.LogWarning("AUDIT: Unknown message type 0x{Type:X2} received.", msgType);
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex) when (ex.WebSocketErrorCode == WebSocketError.ConnectionClosedPrematurely)
        {
            logger.LogInformation("AUDIT: WebSocket connection closed prematurely.");
        }
        finally
        {
            outboundWriter.TryComplete();
        }
    }

    #endregion

    #region Send Loop

    private static async Task SendLoopAsync(
        WebSocket ws, ChannelReader<byte[]> reader,
        ILogger logger, CancellationToken ct)
    {
        try
        {
            await foreach (var message in reader.ReadAllAsync(ct))
            {
                if (ws.State != WebSocketState.Open)
                    break;

                await ws.SendAsync(message, WebSocketMessageType.Binary, true, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex)
        {
            logger.LogWarning(ex, "AUDIT: Error in WebSocket send loop.");
        }
    }

    #endregion

    #region Helpers

    private static async Task CloseWebSocketAsync(WebSocket ws, WebSocketCloseStatus status, string description)
    {
        try
        {
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await ws.CloseAsync(status, description, cts.Token);
            }
        }
        catch
        {
            // Best-effort close; ignore errors during shutdown
        }
    }

    #endregion
}
