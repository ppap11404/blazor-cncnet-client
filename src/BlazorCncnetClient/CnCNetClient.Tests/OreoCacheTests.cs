using BlazorCncnetClient.Infrastructure;
using Xunit;

namespace CnCNetClient.Tests;

public class OreoCacheTests
{
    [Fact]
    public void OnlyRetiresOldPrivateProfilesWithDeadPids()
    {
        var sandbox = Directory.CreateTempSubdirectory("oreo-cache-");
        try
        {
            var client = sandbox.CreateSubdirectory("ClientApp");
            var temp = sandbox.CreateSubdirectory("RuntimeTemp");
            var root = temp.CreateSubdirectory("infiniframe");
            DirectoryInfo Make(string name, bool old = true)
            {
                var dir = root.CreateSubdirectory(name);
                var profile = dir.CreateSubdirectory("EBWebView");
                profile.CreateSubdirectory("Default");
                if (old) profile.LastWriteTimeUtc = dir.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-9);
                return dir;
            }
            var expired = Make("2147483647");
            var recent = Make("2147483646", false);
            var active = Make(Environment.ProcessId.ToString());
            var unrelated = Make("other");
            var mixed = Make("2147483645");
            File.WriteAllText(Path.Combine(mixed.FullName, "keep.txt"), "keep");
            mixed.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-9);
            OreoCacheCleanup.Run(client.FullName, sandbox.FullName);
            Assert.True(Directory.Exists(expired.FullName));
            OreoCacheCleanup.Run(client.FullName, temp.FullName);
            Assert.False(Directory.Exists(expired.FullName));
            foreach (var dir in new[] { recent, active, unrelated, mixed })
                Assert.True(Directory.Exists(Path.Combine(dir.FullName, "EBWebView", "Default")));
        }
        finally { sandbox.Delete(true); }
    }
}
