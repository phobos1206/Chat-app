using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SimpleChatServer;

/// <summary>
/// TLS certificate for the server (Chapter 6: TLS and Secure Communication).
/// A self-signed certificate is created on first start and saved to server.pfx,
/// so the clients can remember (pin) its fingerprint.
/// </summary>
internal static class CertHelper
{
    private const string PfxPassword = "simplechat"; // demo only: protects the .pfx file on disk

    public static X509Certificate2 LoadOrCreate(string pfxPath)
    {
        if (File.Exists(pfxPath))
            return new X509Certificate2(pfxPath, PfxPassword, X509KeyStorageFlags.Exportable);

        using RSA rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=SimpleChat", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, critical: false)); // server authentication

        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        byte[] pfx = cert.Export(X509ContentType.Pfx, PfxPassword);
        File.WriteAllBytes(pfxPath, pfx);
        // re-import so the private key is usable by SslStream on Windows
        return new X509Certificate2(pfx, PfxPassword, X509KeyStorageFlags.Exportable);
    }
}
