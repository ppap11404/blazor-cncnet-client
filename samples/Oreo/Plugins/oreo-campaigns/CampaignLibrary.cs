using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Forms;

namespace Oreo.Campaigns;

internal sealed record PendingBook(string TempName, CampaignInfo Info, Book? Replaces);
internal sealed record Cover(string? Png);

internal sealed class CampaignLibrary(string game, bool enabled)
{
    private readonly PlayerChannel player = new(game);
    private readonly string folder = Path.Combine(game, "Campaigns");
    private readonly string saves = Path.Combine(game, "UserData", "Campaigns");
    internal bool Enabled { get; } = enabled;
    internal List<Book> Books { get; } = [];
    internal List<string> Issues { get; } = [];
    internal bool Classic { get; set; }
    internal bool Playing { get; private set; }
    private const string Staging = "installing-";
    private const long MaxPackage = 2L << 30;

    private static void EnsureDirectory(string path)
    {
        if ((Directory.CreateDirectory(path).Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("战役目录不能是链接。");
    }

    private void EnsureLibrary()
    {
        EnsureDirectory(folder);
        EnsureDirectory(Path.Combine(game, "UserData"));
        EnsureDirectory(saves);
    }

    private static void Regular(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("需要普通文件。");
    }

    internal string? Preferred()
    {
        try
        {
            string path = Path.Combine(saves, "last-campaign.txt");
            if (File.Exists(path) && new FileInfo(path).Length <= 256)
            {
                Regular(path);
                return File.ReadAllText(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private void Remember(Book book)
    {
        string target = Path.Combine(saves, "last-campaign.txt");
        string temp = Path.Combine(saves, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            if (Preferred() == book.File) return;
            File.WriteAllText(temp, book.File);
            File.Move(temp, target, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { TryDelete(temp); }
    }

    internal async Task Refresh(CancellationToken token)
    {
        EnsureLibrary();
        Books.Clear();
        Issues.Clear();
        // Only installed packages, never workshop drafts, lobby maps or mod packs.
        foreach (string path in Directory.EnumerateFiles(folder, "*.oreopak").Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(path);
            if (name.StartsWith(Staging, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                Regular(path);
                var info = await player.Ask<CampaignInfo>(name, new { op = "inspect" }, cancel: token);
                if (info.Mode != "solo" || info.Protocol != 1) throw new IOException("战役需要其他版本的运行程序。");
                if (Books.Any(b => b.Info.Id == info.Id && b.Info.Season == info.Season))
                    throw new IOException("相同的战役及存档版本已在库中，请通过导入更新。");
                Books.Add(new(name, info));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Issues.Add($"{name} · {ex.Message}");
            }
        }
        Books.Sort((a, b) => Priority(a).CompareTo(Priority(b)));
    }

    private static (int, string) Priority(Book b) =>
        (b.Info.Id == "polar-echo-chronicle" ? 0 : 1, b.Info.Title);

    internal async Task<OpenReply> Open(Book book, string? slot, CancellationToken token)
    {
        var request = new Dictionary<string,string> { ["op"] = "open", ["package"] = book.Info.Package };
        if (slot != null) request["slot"] = slot;
        var response = await player.Ask<OpenReply>(book.File, request, cancel: token);
        Remember(book);
        return response;
    }

    internal async Task<string?> Artwork(Book book, CancellationToken token)
    {
        var result = await player.Ask<Cover>(book.File, new { op = "cover", package = book.Info.Package }, cancel: token);
        return string.IsNullOrEmpty(result.Png) ? null : "data:image/png;base64," + result.Png;
    }

    private static Dictionary<string,string> Command(Book book, State state, string op)
    {
        if (state.ProjectRevision != book.Info.Package) throw new IOException("安装包已变动，请重新打开战役。");
        return new() { ["op"] = op, ["package"] = book.Info.Package, ["version"] = state.Version, ["slot"] = state.Slot };
    }

    internal Task<OpenReply> Change(Book book, State state, string action, string? id, CancellationToken token)
    {
        var request = Command(book, state, action is "archive" or "restore" ? action : "change");
        if (request["op"] == "change") request["action"] = action;
        if (id is not null) request["id"] = id;
        return player.Ask<OpenReply>(book.File, request, cancel: token);
    }

    internal async Task<State> Play(Book book, State state, Func<Task> onStarted)
    {
        if (Playing) throw new IOException("请先结束当前对局。");
        Playing = true;
        try
        {
            return await player.Ask<State>(book.File, Command(book, state, "start"), onStarted, timeoutSeconds: 120);
        }
        finally { Playing = false; }
    }

    internal async Task<PendingBook> Stage(IBrowserFile file, CancellationToken token)
    {
        if (file.Size is <= 0 or > MaxPackage || !file.Name.EndsWith(".oreopak", StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择不超过 2 GiB 的 .oreopak 战役包。");
        EnsureLibrary();
        string tempName = Staging + Guid.NewGuid().ToString("N") + ".oreopak";
        string path = Path.Combine(folder, tempName);
        try
        {
            await using (var input = file.OpenReadStream(MaxPackage, token))
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                await input.CopyToAsync(output, token);
                if (output.Length != file.Size) throw new IOException("战役包传输不完整。");
            }
            var info = await player.Ask<CampaignInfo>(tempName, new { op = "verify" }, cancel: token, timeoutSeconds: 180);
            if (info.Mode != "solo" || info.Protocol != 1) throw new IOException("当前仅支持单人剧情战役。");
            if (Books.Any(b => b.Info.Package == info.Package)) throw new IOException("这个版本已经安装，无需重复导入。");
            var previous = Books.FirstOrDefault(b => b.Info.Id == info.Id && b.Info.Season == info.Season);
            return new(tempName, info, previous);
        }
        catch { TryDelete(path); throw; }
    }

    internal async Task<string> Install(PendingBook pending, CancellationToken token)
    {
        EnsureLibrary();
        string from = Path.Combine(folder, pending.TempName);
        string stable = $"flow-{pending.Info.Id}-v{pending.Info.Season}.oreopak";
        string file = pending.Replaces?.File ?? stable;
        string target = Path.Combine(folder, file);
        Regular(from);
        // Confirmation may stay open while another client changes a slot.
        // Use the player's lock order, then validate the latest state under
        // both leases and keep the leases through the atomic replacement.
        using var playing = Acquire(Path.Combine(saves, "playing.lock"));
        string home = Path.Combine(saves, $"flow-{pending.Info.Id}-v{pending.Info.Season}");
        EnsureDirectory(home);
        using var writing = Acquire(Path.Combine(home, "write.lock"));
        var verified = await player.Ask<CampaignInfo>(pending.TempName, new { op = "verify" },
            cancel: token, timeoutSeconds: 180);
        if (verified.Package != pending.Info.Package || verified.Id != pending.Info.Id ||
            verified.Season != pending.Info.Season || verified.Mode != "solo" || verified.Protocol != 1)
            throw new IOException("确认期间战役包已变动，请重新导入。");
        await CheckDigest(from, pending.Info.Package, token);
        if (pending.Replaces is { } old)
        {
            Regular(target);
            await CheckDigest(target, old.Info.Package, token);
            string backup = Path.Combine(saves, "Packages");
            EnsureDirectory(backup);
            string copy = Path.Combine(backup, $"{old.Info.Package}-{Guid.NewGuid():N}.oreopak");
            // A workshop export may have been installed manually under its
            // content hash. The player treats that name as a checksum. Under
            // both leases move the verified old package to a neutral name
            // before replacement. No operation overwrites a name collision.
            if (Path.GetFileNameWithoutExtension(file).Equals(old.Info.Package, StringComparison.OrdinalIgnoreCase))
            {
                string neutral = Path.Combine(folder, stable);
                File.Move(target, neutral);
                try { File.Replace(from, neutral, copy); }
                catch
                {
                    // Restore the name only if the unchanged original is
                    // still present. Never give a new edition the old hash.
                    if (File.Exists(neutral) && !File.Exists(target))
                    {
                        await CheckDigest(neutral, old.Info.Package, CancellationToken.None);
                        File.Move(neutral, target);
                    }
                    throw;
                }
                file = stable;
            }
            else File.Replace(from, target, copy);
        }
        else File.Move(from, target);
        return file;
    }

    private static FileStream Acquire(string path)
    {
        if (File.Exists(path)) Regular(path);
        var lease = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try
        {
            if (!OperatingSystem.IsMacOS()) lease.Lock(0, 1);
            return lease;
        }
        catch (IOException e)
        {
            lease.Dispose();
            throw new IOException("其他窗口正在玩战役、保存进度或安装，请稍后再试。", e);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private static async Task CheckDigest(string path, string expected, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        var digest = await SHA256.HashDataAsync(stream, token);
        if (!Convert.ToHexString(digest).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new IOException("安装前文件已变动，未覆盖原战役。");
    }

    internal void Discard(PendingBook pending) => TryDelete(Path.Combine(folder, pending.TempName));
    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
    }
}
