using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ChessGame.Core.Services.Network;

public static class LanDiscovery
{
    public const int DiscoveryPort = 5056;
    private const string DiscoverRequest = "CHESS_DISCOVER_V1";
    private const string HereReply = "CHESS_HERE_V1";

    // Хост: висит в фоне
    public static async Task AdvertiseAsync(int gamePort, CancellationToken ct)
    {
        using var udp = new UdpClient(DiscoveryPort);
        udp.EnableBroadcast = true;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var received = await udp.ReceiveAsync(ct);
                var text = Encoding.UTF8.GetString(received.Buffer);
                if (text != DiscoverRequest) continue;

                var reply = $"{HereReply}|{Environment.MachineName}|{gamePort}";
                var bytes = Encoding.UTF8.GetBytes(reply);
                await udp.SendAsync(bytes, received.RemoteEndPoint, ct);
            }
            catch (OperationCanceledException) { return; }
            catch { /* битый пакет */ }
        }
    }

    public sealed record FoundServer(string Name, string Ip, int Port);

    // Клиент: ждёт ответы waitMs миллисекунд
    public static async Task<IReadOnlyList<FoundServer>> DiscoverAsync(
        int waitMs = 1000, CancellationToken ct = default)
    {
        var found = new List<FoundServer>();
        using var udp = new UdpClient();
        udp.EnableBroadcast = true;

        var request = Encoding.UTF8.GetBytes(DiscoverRequest);
        await udp.SendAsync(request, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort), ct);

        var deadline = DateTime.UtcNow.AddMilliseconds(waitMs);
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;

            using var timeoutCts = new CancellationTokenSource(remaining);
            try
            {
                var received = await udp.ReceiveAsync(timeoutCts.Token);
                var text = Encoding.UTF8.GetString(received.Buffer);
                var parts = text.Split('|');
                if (parts.Length != 3 || parts[0] != HereReply) continue;

                found.Add(new FoundServer(
                    Name: parts[1],
                    Ip: received.RemoteEndPoint.Address.ToString(),
                    Port: int.Parse(parts[2])));
            }
            catch (OperationCanceledException) { break; }
            catch { /* битый пакет */ }
        }
        return found;
    }
}