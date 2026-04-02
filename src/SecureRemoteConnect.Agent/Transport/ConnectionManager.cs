using System.Collections.Concurrent;
using System.Net.WebSockets;

namespace SecureRemoteConnect.Agent.Transport;

/// <summary>
/// Information about a connected WebSocket client.
/// </summary>
public sealed class ConnectionInfo
{
    public required WebSocket WebSocket { get; init; }
    public required string SessionToken { get; init; }
    public required DateTime ConnectedAt { get; init; }
    public required string ClientIp { get; init; }
    public required CancellationTokenSource CancellationTokenSource { get; init; }
}

/// <summary>
/// Tracks active WebSocket connections, keyed by session token.
/// Thread-safe via ConcurrentDictionary.
/// </summary>
public sealed class ConnectionManager
{
    private readonly ConcurrentDictionary<string, ConnectionInfo> _connections = new();
    private readonly ILogger<ConnectionManager> _logger;

    public ConnectionManager(ILogger<ConnectionManager> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Registers a new WebSocket connection for the given session token.
    /// Returns false if a connection with that token already exists.
    /// </summary>
    public bool AddConnection(string token, WebSocket ws, string clientIp)
    {
        var info = new ConnectionInfo
        {
            WebSocket = ws,
            SessionToken = token,
            ConnectedAt = DateTime.UtcNow,
            ClientIp = clientIp,
            CancellationTokenSource = new CancellationTokenSource()
        };

        if (_connections.TryAdd(token, info))
        {
            _logger.LogInformation(
                "AUDIT: WebSocket connected. ClientIp={ClientIp}, ActiveConnections={Count}",
                clientIp, _connections.Count);
            return true;
        }

        _logger.LogWarning(
            "AUDIT: WebSocket connection rejected - duplicate token. ClientIp={ClientIp}",
            clientIp);
        info.CancellationTokenSource.Dispose();
        return false;
    }

    /// <summary>
    /// Removes a connection by session token and cancels its cancellation token.
    /// </summary>
    public void RemoveConnection(string token)
    {
        if (_connections.TryRemove(token, out var info))
        {
            info.CancellationTokenSource.Cancel();
            info.CancellationTokenSource.Dispose();

            _logger.LogInformation(
                "AUDIT: WebSocket disconnected. ClientIp={ClientIp}, ActiveConnections={Count}",
                info.ClientIp, _connections.Count);
        }
    }

    /// <summary>
    /// Retrieves a connection by session token. Returns null if not found.
    /// </summary>
    public ConnectionInfo? GetConnection(string token)
    {
        _connections.TryGetValue(token, out var info);
        return info;
    }

    /// <summary>
    /// Returns a snapshot of all active connections.
    /// </summary>
    public List<ConnectionInfo> GetAllConnections()
    {
        return [.. _connections.Values];
    }

    /// <summary>
    /// Returns true if there are any active connections.
    /// </summary>
    public bool HasActiveConnections() => !_connections.IsEmpty;

    /// <summary>
    /// Broadcasts a message to all connected clients.
    /// </summary>
    public async Task BroadcastAsync(byte[] message, CancellationToken ct)
    {
        foreach (var kvp in _connections)
        {
            try
            {
                if (kvp.Value.WebSocket.State == WebSocketState.Open)
                {
                    await kvp.Value.WebSocket.SendAsync(
                        message, WebSocketMessageType.Binary, true, ct);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to broadcast to {ClientIp}", kvp.Value.ClientIp);
            }
        }
    }

    /// <summary>
    /// Disconnects all active connections and clears the collection.
    /// </summary>
    public void DisconnectAll()
    {
        _logger.LogInformation("AUDIT: Disconnecting all WebSocket connections. Count={Count}", _connections.Count);

        foreach (var kvp in _connections)
        {
            kvp.Value.CancellationTokenSource.Cancel();
            kvp.Value.CancellationTokenSource.Dispose();
        }

        _connections.Clear();
    }
}
