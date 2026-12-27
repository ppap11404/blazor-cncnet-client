using CnCNetClient.Domain.Multiplayer;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace CnCNetClient.Tests;

public class OreoTunnelTests
{
    [Theory]
    [InlineData("#cncnet-oreo-game1234567", true)]
    [InlineData("#cncnet-yr-game1234567", false)]
    [InlineData("#cncnet-oreo-games", false)]
    [InlineData("#cncnet-oreo-game123456x", false)]
    public void ChannelsAreIsolated(string channel, bool expected)
        => Assert.Equal(expected, OreoTunnel.IsRoom(channel));

    [Fact]
    public void HostFirstBeforeRandomization()
    {
        var roster = OreoTunnel.Ordered([new("Bob"), new("Zed"), new("Alice")], "zed");
        Assert.Equal(new[] {"Zed","Alice","Bob"}, roster.Select(p => p.Name));
        Assert.Throws<InvalidDataException>(() => OreoTunnel.Ordered([new("A"), new("a")], "A"));
    }

    [Theory]
    [InlineData("B;127.0.0.1:50001:65000", true)]
    [InlineData("B;127.0.0.1:50001:-536", true)]
    [InlineData("B;127.0.0.1:50001:-28536", false)] // same wire ID as 37000
    [InlineData("B;127.0.0.1:50001:-32769", false)]
    [InlineData("B;127.0.0.1:50001:65536", false)]
    [InlineData("B;127.0.0.1:50002:65000", false)]
    [InlineData("B;127.0.0.1:50001:37000", false)]
    [InlineData("B;127.0.0.1:50001:0", false)]
    [InlineData("A;127.0.0.1:50001:65000", false)]
    [InlineData("X;127.0.0.1:50001:65000", false)]
    public void StartNeedsCompleteConsistentRoster(string tail, bool expected)
    {
        var parts = ("7;A;127.0.0.1:50001:37000;" + tail).Split(';');
        Assert.Equal(expected, OreoTunnel.TryReadStart(parts, ["A","B"], out var address, out int port, out var ids));
        if (expected) { Assert.Equal(50001, port); Assert.Equal("127.0.0.1", address); Assert.Equal(65000, ids["B"]); }
    }

    [Fact]
    public async Task WireFormatAndLocalRouting()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)server.Client.LocalEndPoint).Port;
        using var bridge = new OreoTunnel("127.0.0.1", port, [0x1234, 0xABCD], 0);
        using var game = new UdpClient(new IPEndPoint(IPAddress.Loopback,bridge.GamePort));
        var peer = new IPEndPoint(IPAddress.Loopback, bridge.PeerPort(0xABCD));
        await game.SendAsync(new byte[]{1,2}, peer, deadline.Token);
        var packet = await server.ReceiveAsync(deadline.Token);
        Assert.Equal(new byte[]{0x12,0x34,0xAB,0xCD,1,2},packet.Buffer);
        foreach (byte[] frame in new byte[][] { [1], [0,4,0x12,0x34,5], [0xAB,0xCD,0,4,6], [0xAB,0xCD,0x12,0x34,7] })
            await server.SendAsync(frame, packet.RemoteEndPoint, deadline.Token);
        var reply = await game.ReceiveAsync(deadline.Token);
        Assert.Equal(peer,reply.RemoteEndPoint);
        Assert.Equal(new byte[]{7},reply.Buffer);
    }
}
