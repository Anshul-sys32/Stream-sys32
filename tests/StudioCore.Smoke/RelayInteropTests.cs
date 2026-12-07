using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using StreamSys32.Studio;

internal static class RelayInteropTests
{
    public static async Task Run()
    {
        var javaHome=Environment.GetEnvironmentVariable("JAVA_HOME");
        if(string.IsNullOrEmpty(javaHome))throw new Exception("JAVA_HOME required for JSSE interop test.");
        string dir=Path.Combine(Path.GetTempPath(),"ss32-interop-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // Generate a fixture-only exportable identity. The production QR certificate
            // deliberately imports a non-exportable Windows key and must remain that way.
            using var rsa=RSA.Create(2048);
            var request=new CertificateRequest("CN=Stream-sys32 JSSE test",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection {new Oid("1.3.6.1.5.5.7.3.1")},false));
            var san=new SubjectAlternativeNameBuilder();san.AddIpAddress(IPAddress.Loopback);request.CertificateExtensions.Add(san.Build());
            using var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddMinutes(10));
            string pfx=Path.Combine(dir,"identity.pfx");
            File.WriteAllBytes(pfx,cert.Export(X509ContentType.Pfx,"test-only-relay"));
            var info=new ProcessStartInfo(Path.Combine(javaHome,"bin",OperatingSystem.IsWindows()?"java.exe":"java")){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"RelayJsse.java"));info.ArgumentList.Add(pfx);
            using var server=Process.Start(info)??throw new Exception("Cannot launch JSSE fixture.");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(65));
            try
            {
                var err=server.StandardError.ReadToEndAsync(timeout.Token);
                var line=await server.StandardOutput.ReadLineAsync(timeout.Token);
                if(!int.TryParse(line,out int port))throw new Exception("JSSE server failed: "+await err);
                async Task<TcpClient> Open(CancellationToken ct)
                {
                    var client=new TcpClient(AddressFamily.InterNetwork);
                    try{await client.ConnectAsync(IPAddress.Loopback,port,ct);return client;}
                    catch{client.Dispose();throw;}
                }
                byte[] pin=SHA256.HashData(cert.RawData);
                async Task Good()
                {
                    using var connection=await RelayTls.ConnectAsync(IPAddress.Loopback,pin,Open,timeout.Token);
                    await connection.Stream.WriteAsync(new byte[]{42},timeout.Token);
                    await connection.Stream.FlushAsync(timeout.Token);
                    byte[] reply=new byte[1];await connection.Stream.ReadExactlyAsync(reply,timeout.Token);
                    if(reply[0]!=43)throw new Exception("JSSE response failed.");
                }
                await Good();
                var wrong=pin.ToArray();wrong[0]^=1;
                try{using var rejected=await RelayTls.ConnectAsync(IPAddress.Loopback,wrong,Open,timeout.Token);throw new Exception("Wrong JSSE pin accepted.");}
                catch(RelayHandshakeException ex) when(ex.Diagnostic.Contains("fingerprint mismatch",StringComparison.Ordinal)){}
                await Good();
                await server.WaitForExitAsync(timeout.Token);
                if(server.ExitCode!=0)throw new Exception("JSSE fixture failed: "+await err);
                Console.WriteLine("Windows/.NET to JSSE: repeated pinned handshakes, wrong-pin rejection and authenticated data exchange passed.");
            }
            finally{if(!server.HasExited)server.Kill(true);}
        }
        finally{try{Directory.Delete(dir,true);}catch{}}
    }
}
