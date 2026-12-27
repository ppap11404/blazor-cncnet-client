#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace CnCNetClient.Domain.Multiplayer;

/// CnCNet V2 carries two big-endian 16-bit player IDs, not OS port numbers.
/// Each local peer socket gives Oreo's direct transport one stable endpoint.
public sealed class OreoTunnel : IDisposable
{
    private readonly Socket uplink = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly Dictionary<int, Socket> peers = new();
    private readonly CancellationTokenSource stop = new();
    private readonly List<Task> pumps = new();
    private readonly int self;
    private int disposed;
    // Optional LL1 room diagnosis. Never log packet contents, endpoints or player names.
    private int fromGame, toRelay, fromRelay, toGame, rejected, relayErrors, localErrors;
    private readonly object statsLock = new();
    private string lastError = "-";
    private string roomTag = "";
    private int localSeat;
    private long began;
    private static string Tag(string value)
    {
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(value)))[..12];
    }
    private void Snapshot(string status)
    {
        try
        {
            lock (statsLock)
            {
                var dir = Path.Combine(AppContext.BaseDirectory, "logs");
                Directory.CreateDirectory(dir);
                string progress = $"gameTX={Volatile.Read(ref fromGame)} relayTX={Volatile.Read(ref toRelay)} relayRX={Volatile.Read(ref fromRelay)} gameRX={Volatile.Read(ref toGame)} dropped={Volatile.Read(ref rejected)} localErrors={Volatile.Read(ref localErrors)} relayErrors={Volatile.Read(ref relayErrors)} last={Volatile.Read(ref lastError)}";
                string line = $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ} {status} room={roomTag} seat={localSeat} elapsed={(Environment.TickCount64 - began) / 1000}s {progress}";
                File.AppendAllText(Path.Combine(dir, "Oreo-Link.log"),line + Environment.NewLine);
            }
        }
        catch (Exception) { /* Observability must not change gameplay. */ }
    }
    private async Task ReportLink(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(5000, token).ConfigureAwait(false);
                Snapshot("sample");
            }
        }
        catch (OperationCanceledException) { }
    }

    public int GamePort { get; private set; }
    public int PeerPort(int id) => ((IPEndPoint)peers[id].LocalEndPoint!).Port;

    public static bool IsOreo(string? id) => string.Equals(id, "oreo", StringComparison.OrdinalIgnoreCase);
    public static bool IsRoom(string? channel) =>
        channel is { Length: 24 } && channel.StartsWith("#cncnet-oreo-game", StringComparison.OrdinalIgnoreCase)
        && channel.AsSpan(17).IndexOfAnyExceptInRange('0', '9') < 0;

    // V2 may serialize a 16-bit ID as a signed short. Keep its exact bits.
    // Leave invalid inputs out of range for the normal validation below.
    internal static int WireId(int value) =>
        value is >= short.MinValue and < 0 ? unchecked((ushort)value) : value;

    // START carries the same IP and listening port for every member, but a unique V2 ID.
    // Keep the room unchanged until the whole roster and the local tunnel list agree.
    public static bool TryReadStart(string[] parts, IEnumerable<string> names, out string address,
        out int serverPort, out Dictionary<string, int> ids)
    {
        address = string.Empty;
        serverPort = 0;
        ids = new(StringComparer.OrdinalIgnoreCase);
        var missing = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        if (missing.Count is < 2 or > 8 || parts.Length != 1 + 2 * missing.Count) return false;
        for (int i = 1; i < parts.Length; i += 2)
        {
            var fields = parts[i + 1].Split(':');
            if (fields.Length != 3 || !int.TryParse(fields[1], out int udp) || udp is < 1 or > 65535
                || !int.TryParse(fields[2], out int rawId)) return false;
            int id = WireId(rawId);
            if (id is < 1 or > ushort.MaxValue
                || !missing.Remove(parts[i]) || ids.ContainsValue(id)
                || (i > 1 && (fields[0] != address || udp != serverPort))) return false;
            address = fields[0];
            serverPort = udp;
            ids.Add(parts[i], id);
        }
        return IPAddress.TryParse(address, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork
            && !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.Broadcast);
    }

    public static List<PlayerInfo> Ordered(List<PlayerInfo> players, string host)
    {
        if (players.Count is < 2 or > 8 || players.Any(p => string.IsNullOrWhiteSpace(p.Name))
            || players.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != players.Count
            || !players.Any(p => string.Equals(p.Name, host, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Oreo 房间成员列表不完整，请重新进入房间。");
        return players.OrderByDescending(p => string.Equals(p.Name, host, StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void ValidateIds(int[] ids, int count)
    {
        if (count is < 2 or > 8 || ids.Length != count || ids.Any(id => id is < 1 or > 65535)
            || ids.Distinct().Count() != count)
            throw new InvalidDataException("隧道返回的玩家编号无效或重复，请重新开始或更换隧道。");
    }

    public OreoTunnel(string address, int port, int[] ids, int localIndex)
    {
        try
        {
            ValidateIds(ids, ids.Length);
            if (!IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork
                || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.Broadcast) || port is < 1 or > 65535)
                throw new InvalidDataException("未找到房主选择的 CnCNet V2 隧道，请刷新隧道列表。");
            self = ids[localIndex];
            uplink.Connect(ip, port);
            using var reservation = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            reservation.Bind(new IPEndPoint(IPAddress.Any, 0));
            GamePort = ((IPEndPoint)reservation.LocalEndPoint!).Port;
            foreach (int id in ids.Where(id => id != self))
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                peers.Add(id, socket);
                socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                socket.Connect(IPAddress.Loopback, GamePort);
            }
            localSeat = localIndex;
            began = Environment.TickCount64;
            roomTag = Tag($"{address}:{port}:" + string.Join(",", ids));
            Snapshot("open");
            pumps.Add(ReportLink(stop.Token));
            foreach (var pair in peers)
                pumps.Add(Pump(pair.Value, pair.Key, stop.Token));
            pumps.Add(Pump(uplink, null, stop.Token));
        }
        catch { Dispose(); throw; }
    }

    private async Task Pump(Socket socket, int? destination, CancellationToken token)
    {
        byte[] packet = new byte[65507];
        int offset = destination.HasValue ? 4 : 0;
        if (destination is int id)
        {
            BinaryPrimitives.WriteUInt16BigEndian(packet, (ushort)self);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)id);
        }
        while (!token.IsCancellationRequested)
        {
            try
            {
                int n = await socket.ReceiveAsync(packet.AsMemory(offset), SocketFlags.None, token).ConfigureAwait(false);
                if (destination.HasValue)
                {
                    if (n > 0)
                    {
                        Interlocked.Increment(ref fromGame);
                        await uplink.SendAsync(packet.AsMemory(0, n + 4), SocketFlags.None, token).ConfigureAwait(false);
                        Interlocked.Increment(ref toRelay);
                    }
                }
                else
                {
                    Interlocked.Increment(ref fromRelay);
                    if (n > 4 && BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2)) == self
                        && peers.TryGetValue(BinaryPrimitives.ReadUInt16BigEndian(packet), out var peer))
                    {
                        await peer.SendAsync(packet.AsMemory(4, n - 4), SocketFlags.None, token).ConfigureAwait(false);
                        Interlocked.Increment(ref toGame);
                    }
                    else Interlocked.Increment(ref rejected);
                }
            }
            catch (Exception) when (token.IsCancellationRequested) { break; }
            catch (SocketException e)
            {
                if (destination.HasValue) Interlocked.Increment(ref localErrors);
                else Interlocked.Increment(ref relayErrors);
                Volatile.Write(ref lastError,e.SocketErrorCode.ToString());
                // A peer can finish loading before the local game has bound its port.
                if (e.SocketErrorCode != SocketError.ConnectionReset)
                    CnCNetClient.Tools.Logger.Log($"Oreo UDP: {e.SocketErrorCode}");
                await Task.Delay(30).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel();
        if (roomTag.Length != 0) Snapshot("closed");
        uplink.Dispose();
        foreach (var socket in peers.Values) socket.Dispose();
        _ = Task.WhenAll(pumps).ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
    }
}
