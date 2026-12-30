using BlazorCncnetClient.Infrastructure;
using System.Globalization;
using CnCNetClient.Contracts;
using CnCNetClient.Core;
using CnCNetClient.Core.I18N;

namespace Vera20k.Renderer;

internal sealed class ClientSettingsDraft(RendererProfile profile, IClientConfiguration configuration) : ISettingsPageExtension
{
    internal const string Auto = "auto";
    internal static readonly string[] FrameLimits = ["60", "90", "120", "144", "165", "240", "0"];
    internal static readonly string[] VoxelModes = [Auto, "native", "surface", "mesh"];
    internal static readonly string[] QualityLevels = [Auto, "off", "balanced", "full"];
    internal string WindowMode
    {
        get => !Flag("FullScreen") ? "window" : Flag("ExclusiveFullscreen") ? "exclusive" : "borderless";
        set
        {
            SetFlag("FullScreen", value is "borderless" or "exclusive");
            SetFlag("ExclusiveFullscreen", value == "exclusive");
        }
    }
    internal string FrameLimit
    {
        get => Get("FrameLimit");
        set => Set("FrameLimit", FrameLimits.Contains(value) ? value : "0");
    }
    internal static readonly string[] Resolutions =
        [Auto, "800x600", "1024x768", "1280x720", "1366x768", "1600x900", "1920x1080", "1920x1200", "2560x1440", "2560x1600", "3440x1440", "3840x2160"];

    private static readonly (string Section, string Key, string Default)[] GameSettings =
    [
        ("VERA", "GraphicsAPI", RendererProfile.Vulkan), ("VERA", "GameResolution", Auto),
        ("VERA", "FrameLimit", "0"),
        ("VERA", "FullScreen", "no"), ("VERA", "VSync", "yes"),
        ("VERA", "PerformanceStats", "no"), ("VERA", "MouseWheelZoom", "no"),
        ("VERA", "Language", "zh-CN"), ("Options", "Difficulty", "1"),
        ("VERA", "HouseColorStrength", "1"), ("VERA", "BuildingProductionQueue", "no"),
    ];

    private static readonly (string Section, string Key, string Default)[] OreoSettings =
    [
        ("VERA", "ExclusiveFullscreen", "no"), ("VERA", "Antialiasing", "0"),
        ("VERA", "OreoVxl", Auto), ("VERA", "OreoWater", Auto),
        ("VERA", "OreoLighting", Auto), ("VERA", "OreoEffects", Auto),
        ("VERA", "OreoDx12Capture", "no"), ("VERA", "HdArt", "no"),
        ("Audio", "InGameMusic", "yes"),
    ];

    private IEnumerable<(string Section, string Key, string Default)> Settings =>
        IsOreo ? GameSettings.Concat(OreoSettings) : GameSettings;

    // The client reads these from RA2MD.ini, while Oreo reads its own live profile.
    private static readonly (string Section, string Key, string Default)[] OreoRanges =
    [
        ("Audio", "SoundVolume", ""), ("Audio", "VoiceVolume", ""),
        ("Audio", "ScoreVolume", ""), ("Options", "ScrollRate", ""),
    ];

    public bool ShowSection(string section, bool available) => !Enabled || section switch
    {
        "components" => IsOreo && available,
        "update" => !IsOreo || available,
        _ => true,
    };

