using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CnCNetClient.Contracts;

namespace Oreo.Online;

// Values are in the same order on all clients. Only short digests, never paths or INI
// contents, travel through the room. Port numbers and the local seat differ by design.
internal static class OreoCheck
{
    internal static readonly string[] Labels = [
        "Oreo.exe 游戏版本", "本局地图", "地形变形 TerrainDeformation",
        "超级武器上限 SuperweaponLimit", "WasmBudget", "Ares / RA2Mode",
        "游戏模式及房间选项", "玩家、出生点或队伍", "游戏规则或模组"
    ];

    internal static string Digest(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..20];

    internal static bool Valid(string value) =>
        value.Length == Labels.Length * 20 && value.All(char.IsAsciiHexDigit);

    internal static int Difference(string left, string right)
    {
        if (!Valid(left) || !Valid(right)) throw new InvalidDataException("开局校验版本不一致。");
        for (int i = 0; i < Labels.Length; ++i)
            if (!left.AsSpan(i * 20, 20).SequenceEqual(right.AsSpan(i * 20, 20))) return i;
        return -1;
    }

    internal static string Read(string json, string path)
    {
        using var doc = JsonDocument.Parse(json);
        var data = doc.RootElement;
        var ini = new SpawnFile(path);
        string Value(string section, string key) => ini.Value(section, key);
        int Number(string section, string key, int fallback = -1) => int.TryParse(Value(section, key), out int n) ? n : fallback;
        int mode = Number("Settings", "GameMode", 1);
        var row = data.GetProperty("game_modes").EnumerateArray().First(x => x.GetProperty("id").GetInt32() == mode);
        var settings = row.GetProperty("rules_parts").GetProperty("settings").GetProperty("ini").GetProperty("VERA");
        string Option(string key) => settings.GetProperty(key).GetString()!;
        int humans = Number("Settings", "PlayerCount");
        int total = humans + Number("Settings", "AIPlayers", 0);
        if (humans is < 2 or > 8 || total < humans || total > 8) throw new InvalidDataException("玩家数量异常。");
        string Section(int seat) => seat == 0 ? "Settings" : $"Other{seat}";
        int[] indexes = Enumerable.Range(0, total)
            .Select(i => i < humans ? Number(Section(i), "SourceIndex") : i).ToArray();
        if (!indexes.Order().SequenceEqual(Enumerable.Range(0, total)) || indexes.Take(humans).Any(i => i >= humans))
            throw new InvalidDataException("玩家序号异常。");
        var roster = new string[total];
        for (int i = 0; i < total; ++i)
        {
            string player = Section(i), multi = $"Multi{i+1}";
            var allies = new List<int>();
            string section = multi + "_Alliances";
            foreach (var key in ini.Keys(section))
            {
                int ally = Number(section, key);
                if (ally >= 0 && ally < total) allies.Add(indexes[ally]);
            }
            string[] fields = i < humans
                ? [Value(player, "Name"), Value(player, "Side"), Value(player, "Color"), Value(player, "IsSpectator")]
                : [Value("HouseCountries", multi), Value("HouseColors", multi), Value("HouseHandicaps", multi)];
            roster[indexes[i]] = JsonSerializer.Serialize(new { fields, start = Value("SpawnLocations", multi), allies = allies.Order() });
        }
        string[] keys = ["GameID","Seed","GameMode","GameSpeed","ShortGame","Superweapons",
            "Crates","MCVRedeploy","BuildOffAlly","Credits","UnitCount","TechLevel","Bases",
            "BridgeDestroy","FogOfWar","MultiEngineer","HarvesterTruce","AlliesAllowed","AutoSurrender"];
        string[] values = [
            data.GetProperty("version").GetString()!,
            data.GetProperty("map").GetProperty("source_sha256").GetString()!,
            Option("TerrainDeformation"), Option("SuperweaponLimit"), Option("WasmBudget"),
            Option("Ares") + "/" + Option("RA2Mode"),
            JsonSerializer.Serialize(keys.Select(k => Value("Settings", k))),
            JsonSerializer.Serialize(roster), row.GetProperty("rules_digest").GetString()!
        ];
        return string.Concat(values.Select(Digest));
    }

    internal static async Task<string> Probe(PreparedSpawn files, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        string folder = files.GameDirectory;
        using var proc = new Process { StartInfo = new ProcessStartInfo {
            FileName = Path.Combine(folder, "Oreo.exe"), WorkingDirectory = folder,
            ArgumentList = { "--probe", "--map", Path.GetRelativePath(folder, files.SpawnMapIni) }, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true } };
        if (!proc.Start()) throw new IOException("无法检查 Oreo 游戏版本。");
        try
        {
            var output = proc.StandardOutput.ReadToEndAsync(cancel);
            var error = proc.StandardError.ReadToEndAsync(cancel);
            await proc.WaitForExitAsync(cancel).ConfigureAwait(false);
            await error.ConfigureAwait(false);
            if (proc.ExitCode != 0) throw new InvalidDataException("Oreo 地图或规则检查失败。");
            return Read(await output.ConfigureAwait(false), files.SpawnIni);
        }
        finally
        {
            if (!proc.HasExited) proc.Kill();
        }
    }
}
