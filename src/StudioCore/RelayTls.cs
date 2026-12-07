using System.Net;
using System.Net.Security;
using System.Security.Authentication;

namespace StreamSys32.Studio;

public static class RelayTls
{
    // All phone connections use the same pinned TLS 1.2/1.3 policy and valid IP
    // target; no arbitrary SNI hostname or trust-store bypass.
    public static SslClientAuthenticationOptions Options(IPAddress phone) => new()
    {
        TargetHost=phone.ToString(),
        EnabledSslProtocols=SslProtocols.Tls12 | SslProtocols.Tls13
    };
}
