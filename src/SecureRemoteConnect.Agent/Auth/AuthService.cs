using System.Collections.Concurrent;

namespace SecureRemoteConnect.Agent.Auth;

/// <summary>
/// Authentication service with rate limiting and CMMC audit logging.
/// </summary>
public sealed class AuthService(
    SessionManager sessionManager,
    IConfiguration configuration,
    ILogger<AuthService> logger)
{
    private readonly SessionManager _sessionManager = sessionManager;
    private readonly IConfiguration _configuration = configuration;
    private readonly ILogger<AuthService> _logger = logger;

    private readonly ConcurrentDictionary<string, FailedAttemptInfo> _failedAttempts = new();

    private int MaxAuthAttempts => _configuration.GetValue("Security:MaxAuthAttempts", 5);
    private int AuthLockoutMinutes => _configuration.GetValue("Security:AuthLockoutMinutes", 15);

    /// <summary>
    /// Authenticates a user with the given password and client IP.
    /// Returns success status, a session token on success, or an error message on failure.
    /// </summary>
    public (bool Success, string? Token, string? Error) Authenticate(string password, string clientIp)
    {
        // Check rate limiting / lockout
        if (IsLockedOut(clientIp, out var remainingSeconds))
        {
            _logger.LogWarning(
                "AUDIT: Authentication rejected - IP locked out. ClientIp={ClientIp}, RemainingSeconds={Remaining}",
                clientIp, remainingSeconds);
            return (false, null, $"Account locked. Try again in {remainingSeconds} seconds.");
        }

        string? storedHash = _configuration["Security:PasswordHash"];
        string? storedSalt = _configuration["Security:PasswordSalt"];

        if (string.IsNullOrEmpty(storedHash) || string.IsNullOrEmpty(storedSalt))
        {
            _logger.LogError("AUDIT: Authentication configuration missing. Security:PasswordHash or Security:PasswordSalt not set.");
            return (false, null, "Authentication is not configured.");
        }

        bool passwordValid = PasswordHasher.VerifyPassword(password, storedHash, storedSalt);

        if (!passwordValid)
        {
            RecordFailedAttempt(clientIp);
            _logger.LogWarning("AUDIT: Authentication failed - invalid password. ClientIp={ClientIp}", clientIp);
            return (false, null, "Invalid password.");
        }

        // Password valid - clear failed attempts and create session
        _failedAttempts.TryRemove(clientIp, out _);

        string? token = _sessionManager.CreateSession(clientIp);

        if (token is null)
        {
            _logger.LogWarning("AUDIT: Authentication succeeded but session creation failed (max sessions reached). ClientIp={ClientIp}",
                clientIp);
            return (false, null, "Maximum concurrent sessions reached.");
        }

        _logger.LogInformation("AUDIT: Authentication succeeded. ClientIp={ClientIp}", clientIp);
        return (true, token, null);
    }

    /// <summary>
    /// Validates an active session token.
    /// </summary>
    public SessionInfo? ValidateToken(string token) => _sessionManager.ValidateSession(token);

    /// <summary>
    /// Logs out by revoking the session associated with the given token.
    /// </summary>
    public bool Logout(string token)
    {
        bool revoked = _sessionManager.RevokeSession(token);

        if (revoked)
            _logger.LogInformation("AUDIT: Session logged out. Token={TokenPrefix}...", token[..Math.Min(8, token.Length)]);

        return revoked;
    }

    private bool IsLockedOut(string clientIp, out int remainingSeconds)
    {
        remainingSeconds = 0;

        if (!_failedAttempts.TryGetValue(clientIp, out var info))
            return false;

        if (info.Count < MaxAuthAttempts)
            return false;

        var lockoutEnd = info.LastAttempt.AddMinutes(AuthLockoutMinutes);
        if (DateTime.UtcNow >= lockoutEnd)
        {
            // Lockout period expired - clear record
            _failedAttempts.TryRemove(clientIp, out _);
            return false;
        }

        remainingSeconds = (int)(lockoutEnd - DateTime.UtcNow).TotalSeconds;
        return true;
    }

    private void RecordFailedAttempt(string clientIp)
    {
        _failedAttempts.AddOrUpdate(
            clientIp,
            _ => new FailedAttemptInfo(1, DateTime.UtcNow),
            (_, existing) => new FailedAttemptInfo(existing.Count + 1, DateTime.UtcNow));
    }

    private sealed record FailedAttemptInfo(int Count, DateTime LastAttempt);
}