    public void Load(IDictionary<string, object> initialValues)
    {
        Open();
        if (!Ready) return;
        if (Chinese && File.Exists(profile.TranslationPath))
            Translation.Instance.AppendValuesFromIniFile(profile.TranslationPath);
        if (!IsOreo) return;
        foreach (var (_, key, _) in OreoRanges)
        {
            if (key == "ScrollRate")
            {
                if (int.TryParse(Get(key), out int rate))
                    initialValues["scrollRate"] = Math.Clamp(rate, 1, 8);
            }
            else if (double.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double volume)
                     && double.IsFinite(volume))
                initialValues[char.ToLowerInvariant(key[0]) + key[1..]] = Math.Clamp(volume, 0, 1);
        }
    }

    private Dictionary<string, string>? _saved;
    private Dictionary<string, string> _values = [];

    internal bool Enabled => IsVeraGame(configuration);
    internal bool Ready => _saved is not null;
    internal bool GameMusic { get; set; }
    internal int GameSpeed { get; set; }
    internal string Resolution => _values["GameResolution"];
    internal string? Error { get; private set; }

    internal bool IsOreo => IsOreoGame(configuration);

    private static bool IsOreoGame(IClientConfiguration configuration) =>
        string.Equals(configuration.LocalGame, "OREO", StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetFileName(configuration.GetGameExecutableName()), "Oreo.exe", StringComparison.OrdinalIgnoreCase);

    internal static bool IsVeraGame(IClientConfiguration configuration) =>
        IsOreoGame(configuration) ||
        string.Equals(Path.GetFileName(configuration.GetGameExecutableName()), "vera20k.exe", StringComparison.OrdinalIgnoreCase);

    internal static bool Chinese => (UIStrings.Culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "zh";
    internal static string Text(string chinese, string english) => Chinese ? chinese : english;

    internal void Open()
    {
        if (!Enabled || Ready || Error is not null)
            return;

        try
        {
            _values = profile.ReadSettings(IsOreo ? Settings.Concat(OreoRanges) : Settings);
            if (IsOreo)
            {
                foreach (string key in new[] { "ExclusiveFullscreen", "OreoDx12Capture", "HdArt", "InGameMusic" })
                    SetFlag(key, Flag(key));
                if (Get("Antialiasing") is not ("0" or "1" or "2")) Set("Antialiasing", "0");
                foreach (string key in new[] { "OreoVxl", "OreoWater", "OreoLighting", "OreoEffects" })
                {
                    var allowed = key == "OreoVxl" ? VoxelModes : QualityLevels;
                    var selected = Get(key).Trim().ToLowerInvariant();
                    Set(key, allowed.Contains(selected) ? selected : Auto);
                }
            }
            FrameLimit = Get("FrameLimit");
            _values["GraphicsAPI"] = RendererProfile.Normalize(_values["GraphicsAPI"]);
            _values["GameResolution"] = ParseResolution(_values["GameResolution"], out var w, out var h) ? $"{w}x{h}" : Auto;
            foreach (string key in new[] { "FullScreen", "VSync", "PerformanceStats", "MouseWheelZoom", "BuildingProductionQueue" })
                SetFlag(key, Flag(key));
            _values["Difficulty"] = ParseRange(_values["Difficulty"], 0, 2, 1);
            _values["HouseColorStrength"] = ParseRange(_values["HouseColorStrength"], 1, 10, 1);
            _saved = new(_values);
            var ini = UserINISettings.Instance;
            GameMusic = !ini.StopMusicOnMenu.Value;
            GameSpeed = Math.Clamp(ini.GameSpeed.Value, 1, 5);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Error = Text("无法读取 VERA.INI，请检查插件的 ProfilePath。", "Could not read VERA.INI. Check the plugin's ProfilePath.");
        }
    }

    internal string Get(string key) => _values[key];
    internal event Action? PendingChanged;
    internal bool Pending => IsOreo && _saved is { } saved && _values.Any(pair => saved[pair.Key] != pair.Value);
    internal void Set(string key, string value)
    {
        bool before = Pending;
        _values[key] = value;
        if (before != Pending) PendingChanged?.Invoke();
    }
    internal bool Flag(string key) => _values[key].Trim().ToLowerInvariant() is "yes" or "true" or "1" or "on";
    internal void SetFlag(string key, bool value) => Set(key, value ? "yes" : "no");

    public void Save(IReadOnlyDictionary<string, object> changes)
    {
        if (_saved is not { } saved)
            return;

        var ini = UserINISettings.Instance;
        var updates = Settings.Where(setting => saved[setting.Key] != _values[setting.Key])
            .Select(setting => (setting.Section, setting.Key, Value: _values[setting.Key])).ToList();
        if (IsOreo)
        {
            foreach (var (section, key, _) in OreoRanges)
                if (changes.TryGetValue(char.ToLowerInvariant(key[0]) + key[1..], out var value))
                    updates.Add((section, key, Convert.ToString(value, CultureInfo.InvariantCulture)!));
        }
        // This is the engine's client-owned resolution key. An Auto selection must also clear an old override.
        if (updates.All(update => update.Key != "GameResolution"))
            updates.Add(("VERA", "GameResolution", Resolution));

        if (ini.GameSettingsIni.FileName is { } gameIni &&
            string.Equals(Path.GetFullPath(gameIni), profile.GetPath(), StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (section, key, value) in updates)
                ini.GameSettingsIni.SetStringValue(section, key, value);
        }
        else
        {
            profile.SaveSettings(updates);
        }

        ini.StopMusicOnMenu.Value = !GameMusic;
        if (GameSpeed != Math.Clamp(ini.GameSpeed.Value, 1, 5))
            ini.GameSpeed.Value = GameSpeed;
        if (ParseResolution(Resolution, out var width, out var height))
        {
            ini.IngameScreenWidth.Value = width;
            ini.IngameScreenHeight.Value = height;
        }
        bool pending = Pending;
        _saved = new(_values);
        if (pending) PendingChanged?.Invoke();
    }

    internal void Close()
    {
        _saved = null;
        _values.Clear();
        Error = null;
    }

    private static string ParseRange(string value, int min, int max, int fallback) =>
        (int.TryParse(value, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, min, max) : fallback)
            .ToString(CultureInfo.InvariantCulture);

    private static bool ParseResolution(string value, out int width, out int height)
    {
        width = height = 0;
        var parts = value.Split('x');
        return parts.Length == 2 && int.TryParse(parts[0], out width) && int.TryParse(parts[1], out height) &&
            width is >= 640 and <= 7680 && height is >= 480 and <= 4320;
    }
}
