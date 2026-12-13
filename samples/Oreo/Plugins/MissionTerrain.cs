using System;
using System.IO;
using System.Collections.Generic;
using CnCNetClient.Contracts;
using CnCNetClient.Plugin.Abstractions;

namespace Oreo;

public abstract class MissionTerrain(string mod, string sample, string rules, string mission) : GameLauncherBase
{
    private static bool Is(string a, string b) => string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    private static bool Yes(string value) => Is(value,"yes") || Is(value,"true") || value=="1";
    public override void OnBeforeStart(GameLaunchOptions options)
    {
        if (!Is(Path.GetFileName(options.GameExecutableName),"Oreo.exe")) return;
        var args=options.ExtraCommandLineParameters ?? "";
        if (args.Contains("--mod",StringComparison.OrdinalIgnoreCase) ||
            args.Contains("--no-mod",StringComparison.OrdinalIgnoreCase)) return;
        var root=options.WorkingDirectory;
        var path=Path.Combine(root,"spawn.ini");
        var folder=Path.Combine(root,"Mods",mod);
        if (!File.Exists(path) || !File.Exists(Path.Combine(folder,sample)) ||
            !File.Exists(Path.Combine(folder,rules))) return;
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool settings=false;
        foreach (var line in File.ReadLines(path))
        {
            var s=line.Trim();
            if (s.StartsWith("[")) { settings=Is(s,"[Settings]"); continue; }
            int sep=s.IndexOf('=');
            if (settings && sep>0) entries[s[..sep].Trim()]=s[(sep+1)..].Trim().Trim('"').Replace('\\','/');
        }
        string Get(string k) => entries.TryGetValue(k,out var v) ? v : "";
        bool use=Yes(Get("LoadSaveGame"))
            ? Is(Path.GetFileName(Get("SaveGameName")),mission + ".sav")
            : Yes(Get("IsSinglePlayer")) && Is(Get("Scenario"),"Maps/CustomMissions/" + mission + ".map");
        if (use) options.ExtraCommandLineParameters=(args+" --mod " + mod).Trim();
    }
}
