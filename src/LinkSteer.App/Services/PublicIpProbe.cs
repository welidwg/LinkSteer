using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LinkSteer.App.Services;

/// <summary>Probes the real public IPv4 address seen when binding to a specific local adapter IP.</summary>
public static class PublicIpProbe
{
    public static async Task<string> CheckAsync(string localIPv4, CancellationToken ct = default)
    {
        if (!IPAddress.TryParse(localIPv4, out IPAddress? localIp))
        {
            return "Invalid IP";
        }

        try
        {
            IPAddress[] targets = await Dns.GetHostAddressesAsync("api.ipify.org", ct).ConfigureAwait(false);
            IPAddress? remoteIp = targets.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (remoteIp is null)
            {
                return "DNS failed";
            }

            using var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            sock.Bind(new IPEndPoint(localIp, 0));

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(4000);
            await sock.ConnectAsync(new IPEndPoint(remoteIp, 80), timeout.Token).ConfigureAwait(false);

            byte[] req = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: api.ipify.org\r\nConnection: close\r\n\r\n");
            await sock.SendAsync(req, SocketFlags.None, timeout.Token).ConfigureAwait(false);

            byte[] buf = new byte[1024];
            var sb = new StringBuilder();
            int n;
            while ((n = await sock.ReceiveAsync(buf, SocketFlags.None, timeout.Token).ConfigureAwait(false)) > 0)
            {
                sb.Append(Encoding.ASCII.GetString(buf, 0, n));
            }

            string text = sb.ToString();
            int idx = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            return idx >= 0 ? text[(idx + 4)..].Trim() : "No reply";
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return "Timed out";
        }
    }
}
