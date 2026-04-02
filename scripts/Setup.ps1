#Requires -RunAsAdministrator
<#
.SYNOPSIS
    SecureRemoteConnect setup script for Windows 11.
.DESCRIPTION
    Generates a self-signed certificate, configures the firewall,
    sets up the connection password, and optionally installs as a Windows Service.
#>

param(
    [int]$Port = 8443,
    [string]$CertPath = ".\certs\server.pfx",
    [switch]$InstallService,
    [switch]$SkipFirewall,
    [switch]$SkipCert
)

$ErrorActionPreference = "Stop"
$serviceName = "SecureRemoteConnect"

Write-Host "=== SecureRemoteConnect Setup ===" -ForegroundColor Cyan
Write-Host ""

# 1. Generate self-signed certificate
if (-not $SkipCert) {
    Write-Host "[1/4] Generating self-signed certificate..." -ForegroundColor Yellow

    $cert = New-SelfSignedCertificate `
        -DnsName "localhost", $env:COMPUTERNAME `
        -KeyAlgorithm RSA `
        -KeyLength 2048 `
        -HashAlgorithm SHA256 `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -NotAfter (Get-Date).AddYears(2) `
        -FriendlyName "SecureRemoteConnect"

    $certDir = Split-Path $CertPath -Parent
    if (-not (Test-Path $certDir)) {
        New-Item -ItemType Directory -Path $certDir -Force | Out-Null
    }

    $pfxPassword = [System.Guid]::NewGuid().ToString()
    $securePassword = ConvertTo-SecureString -String $pfxPassword -Force -AsPlainText
    Export-PfxCertificate -Cert $cert -FilePath $CertPath -Password $securePassword | Out-Null

    Write-Host "  Certificate exported to: $CertPath" -ForegroundColor Green
    Write-Host "  Certificate thumbprint: $($cert.Thumbprint)" -ForegroundColor Green
    Write-Host "  PFX password: $pfxPassword" -ForegroundColor Green
    Write-Host "  (Save this password - you'll need it for appsettings.json)" -ForegroundColor Red
    Write-Host ""

    # Update appsettings.json with cert password
    $settingsPath = ".\src\SecureRemoteConnect.Agent\appsettings.json"
    if (Test-Path $settingsPath) {
        $settings = Get-Content $settingsPath -Raw | ConvertFrom-Json
        $settings.Security.CertificatePath = $CertPath
        $settings.Security.CertificatePassword = $pfxPassword
        $settings | ConvertTo-Json -Depth 10 | Set-Content $settingsPath
        Write-Host "  Updated appsettings.json with certificate config" -ForegroundColor Green
    }
} else {
    Write-Host "[1/4] Skipping certificate generation" -ForegroundColor DarkGray
}

# 2. Configure Windows Firewall
if (-not $SkipFirewall) {
    Write-Host "[2/4] Configuring Windows Firewall..." -ForegroundColor Yellow

    $existingRule = Get-NetFirewallRule -DisplayName $serviceName -ErrorAction SilentlyContinue
    if ($existingRule) {
        Remove-NetFirewallRule -DisplayName $serviceName
    }

    New-NetFirewallRule `
        -DisplayName $serviceName `
        -Description "Allow SecureRemoteConnect inbound on port $Port" `
        -Direction Inbound `
        -Protocol TCP `
        -LocalPort $Port `
        -Action Allow `
        -Profile Domain,Private | Out-Null

    Write-Host "  Firewall rule created for TCP port $Port (Domain,Private profiles)" -ForegroundColor Green
    Write-Host "  NOTE: Public profile not enabled by default for security. Enable manually if needed." -ForegroundColor Yellow
    Write-Host ""
} else {
    Write-Host "[2/4] Skipping firewall configuration" -ForegroundColor DarkGray
}

# 3. Set connection password
Write-Host "[3/4] Setting connection password..." -ForegroundColor Yellow
$password = Read-Host "Enter connection password (min 8 chars)" -AsSecureString
$plainPassword = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
    [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password))

if ($plainPassword.Length -lt 8) {
    Write-Host "  Password must be at least 8 characters!" -ForegroundColor Red
    exit 1
}

# Hash the password using .NET PBKDF2
Add-Type -AssemblyName System.Security
$saltBytes = New-Object byte[] 16
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($saltBytes)
$salt = [Convert]::ToBase64String($saltBytes)

$pbkdf2 = New-Object System.Security.Cryptography.Rfc2898DeriveBytes(
    $plainPassword, $saltBytes, 600000, [System.Security.Cryptography.HashAlgorithmName]::SHA256)
$hash = [Convert]::ToBase64String($pbkdf2.GetBytes(32))

$settingsPath = ".\src\SecureRemoteConnect.Agent\appsettings.json"
if (Test-Path $settingsPath) {
    $settings = Get-Content $settingsPath -Raw | ConvertFrom-Json
    $settings.Security.PasswordHash = $hash
    $settings.Security.PasswordSalt = $salt
    $settings | ConvertTo-Json -Depth 10 | Set-Content $settingsPath
    Write-Host "  Password configured in appsettings.json" -ForegroundColor Green
}
Write-Host ""

# 4. Install as Windows Service (optional)
if ($InstallService) {
    Write-Host "[4/4] Installing as Windows Service..." -ForegroundColor Yellow

    # Build the project first
    Write-Host "  Building project..." -ForegroundColor DarkGray
    dotnet publish .\src\SecureRemoteConnect.Agent\ -c Release -r win-x64 --self-contained -o .\publish

    $exePath = Resolve-Path ".\publish\SecureRemoteConnect.Agent.exe"

    $existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($existingService) {
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        sc.exe delete $serviceName
        Start-Sleep -Seconds 2
    }

    # Create service that runs in interactive session
    sc.exe create $serviceName binPath= "$exePath" start= auto type= interact type= own
    sc.exe description $serviceName "SecureRemoteConnect - FIPS-compliant remote desktop service"

    # Copy appsettings.json to publish directory
    Copy-Item $settingsPath -Destination ".\publish\" -Force

    Write-Host "  Service '$serviceName' installed" -ForegroundColor Green
    Write-Host "  Start with: Start-Service $serviceName" -ForegroundColor Green
    Write-Host ""
    Write-Host "  NOTE: For desktop capture, the service must run in the user's session." -ForegroundColor Yellow
    Write-Host "  Consider using Task Scheduler with 'Run only when user is logged on' instead." -ForegroundColor Yellow
} else {
    Write-Host "[4/4] Skipping service installation (use -InstallService to install)" -ForegroundColor DarkGray
}

Write-Host ""
Write-Host "=== Setup Complete ===" -ForegroundColor Cyan
Write-Host ""
Write-Host "To run manually:" -ForegroundColor White
Write-Host "  cd src\SecureRemoteConnect.Agent" -ForegroundColor Gray
Write-Host "  dotnet run" -ForegroundColor Gray
Write-Host ""
Write-Host "Then connect from Chromebook at:" -ForegroundColor White
Write-Host "  https://<this-machine-ip>:$Port" -ForegroundColor Gray
Write-Host ""
Write-Host "For internet access:" -ForegroundColor White
Write-Host "  1. Configure port forwarding on your router for TCP $Port" -ForegroundColor Gray
Write-Host "  2. Set up Dynamic DNS (e.g., No-IP) for a stable hostname" -ForegroundColor Gray
Write-Host "  3. Use a proper CA certificate (Let's Encrypt or internal PKI)" -ForegroundColor Gray
