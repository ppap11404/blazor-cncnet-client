using System.Text;
using System.Text.RegularExpressions;
using CnCNetClient.Core;
using CnCNetClient.Tools;

namespace Vera20k.Renderer;

internal sealed class RendererProfile(string pluginDirectory)
{
    internal const string Vulkan = "vulkan";
    internal const string DirectX12 = "dx12";
    internal string TranslationPath => Path.Combine(pluginDirectory, "settings.zh-CN.ini");

    private static readonly Regex Section = new(@"^(?:\xEF\xBB\xBF)?[ \t]*\[([^\]\r\n]+)\][^\r\n]*(?:\r?\n|$)", RegexOptions.Multiline);
    internal static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "dx12" or "d3d12" or "directx12" or "directx 12" => DirectX12,
        _ => Vulkan
    };

    internal Dictionary<string, string> ReadSettings(IEnumerable<(string Section, string Key, string Default)> settings)
    {
        string profile = ReadProfile(GetPath());
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (section, key, fallback) in settings)
        {
            var (_, contents) = FindSection(profile, section);
            var match = KeyPattern(key).Match(contents);
            values[key] = match.Success ? Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(match.Groups[2].Value)) : fallback;
        }
        return values;
    }

    internal void SaveSettings(IEnumerable<(string Section, string Key, string Value)> settings)
    {
        string path = GetPath();
        string profile = ReadProfile(path);
        string newline = profile.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string updated = profile;
        foreach (var (section, key, value) in settings)
            updated = SetValue(updated, newline, section, key, Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(value)));

        if (updated == profile)
            return;

        // Stage beside the profile so replacement is atomic. Preserve all other bytes in the file.
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        bool existed = File.Exists(path);
        string staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(staged, Encoding.Latin1.GetBytes(updated));
            if (existed)
                File.Replace(staged, path, null);
            else
                File.Move(staged, path);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    private static string SetValue(string profile, string newline, string sectionName, string key, string value)
    {
        var (start, section) = FindSection(profile, sectionName);
        string setting = key + "=" + value + newline;
        if (start < 0)
        {
            var separator = profile.Length > 0 && !profile.EndsWith('\n') ? newline : "";
            return profile + separator + "[" + sectionName + "]" + newline + setting;
        }

        var pattern = KeyPattern(key);
        string changed = pattern.IsMatch(section)
            ? pattern.Replace(section, match => match.Groups[1].Value + value + match.Groups[3].Value, 1)
            : setting + section;
        string prefix = profile[..start];
        string updated = prefix + (prefix.EndsWith('\n') ? "" : newline) + changed + profile[(start + section.Length)..];
        return updated.EndsWith('\n') ? updated : updated + newline;
    }

    private static Regex KeyPattern(string key) => new(
        @"^([ \t]*" + Regex.Escape(key) + @"[ \t]*=[ \t]*)([^;\r\n]*?)([ \t]*(?:;[^\r\n]*)?)(?=\r?$)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal string GetPath()
    {
        var descriptor = new IniFile(Path.Combine(pluginDirectory, "plugin.ini"), applyBaseIni: false);
        string configured = descriptor.GetStringValue("Renderer", "ProfilePath", "").Trim();
        return configured.Length == 0
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VERA20k", "VERA.INI")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(configured), ProgramConstants.GamePath);
    }

    // The INI syntax is ASCII. A byte-for-character read keeps comments and localized values intact.
    private static string ReadProfile(string path)
    {
        try { return Encoding.Latin1.GetString(File.ReadAllBytes(path)); }
        catch (FileNotFoundException) { return ""; }
        catch (DirectoryNotFoundException) { return ""; }
    }

    private static (int Start, string Contents) FindSection(string profile, string section)
    {
        Match header = Section.Match(profile);
        while (header.Success)
        {
            Match next = header.NextMatch();
            if (string.Equals(header.Groups[1].Value.Trim(), section, StringComparison.OrdinalIgnoreCase))
            {
                int start = header.Index + header.Length;
                return (start, profile[start..(next.Success ? next.Index : profile.Length)]);
            }
            header = next;
        }
        return (-1, "");
    }
}
