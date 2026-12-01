using System.Net;
using System.Net.Sockets;
using FluentAria.Core.Engine;
using FluentAria.Core.Models;
using Xunit;

namespace FluentAria.Core.Tests;

public sealed class Aria2EngineManagerTests
{
    [Fact]
    public void BusyRpcPortFallsBackOrReportsCollision()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Assert.Throws<IOException>(() => Aria2EngineManager.SelectRpcPort(port, false));
            Assert.NotEqual(port, Aria2EngineManager.SelectRpcPort(port, true));
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public void ImportsLegacyConfigWithoutDroppingEqualsInValues()
    {
        using var directory = new TestDirectory();
        var path = directory.File("aria2.conf");
        File.WriteAllText(path, "# Comment\ndir=D:\\Downloads\nrpc-listen-port=16800\nrpc-secret=one=two\nsplit=16\nmax-concurrent-downloads=7\nlisten-port=51414\nenable-dht=false\nall-proxy=http://127.0.0.1:7890\nbt-tracker=udp://example:80\n");
        var settings = new AppSettings();
        Assert.Same(settings, Aria2EngineManager.ImportLegacyConfig(path, settings));
        Assert.Equal(@"D:\Downloads", settings.DownloadDirectory);
        Assert.Equal(16800, settings.PreferredRpcPort);
        Assert.Equal("one=two", settings.RpcSecret);
        Assert.Equal(16, settings.DefaultSplit);
        Assert.Equal(7, settings.DefaultMaxConcurrentDownloads);
        Assert.Equal(51414, settings.BtPort);
        Assert.False(settings.EnableDht);
        Assert.Equal("http://127.0.0.1:7890", settings.ProxyUrl);
        Assert.Equal("udp://example:80", settings.BtTrackers);
    }
}
