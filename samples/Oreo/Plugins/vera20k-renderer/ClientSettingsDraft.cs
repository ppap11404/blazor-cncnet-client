using System.Globalization;
using CnCNetClient.Contracts;
using CnCNetClient.Core;
using CnCNetClient.Core.I18N;

namespace Vera20k.Renderer;

internal sealed class ClientSettingsDraft(RendererProfile profile, IClientConfiguration configuration)
{
    internal const string Auto = "auto";
    internal static readonly string[] Resolutions =
        [Auto, "800x600", "1024x768", "1280x720", "1366x768", "1600x900", "1920x1080", "1920x1200", "2560x1440", "2560x1600", "3440x1440", "3840x2160"];

    private static readonly (string Section, string Key, string Default)[] GameSettings =
    [
        ("VERA", "GraphicsAPI", RendererProfile.Vulkan), ("VERA", "GameResolution", Auto),
        ("VERA", "FullScreen", "no"), ("VERA", "VSync", "yes"),
        ("VERA", "PerformanceStats", "no"), ("VERA", "MouseWheelZoom", "no"),
        ("VERA", "Language", "zh-CN"), ("Options", "Difficulty", "1"),
        ("VERA", "HouseColorStrength", "1"), ("VERA", "BuildingProductionQueue", "no"),
    ];

    private Dictionary<string, string>? _saved;
    private Dictionary<string, string> _values = [];

    internal bool Enabled => IsVeraGame(configuration);
    internal bool Ready => _saved is not null;
    internal bool GameMusic { get; set; }
    internal int GameSpeed { get; set; }
    internal string Resolution => _values["GameResolution"];
    internal string? Error { get; private set; }

    internal static bool IsVeraGame(IClientConfiguration configuration) =>
        string.Equals(Path.GetFileName(configuration.GetGameExecutableName()), "vera20k.exe", StringComparison.OrdinalIgnoreCase);

    internal static bool Chinese => (UIStrings.Culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "zh";
    internal static string Text(string chinese, string english) => Chinese ? chinese : english;

    internal void Open()
    {
        if (!Enabled || Ready || Error is not null)
            return;

        try
        {
            _values = profile.ReadSettings(GameSettings);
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
    internal void Set(string key, string value) => _values[key] = value;
    internal bool Flag(string key) => _values[key].Trim().ToLowerInvariant() is "yes" or "true" or "1" or "on";
    internal void SetFlag(string key, bool value) => Set(key, value ? "yes" : "no");

    internal void Save()
    {
        if (_saved is not { } saved)
            return;

        var ini = UserINISettings.Instance;
        var updates = GameSettings.Where(setting => saved[setting.Key] != _values[setting.Key])
            .Select(setting => (setting.Section, setting.Key, Value: _values[setting.Key])).ToList();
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
        ini.GameSpeed.Value = GameSpeed;
        if (ParseResolution(Resolution, out var width, out var height))
        {
            ini.IngameScreenWidth.Value = width;
            ini.IngameScreenHeight.Value = height;
        }
        _saved = new(_values);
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
