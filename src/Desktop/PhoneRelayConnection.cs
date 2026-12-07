using System.Net;
using System.Net.Sockets;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal static class PhoneRelayConnection
{
    internal static Task<RelayTlsConnection> OpenAsync(AdapterChoice adapter,IPEndPoint phone,string fingerprint,CancellationToken ct)
        => RelayTls.ConnectAsync(phone.Address,Convert.FromHexString(fingerprint),async token=>{
            var client=new TcpClient(AddressFamily.InterNetwork){NoDelay=true,SendBufferSize=128*1024};
            try
            {
                client.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(adapter.Index));
                client.Client.Bind(new IPEndPoint(adapter.Address,0));
                await client.ConnectAsync(phone.Address,phone.Port,token);
                return client;
            }
            catch{client.Dispose();throw;}
        },ct);
}
