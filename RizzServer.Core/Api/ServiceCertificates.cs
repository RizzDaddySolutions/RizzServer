using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RizzServer.Core.Api;

/// <summary>What the user is shown about a service's HTTPS certificate before trusting it.</summary>
public sealed record ServerCertificateInfo(
    string Subject,
    string Issuer,
    DateTime NotBefore,
    DateTime NotAfter,
    string Sha256,
    IReadOnlyList<string> Names,
    SslPolicyErrors Errors)
{
    public bool IsSelfSigned => Subject == Issuer;
    public bool NameMismatch => Errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch);
    public bool IsExpired => DateTime.Now > NotAfter || DateTime.Now < NotBefore;

    /// <summary>The fingerprint as pairs of hex digits, the way <c>openssl x509 -fingerprint -sha256</c> prints it.</summary>
    public string Sha256Display => string.Join(':', Enumerable.Range(0, Sha256.Length / 2).Select(i => Sha256.Substring(i * 2, 2)));

    public static ServerCertificateInfo From(X509Certificate certificate, SslPolicyErrors errors)
    {
        using var cert = certificate as X509Certificate2 is { } c2 ? new X509Certificate2(c2) : X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        var names = new List<string>();
        foreach (var san in cert.Extensions.OfType<X509SubjectAlternativeNameExtension>())
        {
            names.AddRange(san.EnumerateDnsNames());
            names.AddRange(san.EnumerateIPAddresses().Select(ip => ip.ToString()));
        }
        return new ServerCertificateInfo(cert.Subject, cert.Issuer, cert.NotBefore, cert.NotAfter,
            ServiceCertificates.Fingerprint(cert.RawData), names, errors);
    }
}

/// <summary>
/// The service's certificate is not trusted by this computer (self-signed, unknown issuer, other host name) and was not
/// pinned, or it no longer matches the pinned one. The UI shows <see cref="Certificate"/> and asks whether to trust it.
/// </summary>
public sealed class ServiceCertificateException(ServerCertificateInfo certificate, string? pinnedSha256, Exception inner)
    : Exception(pinnedSha256 is null
        ? "The service's HTTPS certificate is not trusted by this computer."
        : "The service's HTTPS certificate has changed since you trusted it.", inner)
{
    public ServerCertificateInfo Certificate { get; } = certificate;

    /// <summary>The fingerprint trusted before, when the certificate changed; null on a first connection.</summary>
    public string? PinnedSha256 { get; } = pinnedSha256;

    public bool Changed => PinnedSha256 is not null;
}

/// <summary>
/// HTTPS for <see cref="ServiceClient"/> with certificate pinning ("trust on first use"): a certificate the operating
/// system trusts is accepted as usual; one it does not (the service's self-signed certificate) is accepted only when its
/// SHA-256 fingerprint equals the one the user chose to trust for this address. Anything else is refused and kept in
/// <see cref="Rejected"/> so it can be shown to the user.
/// </summary>
public sealed class ServiceCertificates : IDisposable
{
    public ServiceCertificates(string? pinnedSha256)
    {
        Pinned = Normalize(pinnedSha256);
        Handler = new SocketsHttpHandler
        {
            SslOptions = { RemoteCertificateValidationCallback = Validate },
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
    }

    public SocketsHttpHandler Handler { get; }

    /// <summary>The pinned fingerprint (upper-case hex, no separators), or null.</summary>
    public string? Pinned { get; }

    /// <summary>The last certificate that was refused, or null.</summary>
    public ServerCertificateInfo? Rejected { get; private set; }

    public static string Fingerprint(byte[] rawData) => Convert.ToHexString(SHA256.HashData(rawData));

    public static string? Normalize(string? sha256) =>
        string.IsNullOrWhiteSpace(sha256) ? null : sha256.Replace(":", "").Replace(" ", "").Trim().ToUpperInvariant();

    private bool Validate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (certificate is null) return false;
        var info = ServerCertificateInfo.From(certificate, errors);
        if (Pinned is not null && CryptographicOperations.FixedTimeEquals(Convert.FromHexString(info.Sha256), Convert.FromHexString(Pinned)))
            return true;
        Rejected = info;
        return false;
    }

    public void Dispose() => Handler.Dispose();
}
