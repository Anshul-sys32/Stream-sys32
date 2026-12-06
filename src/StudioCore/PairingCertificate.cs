using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace StreamSys32.Studio;

/// <summary>Short-lived QR server identity. Schannel needs a non-ephemeral imported private key.</summary>
public static class PairingCertificate
{
    public static X509Certificate2 Create(IPAddress address)
    {
        using var rsa=RSA.Create(2048);
        var request=new CertificateRequest("CN=Stream-sys32 one-time pairing",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection {new Oid("1.3.6.1.5.5.7.3.1")},false));
        var san=new SubjectAlternativeNameBuilder();
        san.AddIpAddress(address);
        request.CertificateExtensions.Add(san.Build());
        using var generated=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddMinutes(10));
        // No trusted-root installation, machine-wide key, or persistent-key flag.
        // Import from an in-memory password-protected PFX so Windows can access the key.
        // Disposal releases the temporary user-scoped key container.
        var password=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var pfx=generated.Export(X509ContentType.Pfx,password);
        try
        {
            return new X509Certificate2(pfx,password,OperatingSystem.IsWindows()?X509KeyStorageFlags.UserKeySet:X509KeyStorageFlags.EphemeralKeySet);
        }
        finally { CryptographicOperations.ZeroMemory(pfx); }
    }

    public static bool Matches(X509Certificate? certificate,ReadOnlySpan<byte> expected) =>
        certificate is not null && expected.Length==32 &&
        CryptographicOperations.FixedTimeEquals(expected,SHA256.HashData(certificate.GetRawCertData()));
}
