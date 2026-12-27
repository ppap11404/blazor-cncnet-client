namespace Oreo.Online;

// Read only the flat UTF-8 file produced by PrepareAsync. No includes or user settings.
internal sealed class SpawnFile
{
    private readonly Dictionary<string, Dictionary<string, string>> sections = new(StringComparer.OrdinalIgnoreCase);

    internal SpawnFile(string path)
    {
        Dictionary<string, string>? current = null;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                string name = line[1..^1].Trim();
                if (!sections.TryGetValue(name, out current))
                    sections[name] = current = new(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            int at = line.IndexOf('=');
            if (at > 0 && current != null) current[line[..at].Trim()] = line[(at+1)..].Trim();
        }
    }

    public string Value(string section, string key) =>
        sections.TryGetValue(section, out var values) ? values.GetValueOrDefault(key, "") : "";

    public IEnumerable<string> Keys(string section) =>
        sections.TryGetValue(section, out var values) ? values.Keys : [];
}
