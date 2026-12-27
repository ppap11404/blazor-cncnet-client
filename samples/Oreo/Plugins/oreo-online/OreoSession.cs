using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using CnCNetClient.Contracts;

namespace Oreo.Online;

// The host invokes ReceiveAsync concurrently. Serialize transitions, never wait for
// remote replies or an engine probe while holding the command gate.
internal sealed class OreoSession(IOnlineRoomHost host, Func<PreparedSpawn, CancellationToken, Task<string>> probe)
    : IOnlineRoomSession
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> closed = new(StringComparer.Ordinal);
    private Pending? current;
    private int disposed;

    public ImmutableArray<string> Commands => ["O2PREP", "O2ACK", "O2NO", "O2STOP", "START"];

    private sealed class Pending(LaunchAttempt attempt, OnlineRoomSnapshot room, CancellationToken roomClosed)
    {
        public readonly LaunchAttempt Attempt = attempt;
        public readonly OnlineRoomSnapshot Room = room;
        public readonly bool Owner = Names.Equals(room.Host, room.Self);
        public readonly CancellationTokenSource Stop =
            CancellationTokenSource.CreateLinkedTokenSource(attempt.Cancelled, roomClosed);
        public readonly TaskCompletionSource Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly Dictionary<string, string> Replies = new(Names);
        public string Payload = "";
        public string Tag = "";
        public string? Local;
        public volatile bool Committed;

        public void SetPayload(string payload)
        {
            Payload = payload;
            Tag = OreoCheck.Digest(payload);
            Stage("checking");
        }

        // Keep Fix2 diagnostics separate from the IRC log. No raw player data.
        public void Stage(string stage)
        {
            if (Tag.Length == 0) return;
            try
            {
                var dir = Path.Combine(AppContext.BaseDirectory, "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "Oreo-Start.log"),
                    $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ} Oreo Fix2 result={stage} tag={Tag}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private bool Live(Pending p) => Volatile.Read(ref disposed) == 0 &&
        ReferenceEquals(Volatile.Read(ref current), p) && !p.Committed && !p.Stop.IsCancellationRequested;

    private void Notice(string text, Guid? id = null, RoomNoticeLevel level = RoomNoticeLevel.Warning) =>
        host.Report(new RoomNotice(level, id, text));

    private static string Problem(string code) => code switch
    {
        "busy" => "还有玩家未退出上一局，请全部返回房间后重试。",
        "timeout" => "开局校验超时，请确认所有人已加载 Oreo 联机插件。",
        "roster" => "成员或隧道不一致，请刷新节点后重试。",
        "probe" => "游戏校验失败，请检查 Oreo.exe、地图和规则文件。",
        _ when int.TryParse(code, out int i) && i >= 0 && i < OreoCheck.Labels.Length =>
            $"双方的 {OreoCheck.Labels[i]} 不一致，请统一后重试。个人设置未改动。",
        _ => "本次开局已取消，请重新准备。"
    };

    private static bool ValidRoom(OnlineRoomSnapshot r) =>
        r.Humans.Length is >= 1 and <= 8 && r.Humans.Distinct(Names).Count() == r.Humans.Length &&
        r.Humans.Contains(r.Self, Names) && r.Humans.Contains(r.Host, Names) &&
        r.Humans.All(n => !string.IsNullOrWhiteSpace(n) && n.IndexOfAny([';', ' ', '\r', '\n']) < 0);

    private Pending? Begin(OnlineRoomSnapshot room, CancellationToken token, int? gameId = null)
    {
        if (current != null || token.IsCancellationRequested || Volatile.Read(ref disposed) != 0) return null;
        if (!ValidRoom(room)) { Notice(Problem("roster")); return null; }
        // API 3 freezes launch data here. A missing map can reject the attempt
        // before it exists. On a guest, ReceivePrep must still send O2NO.
        LaunchAttempt? attempt;
        try { attempt = host.TryBegin(room.Revision, Timeout, gameId); }
        catch (InvalidOperationException ex)
        {
            Notice($"无法准备本局：{ex.Message}");
            return null;
        }
        if (attempt == null) { Notice("房间状态已变化，请重新准备。"); return null; }
        var p = new Pending(attempt, room, token);
        Volatile.Write(ref current, p);
        return p;
    }

    public async ValueTask StartAsync(OnlineRoomSnapshot room, CancellationToken roomClosed)
    {
        if (!Names.Equals(room.Host, room.Self)) return;
        // API 3 allocation can block, and Commit switches back to the UI thread.
        var finished = await Task.Run(async () =>
        {
            await gate.WaitAsync(roomClosed).ConfigureAwait(false);
            try
            {
                var p = Begin(room, roomClosed);
                if (p == null) return Task.CompletedTask;
                try
                {
                    if (room.Humans.Length == 1)
                    {
                        await host.PrepareAsync(p.Attempt.Id, new OnlineSpawnPlan(
                            room.Humans, room.Humans, [new SpawnPeer(room.Self, "0.0.0.0", 0)], false, null));
                        await Commit(p, $"{p.Attempt.GameId};{room.Self};0.0.0.0:0");
                    }
                    else
                    {
                        var relay = room.SelectedRelay ?? throw new InvalidDataException("请先选择隧道。");
                        var slots = await host.AllocateAsync(p.Attempt.Id);
                        if (!Live(p)) return Task.CompletedTask;
                        var ids = slots.ToDictionary(s => s.Name, s => OreoTunnel.WireId(s.RawId), Names);
                        if (ids.Count != room.Humans.Length || !room.Humans.All(ids.ContainsKey))
                            throw new InvalidDataException(Problem("roster"));
                        OreoTunnel.ValidateIds(ids.Values.ToArray(), room.Humans.Length);
                        p.SetPayload(p.Attempt.GameId.ToString(CultureInfo.InvariantCulture) +
                            string.Concat(room.Humans.Select(n => $";{n};{relay.Address}:{relay.UdpPort}:{ids[n]}")));
                        await Prepare(p, relay, ids);
                    }
                }
                catch (Exception ex) { await Fail(p, ex); }
                return p.Finished.Task;
            }
            finally { gate.Release(); }
        }, roomClosed).ConfigureAwait(false);
        await finished.WaitAsync(roomClosed).ConfigureAwait(false);
    }

    private async Task Prepare(Pending p, RelayEndpoint relay, Dictionary<string, int> ids)
    {
        var source = p.Room.Humans.OrderByDescending(n => Names.Equals(n, p.Room.Host))
            .ThenBy(n => n, Names).ToImmutableArray();
        int local = source.IndexOf(p.Room.Self, 0, Names);
        var multi = source.OrderBy(n => Names.Equals(n, p.Room.Self) ? 0 : 1).ToImmutableArray();
        var bridge = new OreoTunnel(relay.Address, relay.UdpPort, source.Select(n => ids[n]).ToArray(), local);
        try
        {
            if (!host.TryAttach(p.Attempt.Id, bridge)) throw new InvalidOperationException("本次开局已过期。");
        }
        catch { await bridge.DisposeAsync(); throw; }

        var peers = source.Select((name, i) => new SpawnPeer(name, "127.0.0.1",
            i == local ? bridge.GamePort : bridge.PeerPort(ids[name]))).ToImmutableArray();
        var files = await host.PrepareAsync(p.Attempt.Id, new OnlineSpawnPlan(source, multi, peers, true, null));
        if (!Live(p)) return;
        if (p.Owner) await host.SendAsync("O2PREP", p.Payload, p.Stop.Token);
        if (!Live(p)) return;
        Notice("正在核对游戏版本、地图和规则…", p.Attempt.Id, RoomNoticeLevel.Info);
        _ = ProbeAndReply(p, files);
    }

    private async Task ProbeAndReply(Pending p, PreparedSpawn files)
    {
        string? result = null;
        try { result = await probe(files, p.Stop.Token).ConfigureAwait(false); }
        catch (Exception) when (!Live(p)) { return; }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Live(p)) return;
            if (result == null || !OreoCheck.Valid(result)) { await Abort(p, "probe"); return; }
            p.Local = result;
            if (p.Owner) await CheckReplies(p);
            else await host.SendAsync("O2ACK", $"{p.Tag} {result}", p.Stop.Token);
        }
        catch (Exception ex) { await Fail(p, ex); }
        finally { gate.Release(); }
    }

    public async ValueTask ReceiveAsync(OnlineRoomSnapshot room, RoomCommand command, CancellationToken roomClosed)
    {
        await gate.WaitAsync(roomClosed).ConfigureAwait(false);
        try
        {
            if (roomClosed.IsCancellationRequested || Volatile.Read(ref disposed) != 0) return;
            string op = command.Command.ToUpperInvariant(), args = command.Arguments;
            bool fromHost = Names.Equals(command.Sender, room.Host);
            if (Names.Equals(command.Sender, room.Self) || !room.Humans.Contains(command.Sender, Names)) return;
            if (op == "O2PREP" && fromHost)
            {
                await ReceivePrep(room, args, roomClosed);
                return;
            }
            var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (op == "O2STOP" && fromHost && parts.Length == 2 && parts[0].Length == 20)
                closed.TryAdd(parts[0], 0); // STOP can overtake PREP on the task pool.
            var p = Volatile.Read(ref current);
            if (p == null || !Live(p))
            {
                if (op == "START" && fromHost && p == null && !closed.ContainsKey(OreoCheck.Digest(args)))
                    Notice("房主未完成 Oreo 联机校验，请检查双方的联机插件版本。");
                return;
            }
            if (!Names.Equals(room.Host, p.Room.Host) || !p.Room.Humans.Contains(command.Sender, Names)) return;
            if (op == "START")
            {
                if (!p.Owner && fromHost && p.Local != null && args == p.Payload) await Commit(p, null);
                return;
            }
            if (parts.Length != 2 || parts[0] != p.Tag) return;
            if (!p.Owner && fromHost && op == "O2STOP") await Abort(p, parts[1], notify: false);
            else if (p.Owner && op == "O2NO") await Abort(p, parts[1] is "busy" or "roster" ? parts[1] : "probe");
            else if (p.Owner && op == "O2ACK" && OreoCheck.Valid(parts[1]) && p.Replies.TryAdd(command.Sender, parts[1]))
                await CheckReplies(p);
        }
        finally { gate.Release(); }
    }

    private async Task ReceivePrep(OnlineRoomSnapshot room, string payload, CancellationToken token)
    {
        string tag = OreoCheck.Digest(payload);
        if (closed.ContainsKey(tag) || current?.Tag == tag) return;
        if (current != null) { await host.SendAsync("O2NO", tag + " busy", token); return; }
        var parts = payload.Split(';');
        if (!int.TryParse(parts[0], out int gameId) || gameId < 0 ||
            !OreoTunnel.TryReadStart(parts, room.Humans, out var address, out var port, out var ids) ||
            !room.KnownRelays.Append(room.SelectedRelay).Any(r => r?.Address == address && r.UdpPort == port))
        {
            await host.SendAsync("O2NO", tag + " roster", token);
            Notice(Problem("roster"));
            return;
        }
        var p = Begin(room, token, gameId);
        if (p == null) { await host.SendAsync("O2NO", tag + " roster", token); return; }
        p.SetPayload(payload);
        try { await Prepare(p, new RelayEndpoint(address, port), ids); }
        catch (Exception ex) { await Fail(p, ex); }
    }

    private async Task CheckReplies(Pending p)
    {
        if (p.Local == null) return;
        foreach (var reply in p.Replies)
        {
            int diff = OreoCheck.Difference(p.Local, reply.Value);
            if (diff < 0) continue;
            Notice($"玩家 {reply.Key} 未通过校验。", p.Attempt.Id);
            await Abort(p, diff.ToString(CultureInfo.InvariantCulture));
            return;
        }
        if (p.Replies.Count == p.Room.Humans.Length - 1) await Commit(p, p.Payload);
    }

    private async Task Commit(Pending p, string? payload)
    {
        if (!Live(p)) return;
        try
        {
            var outcome = await host.CommitAsync(p.Attempt.Id, payload);
            if (outcome.Committed) { p.Committed = true; p.Stage("agreed"); p.Finished.TrySetResult(); }
            else await Abort(p, "probe", message: outcome.Reason);
        }
        catch (Exception ex) { await Fail(p, ex); }
    }

    private Task Fail(Pending p, Exception ex) => Abort(p, "probe", message: $"开局失败：{ex.Message}");

    private async Task Abort(Pending p, string code, bool notify = true, string? message = null)
    {
        if (!Live(p)) return;
        try
        {
            if (notify && p.Tag.Length != 0)
                await host.SendAsync(p.Owner ? "O2STOP" : "O2NO", $"{p.Tag} {code}", p.Stop.Token);
        }
        finally
        {
            Finish(p.Attempt.Id);
            await host.CancelAsync(p.Attempt.Id, message ?? Problem(code));
        }
    }

    // Host may call this inline from CancelAsync, so never wait on the command gate here.
    private Pending? Finish(Guid id)
    {
        var p = Volatile.Read(ref current);
        if (p == null || p.Attempt.Id != id || Interlocked.CompareExchange(ref current, null, p) != p) return null;
        if (p.Tag.Length != 0) closed.TryAdd(p.Tag, 0);
        if (!p.Committed) p.Stage("cancelled");
        p.Stop.Cancel();
        p.Stop.Dispose();
        p.Finished.TrySetResult();
        return p;
    }

    public async ValueTask EndedAsync(Guid id, LaunchEnd reason)
    {
        var p = Finish(id);
        if (p == null || reason is LaunchEnd.Disposed or LaunchEnd.Cancelled) return;
        string code = reason == LaunchEnd.Timeout ? "timeout" : "roster";
        Notice(Problem(code), id);
        if (!p.Committed && p.Tag.Length > 0 && Volatile.Read(ref disposed) == 0)
            await host.SendAsync(p.Owner ? "O2STOP" : "O2NO", $"{p.Tag} {code}", CancellationToken.None);
    }

    public ValueTask ProcessExitedAsync(Guid id, int exitCode)
    {
        if (Finish(id) != null && exitCode == -1) Notice("游戏进程启动失败。", id);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref disposed, 1);
        if (Volatile.Read(ref current) is { } p) Finish(p.Attempt.Id);
        return ValueTask.CompletedTask;
    }
}
