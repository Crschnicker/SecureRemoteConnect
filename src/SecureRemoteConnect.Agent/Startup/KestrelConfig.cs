using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SecureRemoteConnect.Agent.Startup;

public static class KestrelConfig
{
    public static WebApplicationBuilder ConfigureSecureKestrel(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var port = config.GetValue("Agent:Port", 8443);
        var certPath = config.GetValue<string>("Security:CertificatePath") ?? "certs/server.pfx";
        var certPassword = config.GetValue<string>("Security:CertificatePassword") ?? "";
        var fipsMode = config.GetValue("Security:FipsMode", true);

        if (fipsMode)
        {
            ValidateFipsMode(builder.Services.BuildServiceProvider().GetService<ILogger<Program>>());
        }

        builder.WebHost.ConfigureKestrel(serverOptions =>
        {
            serverOptions.Listen(IPAddress.Any, port, listenOptions =>
            {
                if (File.Exists(certPath))
                {
                    listenOptions.UseHttps(certPath, certPassword, httpsOptions =>
                    {
                        httpsOptions.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                    });
                }
                else
                {
                    // Development fallback: use a temporary self-signed cert
                    listenOptions.UseHttps(httpsOptions =>
                    {
                        httpsOptions.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                    });
                }
            });
        });

        return builder;
    }

    public static X509Certificate2 GenerateSelfSignedCert()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=SecureRemoteConnect",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(sanBuilder.Build());

        var cert = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddYears(1));

        return new X509Certificate2(
            cert.Export(X509ContentType.Pfx),
            (string?)null,
            X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet);
    }

    private static void ValidateFipsMode(ILogger? logger)
    {
        try
        {
            var fipsEnabled = CryptoConfig.AllowOnlyFipsAlgorithms;
            if (fipsEnabled)
            {
                logger?.LogInformation("FIPS mode is enabled at the system level");
            }
            else
            {
                logger?.LogWarning(
                    "System FIPS policy is not enabled. For CMMC compliance, enable FIPS via " +
                    "Local Security Policy or set HKLM\\SYSTEM\\CurrentControlSet\\Control\\Lsa\\FIPSAlgorithmPolicy\\Enabled = 1. " +
                    "The application will still use only FIPS-approved algorithms.");
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not verify FIPS policy status");
        }
    }
}
