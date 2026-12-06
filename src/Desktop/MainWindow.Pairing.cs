using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamSys32.Studio;
using ZXing;
using ZXing.QrCode;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private bool pairingBusy;
    private async void PairPhoneClick(object sender, RoutedEventArgs e) => await VerifyPhonePairingAsync();

    private async Task<bool> VerifyPhonePairingAsync(bool requireCellular=false)
    {
        if (pairingBusy || session is not null || captureProbeBusy) return false;
        if (Adapter.SelectedItem is not AdapterChoice adapter || !PhonePairing.IsPrivateIpv4(adapter.Address))
        {
            PairingSummary.Text="Select the PC's private Wi-Fi or USB streaming adapter first.";
            return false;
        }
        if (!PhonePairing.TryParse(PhoneAddress.Text+"\n"+Fingerprint.Text+"\n"+Token.Password,out var endpoint,out var fingerprint,out var token) ||
            !IPEndPoint.TryParse(endpoint,out var phone))
        {
            PairingSummary.Text="Paste or enter the complete address, fingerprint and token from the running phone relay.";
            return false;
        }
        pairingBusy=true;
        Config.IsEnabled=false; StartButton.IsEnabled=false;
        PairingSummary.Text="Connecting to phone…";
        string stage="network";
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client=new TcpClient(AddressFamily.InterNetwork);
            client.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(adapter.Index));
            client.Client.Bind(new IPEndPoint(adapter.Address,0));
            await client.ConnectAsync(phone.Address,phone.Port,timeout.Token);
            stage="certificate";
            var expected=Convert.FromHexString(fingerprint);
            using var tls=new SslStream(client.GetStream(),false,(_,cert,_,_)=>cert!=null &&
                CryptographicOperations.FixedTimeEquals(expected,SHA256.HashData(cert.GetRawCertData())));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {TargetHost="Stream-sys32 Relay",EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},timeout.Token);
            stage="token";
            var payload=Encoding.ASCII.GetBytes("SS32/CHECK/1\n"+token+"\n");
            try { await tls.WriteAsync(payload,timeout.Token); await tls.FlushAsync(timeout.Token); }
            finally { CryptographicOperations.ZeroMemory(payload); }
            var response=new byte[3];
            await tls.ReadExactlyAsync(response,timeout.Token);
            string reply=Encoding.ASCII.GetString(response);
            PairingSummary.Text=reply switch {
                "OK\n"=>"Paired ✓ · phone reachable, certificate and token verified; cellular ready.",
                "NC\n"=>"Paired ✓ · phone reachable and authenticated. Enable mobile data; cellular is not ready.",
                "NO\n"=>"Phone reachable, but token rejected. Copy fresh details after starting the relay.",
                _=>"Unexpected relay reply. Update both apps to the same version."
            };
            return reply=="OK\n" || (!requireCellular && reply=="NC\n");
        }
        catch (Exception)
        {
            PairingSummary.Text=stage switch {
                "network"=>"Cannot reach the phone at port 9443. Check hotspot connection, selected Wi-Fi adapter and phone relay address.",
                "certificate"=>"Phone reached, but TLS identity verification failed. Copy the current fingerprint; do not bypass verification.",
                _=>"Phone did not confirm pairing. Update both apps, restart the relay, and paste fresh credentials."
            };
            return false;
        }
        finally { pairingBusy=false; Config.IsEnabled=true; StartButton.IsEnabled=true; }
    }

    private async void ShowPairingQr(object sender, RoutedEventArgs e)
    {
        if (session is not null || pairingBusy) return;
        if (Adapter.SelectedItem is not AdapterChoice adapter || !PhonePairing.IsPrivateIpv4(adapter.Address))
        {
            MessageBox.Show(this, "Select your private IPv4 streaming adapter (the phone hotspot or shared Wi-Fi) first.", "Pair phone");
            return;
        }

        try
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Stream-sys32 one-time pairing", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection {new Oid("1.3.6.1.5.5.7.3.1")},false));
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(adapter.Address);
            request.CertificateExtensions.Add(san.Build());
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(10));
            string pin = Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();
            string challenge = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

            var listener = new TcpListener(adapter.Address, 9444);
            listener.Start(2);
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string payload = $"{PhonePairing.RequestProtocol}\n{adapter.Address}:{port}\n{pin}\n{challenge}";
                var matrix = new QRCodeWriter().encode(payload, BarcodeFormat.QR_CODE, 360, 360,
                    new Dictionary<EncodeHintType,object> { [EncodeHintType.MARGIN] = 4 });
                var pixels = new byte[matrix.Width * matrix.Height];
                for (int y=0; y<matrix.Height; y++)
                    for (int x=0; x<matrix.Width; x++)
                        pixels[y*matrix.Width+x] = matrix[x,y] ? (byte)0 : (byte)255;
                var bitmap = BitmapSource.Create(matrix.Width,matrix.Height,96,96,PixelFormats.Gray8,null,pixels,matrix.Width);
                bitmap.Freeze();

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var status = new TextBlock { Text="Waiting for your phone…", TextWrapping=TextWrapping.Wrap,
                    Margin=new Thickness(0,12,0,8), Foreground=(Brush)FindResource("MutedBrush") };
                var panel = new StackPanel { Margin=new Thickness(24) };
                panel.Children.Add(new TextBlock { Text="Pair your phone", FontSize=23, FontWeight=FontWeights.SemiBold });
                panel.Children.Add(new TextBlock { Text="Start the Android relay, scan this code, then approve pairing. Expires in 90 seconds. If Windows Firewall prompts, allow only trusted private networks.",
                    TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,10,0,12) });
                var image = new Image { Source=bitmap, Width=360, Height=360, Stretch=Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
                panel.Children.Add(image);
                panel.Children.Add(new TextBlock { Text=$"PC pairing endpoint: {adapter.Address}:9444", Margin=new Thickness(0,12,0,0) });
                panel.Children.Add(status);
                var cancel = new Button { Content="Cancel", HorizontalAlignment=HorizontalAlignment.Right, Padding=new Thickness(20,8,20,8), IsCancel=true };
                panel.Children.Add(cancel);
                var dialog = new Window { Owner=this, Title="Stream-sys32 · QR pairing", Content=new ScrollViewer { Content=panel, VerticalScrollBarVisibility=ScrollBarVisibility.Auto },
                    Width=450, SizeToContent=SizeToContent.Height, MaxHeight=SystemParameters.WorkArea.Height, ResizeMode=ResizeMode.NoResize,
                    WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=(Brush)FindResource("CanvasBrush"), Foreground=Brushes.White,
                    ShowInTaskbar=false };
                bool closed=false;
                (string Address,string Fingerprint,string Token)? result=null;
                dialog.Closed += (_,_) => { closed=true; timeout.Cancel(); listener.Stop(); image.Source=null; };
                cancel.Click += (_,_) => dialog.Close();
                dialog.Loaded += async (_,_) =>
                {
                    try
                    {
                        while (!timeout.IsCancellationRequested)
                        {
                            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
                            if (client.Client.RemoteEndPoint is not IPEndPoint peer || !PhonePairing.IsPrivateIpv4(peer.Address)) continue;
                            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                            attempt.CancelAfter(TimeSpan.FromSeconds(10));
                            try
                            {
                                using var tls = new SslStream(client.GetStream(),false);
                                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
                                    ServerCertificate=certificate, EnabledSslProtocols=SslProtocols.Tls12 | SslProtocols.Tls13
                                },attempt.Token);
                                byte[] length = new byte[2];
                                await tls.ReadExactlyAsync(length,attempt.Token);
                                int count=BinaryPrimitives.ReadUInt16BigEndian(length);
                                if (count is < 1 or > 512) continue;
                                byte[] bytes=new byte[count];
                                try
                                {
                                    await tls.ReadExactlyAsync(bytes,attempt.Token);
                                    if (bytes.Any(b=>b>127) || !PhonePairing.TryParseResponse(Encoding.ASCII.GetString(bytes),challenge,peer.Address,
                                        out var address,out var fingerprint,out var token)) continue;
                                    await tls.WriteAsync("OK\n"u8.ToArray(),attempt.Token);
                                    await tls.FlushAsync(attempt.Token);
                                    if (closed || timeout.IsCancellationRequested) return;
                                    result=(address,fingerprint,token);
                                    dialog.DialogResult=true;
                                    return;
                                }
                                finally { CryptographicOperations.ZeroMemory(bytes); }
                            }
                            catch when (!timeout.IsCancellationRequested) { if (!closed) status.Text="Pairing attempt rejected. Scan again before the code expires."; }
                        }
                    }
                    catch when (timeout.IsCancellationRequested) {}
                    catch { if (!closed) status.Text="Local pairing connection failed."; }
                    finally
                    {
                        listener.Stop();
                        if (!closed)
                        {
                            image.Source=null;
                            status.Text="Pairing ended. Close this window and open a new QR to retry.";
                            cancel.Content="Close";
                        }
                    }
                };
                if (dialog.ShowDialog()==true && result is { } accepted)
                {
                    PhoneAddress.Text=accepted.Address;
                    Fingerprint.Text=accepted.Fingerprint;
                    Token.Password=accepted.Token;
                    Log("QR details received. Verifying phone identity and token.");
                    await VerifyPhonePairingAsync();
                }
            }
            finally { listener.Stop(); }
        }
        catch { MessageBox.Show(this,"Could not open local QR pairing on TCP 9444. Check the selected adapter and whether the port is already in use, or use manual pairing.","Pair phone"); }
    }
}
