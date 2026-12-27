using CnCNetClient.Core;
using CnCNetClient.Domain.Multiplayer;
using CnCNetClient.Integration.XnaCompat;
using CnCNetClient.Online;
using CnCNetClient.Tools;

namespace BlazorCncnetClient.Infrastructure;

public sealed partial class GameRoomService
{
    // A prepared game owns its sockets and spawn files until commit or cancellation.
    // A late reply can only refer to its exact proposal, never the next attempt.
    private sealed class Proposal(string payload, IEnumerable<string> names)
    {
        internal readonly string Payload = payload;
        internal readonly string Token = OreoCheck.Digest(payload);
        internal readonly HashSet<string> Members = new(names, StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string,string> Replies = new(StringComparer.OrdinalIgnoreCase);
        internal readonly CancellationTokenSource Stop = new();
        internal string? Local;
    }

    private Proposal? _proposal;
    private string? _running;
    private string? _lastClosed;
    internal event Action? PrepareOreo;
    internal event Action? CancelOreo;
    internal bool OreoBusy => _proposal != null || _running != null;
    internal bool OreoCommitted => _running != null;

    private void Wire(string text) => _gameChannel?.SendCTCPMessage(text, QueuedMessageType.SYSTEM_MESSAGE, 10);
    private void Status(string text) => _gameChannel?.AddMessage(new ChatMessage(ColorConstants.Yellow, text));
    private static string Failure(string why) => why switch
    {
        "busy" => "有玩家上一局尚未退出，请全部返回房间再开始。",
        "roster" => "房间成员或隧道已变化，请重新准备。",
        "timeout" => "开局校验超时，请确认所有玩家都已安装 V2-Fix2，并已返回房间。",
        "probe" => "未能读取游戏配置，请检查 Oreo.exe、地图和规则文件。",
        _ when int.TryParse(why, out int i) && i >= 0 && i < OreoCheck.Labels.Length =>
            $"双方的 {OreoCheck.Labels[i]} 不一致，请统一后重新开始。个人设置未改动。",
        _ => "本次开局已取消，请重新准备。"
    };

    private void ClearProposal()
    {
        if (_proposal is not { } p) return;
        _proposal = null;
        _lastClosed = p.Token;
        p.Stop.Cancel();
        p.Stop.Dispose();
    }

    private void AbortOreo(string why, bool notify = true)
    {
        if (_proposal is not { } p) return;
        ClearProposal();
        Logger.Log($"Oreo Fix2 result=cancelled tag={p.Token} reason={why}");
        CancelOreo?.Invoke();
        if (notify) Wire($"{(IsHost ? "O2STOP" : "O2NO")} {p.Token} {why}");
        Status(Failure(why));
        NotifyChanged();
    }

    internal void FinishOreo()
    {
        if (_running == null) return;
        _running = null;
        NotifyChanged();
    }

    private void BeginOreo(string payload)
    {
        if (OreoBusy) return;
        var p = _proposal = new Proposal(payload, _players.Keys);
        Logger.Log($"Oreo Fix2 result=checking tag={p.Token}");
        var token = p.Stop.Token;
        _ = ExpireOreo(p, token);
        try
        {
            if (PrepareOreo == null) throw new InvalidOperationException("缺少开局服务。");
            PrepareOreo.Invoke();
            if (IsHost) Wire("O2PREP " + payload);
            Status("正在核对所有玩家的游戏版本、地图和规则…");
            NotifyChanged();
            _ = CheckOreo(p, ProgramConstants.GamePath, token);
        }
        catch (Exception ex)
        {
            Logger.Log("Oreo preparation: " + ex.Message);
            AbortOreo("probe");
        }
    }

    private async Task ExpireOreo(Proposal p, CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
            _dispatcher.Post(() => { if (_proposal == p) AbortOreo("timeout"); });
        }
        catch (OperationCanceledException) { }
    }

