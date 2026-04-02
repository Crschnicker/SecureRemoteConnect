using System.Net.WebSockets;
using System.Text.Json;
using SecureRemoteConnect.Agent.Auth;
using SecureRemoteConnect.Agent.Capture;
using SecureRemoteConnect.Agent.Hosting;
using SecureRemoteConnect.Agent.Input;
using SecureRemoteConnect.Agent.Startup;
using SecureRemoteConnect.Agent.Transport;

var builder = WebApplication.CreateBuilder(args);

// Windows Service support
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "SecureRemoteConnect";
});

// Configure Kestrel with FIPS-compliant TLS
builder.ConfigureSecureKestrel();

// Register services
var maxSessions = builder.Configuration.GetValue("Agent:MaxConcurrentSessions", 1);
builder.Services.AddSingleton(sp => new SessionManager(
    sp.GetRequiredService<ILogger<SessionManager>>(),
    maxSessions));
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<InputInjector>();
builder.Services.AddSingleton<ConnectionManager>();

// Register screen capture based on config
var preferredBackend = builder.Configuration.GetValue<string>("Capture:PreferredBackend") ?? "DXGI";
if (preferredBackend.Equals("GDI", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<IScreenCapture, GdiScreenCapture>();
}
else
{
    builder.Services.AddSingleton<IScreenCapture>(sp =>
    {
        var logger = sp.GetRequiredService<ILogger<DxgiScreenCapture>>();
        try
        {
            var capture = new DxgiScreenCapture(logger);
            return capture;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "DXGI capture unavailable, falling back to GDI+");
            return new GdiScreenCapture(sp.GetRequiredService<ILogger<GdiScreenCapture>>());
        }
    });
}

// Register background capture worker
builder.Services.AddHostedService<AgentWorker>();

var app = builder.Build();

// Serve static web client from wwwroot
app.UseDefaultFiles();
app.UseStaticFiles();

// WebSocket middleware
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(30)
});

// Auth endpoint
app.MapPost("/api/auth/login", async (HttpContext context, AuthService authService) =>
{
    try
    {
        var body = await JsonSerializer.DeserializeAsync<LoginRequest>(context.Request.Body);
        if (body?.Password is null)
        {
            context.Response.StatusCode = 400;
            await context.Response.WriteAsJsonAsync(new { error = "Password is required" });
            return;
        }

        var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var (success, token, error) = authService.Authenticate(body.Password, clientIp);

        if (success)
        {
            await context.Response.WriteAsJsonAsync(new { token });
        }
        else
        {
            context.Response.StatusCode = 401;
            await context.Response.WriteAsJsonAsync(new { error });
        }
    }
    catch
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsJsonAsync(new { error = "Invalid request" });
    }
});

// Password setup endpoint (only works when no password is set)
app.MapPost("/api/auth/setup", async (HttpContext context, IConfiguration config, AuthService authService) =>
{
    var currentHash = config.GetValue<string>("Security:PasswordHash");
    if (!string.IsNullOrEmpty(currentHash))
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsJsonAsync(new { error = "Password already configured" });
        return;
    }

    var body = await JsonSerializer.DeserializeAsync<LoginRequest>(context.Request.Body);
    if (string.IsNullOrEmpty(body?.Password) || body.Password.Length < 8)
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsJsonAsync(new { error = "Password must be at least 8 characters" });
        return;
    }

    var (hash, salt) = PasswordHasher.HashPassword(body.Password);

    // Write to appsettings.json
    var settingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    if (File.Exists(settingsPath))
    {
        var json = await File.ReadAllTextAsync(settingsPath);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var options = new JsonSerializerOptions { WriteIndented = true };
        var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

        // Update Security section
        var securityJson = JsonSerializer.Serialize(new
        {
            FipsMode = true,
            CertificatePath = config.GetValue<string>("Security:CertificatePath") ?? "certs/server.pfx",
            CertificatePassword = config.GetValue<string>("Security:CertificatePassword") ?? "",
            PasswordHash = hash,
            PasswordSalt = salt,
            AllowedIpRanges = Array.Empty<string>()
        });
        dict["Security"] = JsonSerializer.Deserialize<JsonElement>(securityJson);

        await File.WriteAllTextAsync(settingsPath, JsonSerializer.Serialize(dict, options));
    }

    await context.Response.WriteAsJsonAsync(new { message = "Password configured successfully. Restart the service to apply." });
});

