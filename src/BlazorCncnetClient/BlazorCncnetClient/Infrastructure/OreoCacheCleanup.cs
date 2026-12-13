using System.Diagnostics;
using Serilog;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("CnCNetClient.Tests")]
namespace BlazorCncnetClient.Infrastructure;


internal static class OreoCacheCleanup
{
    // Only the dedicated Oreo launcher uses this private TEMP layout.
    public static void Run(string clientDirectory, string? tempPath = null)
    {
        try
        {
            var client = new DirectoryInfo(clientDirectory);
            if (client.Parent is null || !client.Name.Equals("ClientApp", StringComparison.OrdinalIgnoreCase)) return;
            var temp = new DirectoryInfo(Path.Combine(client.Parent.FullName, "RuntimeTemp"));
            if (!temp.Exists || !Path.TrimEndingDirectorySeparator(tempPath ?? Path.GetTempPath()).Equals(temp.FullName,
                StringComparison.OrdinalIgnoreCase) || IsLink(temp)) return;
            var root = new DirectoryInfo(Path.Combine(temp.FullName, "infiniframe"));
            if (!root.Exists || IsLink(root)) return;
            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var dir in root.EnumerateDirectories())
            {
                try
                {
                    if (!int.TryParse(dir.Name, out int pid) || pid <= 0 || pid.ToString() != dir.Name ||
                        pid == Environment.ProcessId || IsLink(dir) || dir.LastWriteTimeUtc >= cutoff) continue;
                    var profile = new DirectoryInfo(Path.Combine(dir.FullName, "EBWebView"));
                    if (!profile.Exists || IsLink(profile) || profile.LastWriteTimeUtc >= cutoff ||
                        !Directory.Exists(Path.Combine(profile.FullName, "Default")) ||
                        dir.EnumerateFileSystemInfos().Skip(1).Any()) continue;
                    try
                    {
                        using var active = Process.GetProcessById(pid);
                        continue;
                    }
                    catch (ArgumentException) { /* PID no longer exists */ }
                    profile.Delete(recursive: true);
                    dir.Delete();
                }
                catch (Exception ex) { Log.Debug(ex, "Skipped browser cache {Directory}", dir.Name); }
            }
        }
        catch (Exception ex) { Log.Debug(ex, "Skipped Oreo cache maintenance"); }
    }

    private static bool IsLink(DirectoryInfo dir) => (dir.Attributes & FileAttributes.ReparsePoint) != 0;
}
