// dotnet run --project Editions.csproj -- <staged Game folder>
// No match is started. Only the fresh test directory may be modified.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Forms;
using Oreo.Campaigns;

static void Require(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

var source = Path.GetFullPath(args.Single());
var root = Directory.CreateTempSubdirectory("oreo-editions-");
try
{
    string game = root.FullName;
    foreach (var file in new[] { "Oreo.exe", "OreoPlayer.exe" })
        File.Copy(Path.Combine(source, file), Path.Combine(game, file));
    string folder = Directory.CreateDirectory(Path.Combine(game, "Campaigns")).FullName;
    byte[] first = File.ReadAllBytes(Path.Combine(source, "Campaigns", "PolarEcho.oreopak"));
    string hash = Convert.ToHexStringLower(SHA256.HashData(first));
    string original = Path.Combine(folder, hash + ".oreopak");
    File.WriteAllBytes(original, first);
    var library = new CampaignLibrary(game, true);
    CancellationToken token = default;
    await library.Refresh(token);
    var old = library.Books.Single();
    var start = (await library.Open(old, "default", token)).State!;
    var second = start.Difficulties.First(x => x.Id != start.Difficulty);
    await library.Change(old, start, "difficulty", second.Id, token);

    // Change only the publication title in the local v2 directory.
    Require(first.AsSpan(0, 8).SequenceEqual("OREOPAK\u0002"u8), "Expected a v2 campaign");
    int length = BinaryPrimitives.ReadInt32LittleEndian(first.AsSpan(8, 4));
    var catalog = JsonNode.Parse(first.AsSpan(44, length))!;
    var flow = JsonNode.Parse(catalog["flow"]!.GetValue<string>())!;
    flow["title"] = "Edition 2";
    catalog["flow"] = flow.ToJsonString();
    byte[] header = JsonSerializer.SerializeToUtf8Bytes(catalog);
    byte[] next = new byte[first.Length - length + header.Length];
    first.AsSpan(0, 8).CopyTo(next);
    BinaryPrimitives.WriteInt32LittleEndian(next.AsSpan(8, 4), header.Length);
    SHA256.HashData(header).CopyTo(next, 12);
    header.CopyTo(next, 44);
    first.AsSpan(44 + length).CopyTo(next.AsSpan(44 + header.Length));
    var update = await library.Stage(new Upload(next), token);
    Require(update.Replaces == old, "Expected an update");
    string name = $"flow-{old.Info.Id}-v{old.Info.Season}.oreopak";
    string canonical = Path.Combine(folder, name);

    File.WriteAllText(canonical, "reserved");
    try
    {
        await library.Install(update, token);
        throw new Exception("Overwrote a file owned by someone else");
    }
    catch (IOException) { }
    Require(File.ReadAllText(canonical) == "reserved" && File.Exists(original), "Collision lost data");
    File.Delete(canonical);
    Require(await library.Install(update, token) == name, "Unexpected installed name");
    await library.Refresh(token);
    var current = library.Books.Single();
    Require(!File.Exists(original) && current.Info.Title == "Edition 2", "Stale checksum or title");
    Require((await library.Open(current, "default", token)).State?.Difficulty == second.Id, "Lost slot");
    string prior = Directory.GetFiles(Path.Combine(game, "UserData", "Campaigns", "Packages")).Single();
    Require(File.ReadAllBytes(prior).SequenceEqual(first), "Backup does not match the original");
    Console.WriteLine("PASS workshop checksum name, collision, edition change, slot and backup");
}
finally
{
    root.Delete(recursive: true);
}

sealed class Upload(byte[] bytes) : IBrowserFile
{
    public string Name => "update.oreopak";
    public DateTimeOffset LastModified => DateTimeOffset.UtcNow;
    public long Size => bytes.Length;
    public string ContentType => "application/octet-stream";
    public Stream OpenReadStream(long maxAllowedSize, CancellationToken cancellationToken)
        => Size <= maxAllowedSize ? new MemoryStream(bytes, writable: false) : throw new IOException();
}