// File transfer endpoints
app.MapPost("/api/files/upload", async (HttpContext context, AuthService authService, IConfiguration config) =>
{
    if (!config.GetValue("FileTransfer:Enabled", false))
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsJsonAsync(new { error = "File transfer is disabled" });
        return;
    }

    var token = context.Request.Headers["Authorization"].FirstOrDefault()?.Replace("Bearer ", "");
    if (string.IsNullOrEmpty(token) || authService.ValidateToken(token) is null)
    {
        context.Response.StatusCode = 401;
        await context.Response.WriteAsJsonAsync(new { error = "Unauthorized" });
        return;
    }

    if (!context.Request.HasFormContentType)
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsJsonAsync(new { error = "Expected multipart form data" });
        return;
    }

    var form = await context.Request.ReadFormAsync();
    var file = form.Files.FirstOrDefault();
    var targetDir = form["directory"].FirstOrDefault() ?? "";

    if (file is null)
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsJsonAsync(new { error = "No file provided" });
        return;
    }

    var maxSize = config.GetValue("FileTransfer:MaxFileSizeMb", 100) * 1024L * 1024L;
    if (file.Length > maxSize)
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsJsonAsync(new { error = "File too large" });
        return;
    }

    var allowedDirs = config.GetSection("FileTransfer:AllowedDirectories").Get<string[]>() ?? [];
    var fullPath = Path.GetFullPath(Path.Combine(targetDir, file.FileName));

    if (allowedDirs.Length > 0 && !allowedDirs.Any(d => fullPath.StartsWith(Path.GetFullPath(d), StringComparison.OrdinalIgnoreCase)))
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsJsonAsync(new { error = "Target directory not allowed" });
        return;
    }

    Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
    using var stream = File.Create(fullPath);
    await file.CopyToAsync(stream);

    app.Logger.LogInformation("File uploaded: {Path} ({Size} bytes) by {Ip}",
        fullPath, file.Length, context.Connection.RemoteIpAddress);

    await context.Response.WriteAsJsonAsync(new { path = fullPath, size = file.Length });
});

app.MapGet("/api/files/download", async (HttpContext context, AuthService authService, IConfiguration config) =>
{
    if (!config.GetValue("FileTransfer:Enabled", false))
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsJsonAsync(new { error = "File transfer is disabled" });
        return;
    }

    var token = context.Request.Query["token"].FirstOrDefault();
    if (string.IsNullOrEmpty(token) || authService.ValidateToken(token) is null)
    {
        context.Response.StatusCode = 401;
        await context.Response.WriteAsJsonAsync(new { error = "Unauthorized" });
        return;
    }

    var filePath = context.Request.Query["path"].FirstOrDefault();
    if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
    {
        context.Response.StatusCode = 404;
        await context.Response.WriteAsJsonAsync(new { error = "File not found" });
        return;
    }

    var fullPath = Path.GetFullPath(filePath);
    var allowedDirs = config.GetSection("FileTransfer:AllowedDirectories").Get<string[]>() ?? [];
    if (allowedDirs.Length > 0 && !allowedDirs.Any(d => fullPath.StartsWith(Path.GetFullPath(d), StringComparison.OrdinalIgnoreCase)))
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsJsonAsync(new { error = "File access not allowed" });
        return;
    }

    app.Logger.LogInformation("File downloaded: {Path} by {Ip}",
        fullPath, context.Connection.RemoteIpAddress);

    context.Response.Headers.Append("Content-Disposition", $"attachment; filename=\"{Path.GetFileName(fullPath)}\"");
    await context.Response.SendFileAsync(fullPath);
});

// WebSocket endpoint
app.Map("/ws", async (HttpContext context) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsync("WebSocket connection required");
        return;
    }

    var ws = await context.WebSockets.AcceptWebSocketAsync();
    var authService = context.RequestServices.GetRequiredService<AuthService>();
    var connectionManager = context.RequestServices.GetRequiredService<ConnectionManager>();
    var inputInjector = context.RequestServices.GetRequiredService<InputInjector>();
    var screenCapture = context.RequestServices.GetRequiredService<IScreenCapture>();
    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("WebSocketHandler");
    var config = context.RequestServices.GetRequiredService<IConfiguration>();

    var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    await WebSocketHandler.HandleAsync(
        ws, authService, connectionManager, inputInjector,
        screenCapture, config, logger, clientIp, context.RequestAborted);
});

app.Run();

record LoginRequest(string? Password);
