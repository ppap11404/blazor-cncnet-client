using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Oreo.Campaigns;

// The executable and working directory belong to the installation. A book is
// never a command line or executable. No shell or listener is involved.
internal sealed class PlayerChannel(string directory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal async Task<T> Ask<T>(string name, object request, Func<Task>? onStarted = null,
        CancellationToken cancel = default, int timeoutSeconds = 45)
    {
        if (Path.GetFileName(name) != name || !name.EndsWith(".oreopak", StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择本地战役包。");
        string exe = Path.Combine(directory, "OreoPlayer.exe");
        if (!File.Exists(exe)) throw new IOException("游戏目录缺少 OreoPlayer.exe，请修复游戏安装。");
        if (!File.Exists(Path.Combine(directory, "Oreo.exe"))) throw new IOException("游戏目录缺少 Oreo.exe。");
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, StandardInputEncoding = new UTF8Encoding(false),
            RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "--campaign", name }
        };
        // A background preview and a player launch must never share test flags.
        foreach (string key in new[] { "OREO_STUDIO_PROBE", "OREO_STUDIO_VOICE_VOLUME", "OREO_STORY_LAB",
            "VERA20K_SPAWN_LEAVE_AT_FRAME", "OREO_STUDIO_CAMPAIGN", "OREO_STUDIO_PREVIEW" })
            start.Environment.Remove(key);
        cancel.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var token = deadline.Token;
        using var process = Process.Start(start) ?? throw new IOException("无法启动 OreoPlayer。");
        try
        {
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request, Json).AsMemory(), token);
            process.StandardInput.Close();
            var reply = await Read(process, token);
            if (onStarted is not null && reply.TryGetProperty("running", out var running) && running.ValueKind == JsonValueKind.True)
            {
                // The worker retains its match and leases even if this view or
                // the entire client disappears. Never kill an active match.
                deadline.CancelAfter(Timeout.Infinite);
                await onStarted();
                reply = await Read(process, token);
            }
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0) throw new IOException("战役程序异常退出，请刷新进度。");
            return reply.Deserialize<T>(Json) ?? throw new IOException("战役没有返回有效数据。");
        }
        catch (OperationCanceledException)
        {
            if (onStarted is null && !process.HasExited)
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
            }
            if (cancel.IsCancellationRequested) throw;
            throw new IOException("战役程序响应超时。请刷新进度再重试。");
        }
    }

    private static async Task<JsonElement> Read(Process p, CancellationToken token)
    {
        string? text = await p.StandardOutput.ReadLineAsync(token);
        if (string.IsNullOrWhiteSpace(text) || text.Length > 9_000_000)
            throw new IOException("战役程序未正常返回。请检查程序与战役包版本。");
        using var document = JsonDocument.Parse(text);
        var result = document.RootElement;
        if (result.TryGetProperty("error", out var error)) throw new IOException(Explain(error.GetString()));
        return result.Clone();
    }

    internal static string Explain(string? error) => error switch
    {
        null or "" => "无法读取战役数据。",
        string s when s.Contains("incompatible Oreo record") => "旧版战役数据与当前游戏不兼容，需要作者重新构建。",
        string s when s.Contains("incompatible progress") => "当前进度与这个版本不兼容。已有的战役和进度均已保留。",
        string s when s.Contains("invalid campaign progress") => "进度文件损坏，已保留原文件。可切换其他档位继续。",
        string s when s.Contains("conflict:") => "文件或进度已发生变化，请刷新后重试。",
        string s when s.Contains("unknown campaign version") => "无法识别的战役包格式。",
        string s when s.Contains("checksum") || s.Contains("digest") => "战役包校验失败，请重新获取完整文件。",
        string s when s.Contains("failed to fill whole buffer") || s.Contains("truncated") => "文件不完整，请重新获取战役包。",
        string s when s.Contains("invalid campaign") || s.Contains("not a campaign") => "无法识别战役包，请确认文件由 Oreo 工坊生成。",
        string s when s.Contains("正在运行") || s.Contains("WouldBlock") => "战役正在运行，请在对局结束后重试。",
        string s when s.Contains("stage locked") => "尚未满足本章的解锁条件。",
        string s => s
    };
}
