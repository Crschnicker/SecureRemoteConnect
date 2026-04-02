# SecureRemoteConnect

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-purple.svg)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![FIPS 140-2](https://img.shields.io/badge/FIPS%20140--2-Compliant-green.svg)](#fips-compliance)
[![CMMC](https://img.shields.io/badge/CMMC-Ready-orange.svg)](#fips-compliance)

A from-scratch, FIPS 140-2 compliant remote desktop solution built for CMMC environments. Connect from a **Chromebook browser** to a **Windows 11 desktop** over an encrypted WebSocket connection. No client installation required.

## Architecture

```
+---------------------+       wss:// (TLS 1.2+)        +---------------------------+
|  Chromebook Client   | <-----------------------------> |  Windows 11 Host Agent    |
|  (Chrome browser)    |    FIPS-validated encryption    |  (.NET 8 / Kestrel)       |
|                      |                                 |                           |
|  HTML5 Canvas        |  - JPEG screen frames           |  DXGI Screen Capture      |
|  JavaScript          |  - Keyboard/mouse input         |  Win32 SendInput          |
|  Zero install        |  - Clipboard & file transfer    |  Windows Service          |
+---------------------+                                 +---------------------------+
```

The .NET agent serves both the WebSocket API and the static web client as a single deployable unit.

## Features

- **Real-time screen streaming** with DXGI Desktop Duplication and dirty-rect optimization
- **Full keyboard and mouse control** with Chromebook key mapping
- **Multi-monitor support** - select which display to view
- **Text clipboard sync** between Chromebook and Windows
- **File upload/download** via authenticated HTTP endpoints
- **Special keys toolbar** - Ctrl+Alt+Del, Windows key, F1-F12, Alt+F4, Task Manager
- **Touch support** for Chromebook touchscreens
- **FIPS 140-2 compliant** - all crypto via Windows CNG/SChannel
- **Rate-limited authentication** with per-IP lockout
- **CMMC audit logging** - all auth and session events logged
- **Windows Service** - auto-start on boot
- **GDI+ fallback** - works when DXGI is unavailable

## Quick Start

### Prerequisites

- **Host**: Windows 11 with [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Client**: Any device with a modern browser (Chromebook, laptop, tablet)

### 1. Clone and Build

```powershell
git clone https://github.com/your-org/SecureRemoteConnect.git
cd SecureRemoteConnect
dotnet build
```

### 2. Run Setup

```powershell
# Generates certificate, configures firewall, sets connection password
powershell -ExecutionPolicy Bypass -File scripts\Setup.ps1
```

### 3. Start the Agent

```powershell
cd src\SecureRemoteConnect.Agent
dotnet run
```

### 4. Connect from Chromebook

Open Chrome and navigate to:

```
https://<windows-machine-ip>:8443
```

Accept the certificate warning (one-time for self-signed), enter your password, and you're connected.

## Internet Access

For remote access over the internet:

1. **Port forwarding**: Forward TCP port `8443` on your router to the Windows machine
2. **Dynamic DNS**: Set up a DDNS hostname (e.g., No-IP, DuckDNS) for a stable address
3. **Proper certificate**: Replace the self-signed cert with one from Let's Encrypt or an internal CA
4. **IP allowlisting** (optional): Configure `Security:AllowedIpRanges` in `appsettings.json`

## FIPS Compliance

All cryptographic operations use FIPS 140-2 validated modules:

| Function | Algorithm | Module |
|----------|-----------|--------|
| TLS | AES-256-GCM / AES-128-GCM + ECDHE | Windows SChannel (cert #4515) |
| Password hashing | PBKDF2-HMACSHA256 (600K iterations) | Windows CNG |
| Session tokens | CSPRNG (256-bit) | Windows CNG |
| Certificates | RSA-2048 + SHA-256 | Windows CNG |

To enable system-wide FIPS mode (recommended for CMMC):

```
Local Security Policy > Local Policies > Security Options >
"System cryptography: Use FIPS compliant algorithms" = Enabled
```

Or via registry:
```powershell
Set-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Control\Lsa\FIPSAlgorithmPolicy" -Name "Enabled" -Value 1
```

## Configuration

Edit [`src/SecureRemoteConnect.Agent/appsettings.json`](src/SecureRemoteConnect.Agent/appsettings.json):

| Setting | Default | Description |
|---------|---------|-------------|
| `Agent:Port` | `8443` | HTTPS listen port |
| `Agent:MaxConcurrentSessions` | `1` | Max simultaneous connections |
| `Agent:SessionTimeoutMinutes` | `480` | Session expiry (8 hours) |
| `Agent:MaxAuthAttempts` | `5` | Failed attempts before lockout |
| `Agent:AuthLockoutMinutes` | `15` | Lockout duration |
| `Capture:TargetFps` | `30` | Max frame rate |
| `Capture:JpegQuality` | `60` | JPEG quality (10-100) |
| `Capture:UseDirtyRects` | `true` | Send only changed regions |
| `Capture:PreferredBackend` | `DXGI` | `DXGI` or `GDI` |
| `Capture:MonitorIndex` | `0` | Default monitor |
| `Security:FipsMode` | `true` | Validate FIPS at startup |
| `FileTransfer:Enabled` | `true` | Enable file upload/download |

## Windows Service Installation

```powershell
# Automated
powershell -ExecutionPolicy Bypass -File scripts\Setup.ps1 -InstallService

# Manual
dotnet publish src\SecureRemoteConnect.Agent -c Release -r win-x64 --self-contained -o C:\SecureRemoteConnect
sc create SecureRemoteConnect binPath="C:\SecureRemoteConnect\SecureRemoteConnect.Agent.exe" start=auto
```

## Project Structure

```
SecureRemoteConnect/
├── src/
│   ├── SecureRemoteConnect.Agent/        # .NET 8 Windows server
│   │   ├── Auth/                         # PBKDF2 hashing, sessions, rate limiting
│   │   ├── Capture/                      # DXGI + GDI+ screen capture
│   │   ├── Input/                        # Win32 SendInput injection
│   │   ├── Transport/                    # WebSocket handler, binary protocol
│   │   ├── Hosting/                      # Background capture worker
│   │   ├── Startup/                      # Kestrel TLS/FIPS configuration
│   │   └── Program.cs                    # Entry point, DI, endpoints
│   └── SecureRemoteConnect.Client/       # Browser-based web client
│       ├── js/                           # connection, renderer, input, protocol, ui
│       ├── css/                          # Styles
│       └── index.html                    # Single-page app
├── scripts/
│   └── Setup.ps1                         # Automated setup script
├── certs/                                # Certificates (gitignored)
├── LICENSE                               # MIT License
├── CONTRIBUTING.md                       # Contribution guidelines
└── SECURITY.md                           # Security policy
```

## Binary Protocol

All communication uses a compact binary protocol over WebSocket:

| Type | Direction | Name | Payload |
|------|-----------|------|---------|
| `0x01` | S→C | FullFrame | width + height + JPEG |
| `0x02` | S→C | DirtyRect | x, y, w, h + JPEG |
| `0x03` | S→C | CursorPos | x, y, cursor type |
| `0x04` | S→C | MonitorList | monitor dimensions/names |
| `0x05` | S→C | Clipboard | UTF-8 text |
| `0x10` | C→S | InputEvent | mouse/keyboard event |
| `0x11` | C→S | AuthToken | session token |
| `0x12` | C→S | MonitorSelect | monitor index |
| `0x13` | C→S | ClipboardData | UTF-8 text |
| `0x20` | S→C | AuthResult | success/failure |
| `0xF0` | Both | Ping/Pong | timestamp |

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines. Key areas for contribution:

- H.264/WebCodecs encoding for better bandwidth
- Audio forwarding
- Automated certificate management (ACME)
- Unit and integration tests
- Performance optimization

## Security

See [SECURITY.md](SECURITY.md) for the security policy and vulnerability reporting.

## License

This project is licensed under the [MIT License](LICENSE).
