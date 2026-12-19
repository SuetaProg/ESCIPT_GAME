using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace ChessGame.Core.Services.Network;

public sealed record LobbyPlayerProfile(
    string PlayerId,
    string Nickname,
    string Bio,
    string? AvatarBase64,
    string Ip,
    int GamePort,
    bool IsHostReady,
    DateTime LastSeenUtc,
    int GamesPlayed = 0,
    int Wins = 0,
    int Losses = 0,
    int Draws = 0);

public sealed record GameInviteMessage(
    string InviteId,
    string FromPlayerId,
    string FromNickname,
    string FromBio,
    string? FromAvatarBase64,
    string FromIp,
    int GamePort,
    int ReplyPort = 0,
    int FromGamesPlayed = 0,
    int FromWins = 0,
    int FromLosses = 0,
    int FromDraws = 0);

public sealed record GameInviteResponse(
    string InviteId,
    bool Accepted,
    string ResponderNickname);

public sealed record LobbyPacket(
    string Type,
    LobbyPlayerProfile? Profile = null,
    GameInviteMessage? Invite = null,
    GameInviteResponse? InviteResponse = null);

public static class LanLobbyPresenceService
{
    public const int PresencePort = 5056;
    public const int PollIntervalMs = 2000;

    private const string PacketTypePresence = "Presence";
    private const string PacketTypeInvite = "Invite";
    private const string PacketTypeInviteReply = "InviteReply";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task BroadcastPresenceLoopAsync(
        Func<LobbyPlayerProfile> localProfileProvider,
        int pollIntervalMs = PollIntervalMs,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(localProfileProvider);
        int interval = Math.Max(250, pollIntervalMs);

        using var udpClient = new UdpClient();
        udpClient.EnableBroadcast = true;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                LobbyPlayerProfile profile = localProfileProvider() with { LastSeenUtc = DateTime.UtcNow };
                var packet = new LobbyPacket(PacketTypePresence, Profile: profile);
                string json = JsonSerializer.Serialize(packet, JsonOptions);
                byte[] bytes = Encoding.UTF8.GetBytes(json);

                foreach (IPEndPoint target in GetBroadcastTargets(PresencePort))
                {
                    try
                    {
                        await udpClient.SendAsync(bytes, bytes.Length, target).WaitAsync(ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch
                    {
                        // Пропускаем недоступный интерфейс
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // Игнорируем временные сетевые ошибки и продолжаем цикл опроса
            }

            try
            {
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static IEnumerable<IPEndPoint> GetBroadcastTargets(int port)
    {
        var targets = new HashSet<string>
        {
            $"{IPAddress.Broadcast}:{port}",
            $"127.0.0.1:{port}"
        };

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;

                var props = ni.GetIPProperties();
                foreach (var unicast in props.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask is null)
                        continue;

                    byte[] ipBytes = unicast.Address.GetAddressBytes();
                    byte[] maskBytes = unicast.IPv4Mask.GetAddressBytes();
                    if (ipBytes.Length != 4 || maskBytes.Length != 4)
                        continue;

                    byte[] bcastBytes = new byte[4];
                    for (int i = 0; i < 4; i++)
                    {
                        bcastBytes[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
                    }

                    targets.Add($"{new IPAddress(bcastBytes)}:{port}");
                }
            }
        }
        catch
        {
            // Оставляем базовые адреса
        }

        foreach (string entry in targets)
        {
            int colon = entry.LastIndexOf(':');
            if (colon > 0 && IPAddress.TryParse(entry[..colon], out IPAddress? ip))
            {
                yield return new IPEndPoint(ip, port);
            }
        }
    }

    public static async Task ListenAsync(
        Func<LobbyPlayerProfile> localProfileProvider,
        Action<LobbyPlayerProfile> onPlayerSeen,
        Func<GameInviteMessage, Task<bool>> onInviteReceived,
        Action<GameInviteResponse>? onInviteResponseReceived = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(localProfileProvider);
        ArgumentNullException.ThrowIfNull(onPlayerSeen);
        ArgumentNullException.ThrowIfNull(onInviteReceived);

        using var udpClient = new UdpClient();
        udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udpClient.EnableBroadcast = true;
        udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, PresencePort));

        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await udpClient.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                continue;
            }

            string json = Encoding.UTF8.GetString(result.Buffer);
            string senderIp = result.RemoteEndPoint.Address.ToString();

            LobbyPacket? packet = TryDeserialize<LobbyPacket>(json);
            if (packet is null)
                continue;

            if (string.Equals(packet.Type, PacketTypePresence, StringComparison.Ordinal) && packet.Profile is not null)
            {
                LobbyPlayerProfile profile = packet.Profile;
                if (string.IsNullOrWhiteSpace(profile.PlayerId))
                    continue;

                LobbyPlayerProfile localProfile = localProfileProvider();
                if (string.Equals(profile.PlayerId, localProfile.PlayerId, StringComparison.Ordinal))
                    continue;

                string resolvedIp = string.IsNullOrWhiteSpace(profile.Ip) || profile.Ip == "127.0.0.1"
                    ? senderIp
                    : profile.Ip;

                onPlayerSeen(profile with
                {
                    Ip = resolvedIp,
                    LastSeenUtc = DateTime.UtcNow
                });
            }
            else if (string.Equals(packet.Type, PacketTypeInvite, StringComparison.Ordinal) && packet.Invite is not null)
            {
                GameInviteMessage invite = packet.Invite;
                string replyIp = !string.IsNullOrWhiteSpace(senderIp) && senderIp != "127.0.0.1"
                    ? senderIp
                    : (!string.IsNullOrWhiteSpace(invite.FromIp) ? invite.FromIp : senderIp);

                int replyPort = invite.ReplyPort is > 0 and <= 65535 ? invite.ReplyPort : PresencePort;
                GameInviteMessage normalizedInvite = invite with { FromIp = replyIp };

                _ = Task.Run(async () =>
                {
                    bool accepted = false;
                    try
                    {
                        accepted = await onInviteReceived(normalizedInvite).ConfigureAwait(false);
                    }
                    catch
                    {
                        accepted = false;
                    }

                    LobbyPlayerProfile localProfile = localProfileProvider();
                    var response = new GameInviteResponse(
                        InviteId: normalizedInvite.InviteId,
                        Accepted: accepted,
                        ResponderNickname: localProfile.Nickname);

                    await SendInviteResponseAsync(
                        targetIp: replyIp,
                        targetPort: replyPort,
                        response: response,
                        ct: ct).ConfigureAwait(false);
                });
            }
            else if (string.Equals(packet.Type, PacketTypeInviteReply, StringComparison.Ordinal) && packet.InviteResponse is not null)
            {
                onInviteResponseReceived?.Invoke(packet.InviteResponse);
            }
        }
    }

    public static async Task<GameInviteResponse?> SendInviteAndWaitAsync(
        string targetIp,
        GameInviteMessage invite,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        if (!IPAddress.TryParse(targetIp, out IPAddress? parsedIp))
            return null;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeout);

        using var listener = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        int localReplyPort = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;
        var replyTcs = new TaskCompletionSource<GameInviteResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);

        _ = Task.Run(async () =>
        {
            while (!linkedCts.Token.IsCancellationRequested)
            {
                try
                {
                    UdpReceiveResult recv = await listener.ReceiveAsync(linkedCts.Token).ConfigureAwait(false);
                    string text = Encoding.UTF8.GetString(recv.Buffer);
                    var packet = TryDeserialize<LobbyPacket>(text);
                    if (packet is not null &&
                        string.Equals(packet.Type, PacketTypeInviteReply, StringComparison.Ordinal) &&
                        packet.InviteResponse is { } resp &&
                        resp.InviteId == invite.InviteId)
                    {
                        replyTcs.TrySetResult(resp);
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Продолжаем ожидание до таймаута
                }
            }

            replyTcs.TrySetResult(null);
        });

        try
        {
            GameInviteMessage outboundInvite = invite with { ReplyPort = localReplyPort };
            var packet = new LobbyPacket(PacketTypeInvite, Invite: outboundInvite);
            string json = JsonSerializer.Serialize(packet, JsonOptions);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            var endPoint = new IPEndPoint(parsedIp, PresencePort);

            using var sender = new UdpClient();
            await sender.SendAsync(bytes, bytes.Length, endPoint).WaitAsync(linkedCts.Token).ConfigureAwait(false);

            return await replyTcs.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static async Task SendInviteResponseAsync(
        string targetIp,
        int targetPort,
        GameInviteResponse response,
        CancellationToken ct)
    {
        if (!IPAddress.TryParse(targetIp, out IPAddress? parsedIp))
            return;

        try
        {
            var packet = new LobbyPacket(PacketTypeInviteReply, InviteResponse: response);
            string json = JsonSerializer.Serialize(packet, JsonOptions);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            var endPoint = new IPEndPoint(parsedIp, targetPort);

            using var sender = new UdpClient();
            await sender.SendAsync(bytes, bytes.Length, endPoint).WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // Игнорируем ошибку отправки ответа при отмене/выходе
        }
    }

    private static T? TryDeserialize<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            return default;
        }
    }
}