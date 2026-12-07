using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace StreamSys32.Studio;

public sealed class RelayHandshakeException(string diagnostic,Exception inner):IOException(diagnostic,inner)
{
    public string Diagnostic=>Message;
}

public sealed class RelayTlsConnection(TcpClient client,SslStream stream):IDisposable
{
    public TcpClient Client=>client;
    public SslStream Stream=>stream;
    public void Dispose(){try{stream.Dispose();}finally{client.Dispose();}}
}

public static class RelayTls
{
    public static SslClientAuthenticationOptions Options(IPAddress phone,SslProtocols protocols=SslProtocols.Tls12|SslProtocols.Tls13) => new()
    {
        TargetHost=phone.ToString(),
        EnabledSslProtocols=protocols,
        AllowTlsResume=false,
        EncryptionPolicy=EncryptionPolicy.RequireEncryption,
        CertificateRevocationCheckMode=System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck
    };

    // Windows/Android interoperability: try TLS 1.2 first, then a fresh TLS 1.3
    // connection if negotiation failed. Never retry a known wrong certificate.
    // Every attempt must present the exact pin; no unencrypted or default-route fallback.
    public static async Task<RelayTlsConnection> ConnectAsync(IPAddress phone,byte[] expected,Func<CancellationToken,Task<TcpClient>> open,CancellationToken ct)
    {
        if(expected.Length!=32)throw new ArgumentException("Invalid relay fingerprint.");
        var failures=new List<string>();
        Exception? last=null;
        foreach(var protocol in new[]{SslProtocols.Tls12,SslProtocols.Tls13})
        {
            ct.ThrowIfCancellationRequested();
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            TcpClient? client=null;SslStream? tls=null;
            bool sawCertificate=false,matched=false,connected=false;
            try
            {
                client=await open(deadline.Token);connected=true;
                tls=new SslStream(client.GetStream(),false,(_,cert,_,_)=>{
                    sawCertificate=cert!=null;matched=PairingCertificate.Matches(cert,expected);return matched;
                });
                await tls.AuthenticateAsClientAsync(Options(phone,protocol),deadline.Token);
                if(!matched||!PairingCertificate.Matches(tls.RemoteCertificate,expected))
                    throw new AuthenticationException("Peer certificate was not verified.");
                var result=new RelayTlsConnection(client,tls);
                client=null;tls=null;return result;
            }
            catch(Exception ex) when(!ct.IsCancellationRequested)
            {
                last=ex;
                if(sawCertificate&&!matched)throw new RelayHandshakeException("Phone certificate fingerprint mismatch. Restart relay and pair again.",ex);
                var causes=new List<string>();for(Exception? cause=ex;cause!=null&&causes.Count<4;cause=cause.InnerException)causes.Add($"{cause.GetType().Name} 0x{cause.HResult:X8}");
                failures.Add($"{protocol}: {(connected?(matched?"pin matched":"no verified certificate"):"TCP connect failed")} · {string.Join(" / ",causes)}");
                // A TCP failure is not a TLS protocol incompatibility.
                if(!connected)break;
            }
            finally{tls?.Dispose();client?.Dispose();}
        }
        ct.ThrowIfCancellationRequested();
        throw new RelayHandshakeException(string.Join("; ",failures),last??new AuthenticationException());
    }
}