    private async Task CheckOreo(Proposal p, string folder, CancellationToken token)
    {
        try
        {
            string result = await Task.Run(() => OreoCheck.Probe(folder, token), token).ConfigureAwait(false);
            _dispatcher.Post(() =>
            {
                if (_proposal != p) return;
                p.Local = result;
                if (IsHost) TryCommitOreo(p);
                else Wire($"O2ACK {p.Token} {result}");
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Logger.Log("Oreo preflight: " + ex.Message);
            _dispatcher.Post(() => { if (_proposal == p) AbortOreo("probe"); });
        }
    }

    private void TryCommitOreo(Proposal p)
    {
        if (p.Local == null || _proposal != p) return;
        foreach (var reply in p.Replies)
        {
            int index = OreoCheck.Difference(p.Local, reply.Value);
            if (index < 0) continue;
            Status($"玩家 {reply.Key} 未通过开局校验。");
            AbortOreo(index.ToString());
            return;
        }
        if (p.Replies.Count == p.Members.Count - 1) CommitOreo(p);
    }

    private void CommitOreo(Proposal p)
    {
        if (!p.Members.SetEquals(_players.Keys) || !IsJoined || SelectedMap == null)
        {
            AbortOreo("roster");
            return;
        }
        _running = p.Token;
        ClearProposal();
        try
        {
            if (IsHost)
            {
                _userData.AddRecentPlayers(_players.Keys, RoomName);
                Wire("START " + p.Payload);
            }
            Logger.Log($"Oreo Fix2 result=agreed tag={p.Token}");
            GameStartRequested?.Invoke();
        }
        catch (Exception ex)
        {
            Logger.Log("Oreo launch: " + ex.Message);
            CancelOreo?.Invoke();
            FinishOreo();
            Status("开局失败，请返回房间重新准备。");
        }
    }

    private void HandleOreoReply(string command, string sender, string args)
    {
        if (_proposal is not { } p || !p.Members.Contains(sender) ||
            string.Equals(sender, ProgramConstants.PLAYERNAME, StringComparison.OrdinalIgnoreCase)) return;
        var fields = args.Split(' ', 2);
        if (fields.Length != 2 || fields[0] != p.Token) return;
        if (!IsHost)
        {
            if (sender == HostName && command == "O2STOP")
            {
                string reason = fields[1];
                if (reason is not ("busy" or "roster" or "timeout" or "probe") &&
                    !(reason.Length == 1 && char.IsAsciiDigit(reason[0]))) reason = "cancel";
                AbortOreo(reason, false);
            }
            return;
        }
        if (command == "O2NO") { AbortOreo(fields[1] is "busy" or "roster" ? fields[1] : "probe"); return; }
        if (command != "O2ACK" || !OreoCheck.Valid(fields[1])) return;
        if (p.Replies.TryAdd(sender, fields[1])) TryCommitOreo(p);
    }

    private void HandleOreoPrepare(string sender, string args)
    {
        if (IsHost || sender != HostName || !IsJoined || !OreoTunnel.IsOreo(LocalGame?.InternalName)) return;
        string tag = OreoCheck.Digest(args);
        if (tag == _lastClosed || tag == _proposal?.Token || tag == _running) return;
        if (OreoBusy)
        {
            Wire($"O2NO {tag} busy");
            Status("已忽略另一局开局请求，当前对局编号保持不变。");
            return;
        }
        var parts = args.Split(';');
        if (!int.TryParse(parts[0], out int id) ||
            !OreoTunnel.TryReadStart(parts, _players.Keys, out var address, out var port, out var ids) ||
            !_tunnelHandler.Tunnels.Any(t => t.Address == address && t.Port == port))
        {
            Wire($"O2NO {tag} roster");
            Status(Failure("roster"));
            return;
        }
        foreach (var pair in ids) _players[pair.Key].Port = pair.Value;
        TunnelAddress = address;
        TunnelPort = port;
        UniqueGameId = id;
        BeginOreo(args);
    }

    private void HandleOreoCommit(string args)
    {
        if (_running != null || OreoCheck.Digest(args) == _lastClosed) return;
        if (_proposal is { Local: not null } p && p.Payload == args) CommitOreo(p);
        else if (_proposal == null)
            Status("房主未完成 V2-Fix2 校验，请确认双方已更新，再重新准备。");
    }
}
