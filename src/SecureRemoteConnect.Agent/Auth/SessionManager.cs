using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace SecureRemoteConnect.Agent.Auth;

/// <summary>
/// Represents an active authenticated session.
/// </summary>
public sealed record SessionInfo(
    string Token,
    DateTime CreatedAt,
    DateTime LastActivity,
    string ClientIp,
    int ExpiryMinutes)
{
    /// <summary>
    /// Mutable last-activity timestamp, updated on each successful validation.
    /// </summary>
    public DateTime LastActivity { get; set; } = LastActivity;

    public bool IsExpired => DateTime.UtcNow > LastActivity.AddMinutes(ExpiryMinutes);
}

/// <summary>
/// Manages active sessions with configurable concurrency limits.
/// FIPS 140-2 compliant: tokens generated via RandomNumberGenerator (Windows CNG).
/// </summary>
public sealed class SessionManager(ILogger<SessionManager> logger, int maxConcurrentSessions = 1)
{
    private readonly ConcurrentDictionary<string, SessionInfo> _sessions = new();
    private readonly ILogger<SessionManager> _logger = logger;
    private readonly int _maxConcurrentSessions = maxConcurrentSessions;

    private const int TokenSizeBytes = 32;

    /// <summary>
    /// Creates a new session for the given client IP. Returns a hex-encoded 32-byte token,
    /// or null if the maximum concurrent session limit has been reached.
    /// </summary>
    public string? CreateSession(string clientIp, int expiryMinutes = 480)
    {
        CleanExpiredSessions();

        if (_sessions.Count >= _maxConcurrentSessions)
        {
            _logger.LogWarning("Session creation rejected: max concurrent sessions ({Max}) reached. ClientIp={ClientIp}",
                _maxConcurrentSessions, clientIp);
            return null;
        }

        byte[] tokenBytes = RandomNumberGenerator.GetBytes(TokenSizeBytes);
        string token = Convert.ToHexString(tokenBytes).ToLowerInvariant();

        var session = new SessionInfo(
            Token: token,
            CreatedAt: DateTime.UtcNow,
            LastActivity: DateTime.UtcNow,
            ClientIp: clientIp,
            ExpiryMinutes: expiryMinutes);

        if (_sessions.TryAdd(token, session))
        {
            _logger.LogInformation("Session created for ClientIp={ClientIp}. Active sessions: {Count}",
                clientIp, _sessions.Count);
            return token;
        }

        return null;
    }

    /// <summary>
    /// Validates a session token. Returns the session info if valid, or null if invalid/expired.
    /// Updates LastActivity on successful validation.
    /// </summary>
    public SessionInfo? ValidateSession(string token)
    {
        if (string.IsNullOrEmpty(token))
            return null;

        if (!_sessions.TryGetValue(token, out var session))
            return null;

        if (session.IsExpired)
        {
            _sessions.TryRemove(token, out _);
            _logger.LogInformation("Session expired and removed during validation. ClientIp={ClientIp}", session.ClientIp);
            return null;
        }

        session.LastActivity = DateTime.UtcNow;
        return session;
    }

    /// <summary>
    /// Revokes (removes) a session by token.
    /// </summary>
    public bool RevokeSession(string token)
    {
        if (_sessions.TryRemove(token, out var session))
        {
            _logger.LogInformation("Session revoked for ClientIp={ClientIp}. Active sessions: {Count}",
                session.ClientIp, _sessions.Count);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Returns the number of currently active (non-expired) sessions.
    /// </summary>
    public int GetActiveSessionCount() => _sessions.Count;

    /// <summary>
    /// Removes all expired sessions from the store.
    /// </summary>
    public void CleanExpiredSessions()
    {
        foreach (var kvp in _sessions)
        {
            if (kvp.Value.IsExpired)
            {
                if (_sessions.TryRemove(kvp.Key, out var removed))
                {
                    _logger.LogInformation("Expired session cleaned. ClientIp={ClientIp}, CreatedAt={CreatedAt}",
                        removed.ClientIp, removed.CreatedAt);
                }
            }
        }
    }
}
