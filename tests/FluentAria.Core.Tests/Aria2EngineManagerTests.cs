using System.Net;
using System.Net.Sockets;
using System.Reflection;
using FluentAria.Core.Contracts;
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
        Assert.Equal("one=two", settings.ExtraAria2Options["rpc-secret"]);
        Assert.Equal("16", settings.ExtraAria2Options["split"]);
    }

    [Fact]
    public void ImportsLegacyDownloadSettingsWithoutRetainingDhtFilePaths()
    {
        using var directory = new TestDirectory();
        var path = directory.File("aria2.conf");
        File.WriteAllText(path, """
            dir=D:\Downloads
            split=16
            bt-tracker=udp://example:80
            dht-file-path=C:\Users\Zhang\.aria2-next\dht.dat
            dht-file-path6=C:\Users\Zhang\.aria2-next\dht6.dat
            """);
        var settings = new AppSettings();

        Aria2EngineManager.ImportLegacyConfig(path, settings);

        Assert.Equal(@"D:\Downloads", settings.DownloadDirectory);
        Assert.Equal(16, settings.DefaultSplit);
        Assert.Equal("udp://example:80", settings.BtTrackers);
        Assert.Equal(@"D:\Downloads", settings.ExtraAria2Options["dir"]);
        Assert.Equal("16", settings.ExtraAria2Options["split"]);
        Assert.Equal("udp://example:80", settings.ExtraAria2Options["bt-tracker"]);
        Assert.False(settings.ExtraAria2Options.ContainsKey("dht-file-path"));
        Assert.False(settings.ExtraAria2Options.ContainsKey("dht-file-path6"));
    }

    [Fact]
    public void ImportsAdditionalOptionsAndPreservesEmptyProxyWithoutEmptyRpcOverrides()
    {
        using var directory = new TestDirectory();
        var path = directory.File("aria2.conf");
        File.WriteAllText(path, """
            ; legacy settings
            file-allocation=none
            disk-cache=64M
            bt-enable-lpd=true
            bt-exclude-tracker=udp://one.test:80,udp://two.test:80
            header=Authorization: token=one=two
            all-proxy=
            rpc-secret=
            rpc-listen-port=
            enable-rpc=
            invalid key=ignored
            =ignored
            no-separator
            """);
        var settings = new AppSettings { RpcSecret = "retained-secret", PreferredRpcPort = 16800, ProxyUrl = "old-proxy" };
        Aria2EngineManager.ImportLegacyConfig(path, settings);
        Assert.Equal("none", settings.ExtraAria2Options["file-allocation"]);
        Assert.Equal("64M", settings.ExtraAria2Options["disk-cache"]);
        Assert.Equal("true", settings.ExtraAria2Options["bt-enable-lpd"]);
        Assert.Equal("udp://one.test:80,udp://two.test:80", settings.ExtraAria2Options["bt-exclude-tracker"]);
        Assert.Equal("Authorization: token=one=two", settings.ExtraAria2Options["header"]);
        Assert.Equal("", settings.ProxyUrl);
        Assert.Equal("", settings.ExtraAria2Options["all-proxy"]);
        Assert.Equal("retained-secret", settings.RpcSecret);
        Assert.Equal(16800, settings.PreferredRpcPort);
        Assert.False(settings.ExtraAria2Options.ContainsKey("rpc-secret"));
        Assert.False(settings.ExtraAria2Options.ContainsKey("rpc-listen-port"));
        Assert.False(settings.ExtraAria2Options.ContainsKey("enable-rpc"));
        Assert.False(settings.ExtraAria2Options.ContainsKey("invalid key"));
    }

    [Fact]
    public void GlobalOptionsMergeExtrasThenOverlayTypedSettingsAndNormalizeTrackers()
    {
        var settings = new AppSettings
        {
            DownloadDirectory = @"D:\Typed", DefaultSplit = 12, DefaultMaxConnectionPerServer = 6,
            DefaultMaxConcurrentDownloads = 4, DefaultMaxDownloadLimit = "3M", DefaultMaxUploadLimit = "1M",
            UserAgent = "typed-agent", SeedRatio = "2.0", ProxyUrl = "http://typed.test:8080",
            BtTrackers = "udp://typed-one.test:80\r\nudp://typed-two.test:80\nudp://typed-three.test:80\rudp://typed-four.test:80"
        };
        foreach (var key in new[]
        {
            "dir", "split", "max-connection-per-server", "max-concurrent-downloads", "max-overall-download-limit",
            "max-overall-upload-limit", "user-agent", "seed-ratio", "all-proxy", "bt-tracker"
        }) settings.ExtraAria2Options[key] = "ignored-custom-value";
        settings.ExtraAria2Options["bt-exclude-tracker"] = "udp://one.test:80\r\nudp://two.test:80\nudp://three.test:80";
        settings.ExtraAria2Options["disk-cache"] = "64M";
        settings.ExtraAria2Options["min-split-size"] = "4M";
        settings.ExtraAria2Options["blank-option"] = " \r\n ";
        var method = typeof(Aria2EngineManager).GetMethod("BuildGlobalOptions", BindingFlags.Static | BindingFlags.NonPublic)!;
        var options = (Dictionary<string, string>)method.Invoke(null, [settings])!;
        Assert.Equal(@"D:\Typed", options["dir"]);
        Assert.Equal("12", options["split"]);
        Assert.Equal("6", options["max-connection-per-server"]);
        Assert.Equal("4", options["max-concurrent-downloads"]);
        Assert.Equal("3M", options["max-overall-download-limit"]);
        Assert.Equal("1M", options["max-overall-upload-limit"]);
        Assert.Equal("typed-agent", options["user-agent"]);
        Assert.Equal("2.0", options["seed-ratio"]);
        Assert.Equal("http://typed.test:8080", options["all-proxy"]);
        Assert.Equal("udp://typed-one.test:80,udp://typed-two.test:80,udp://typed-three.test:80,udp://typed-four.test:80", options["bt-tracker"]);
        Assert.Equal("udp://one.test:80,udp://two.test:80,udp://three.test:80", options["bt-exclude-tracker"]);
        Assert.Equal("64M", options["disk-cache"]);
        Assert.Equal("4M", options["min-split-size"]);
        Assert.False(options.ContainsKey("blank-option"));
    }

    [Fact]
    public void ConfigurationPreservesStartupOptionsAndOverlaysManagedSettings()
    {
        using var http = new HttpClient();
        var rpc = DispatchProxy.Create<IAria2RpcClient, RpcClientStub>();
        var manager = new Aria2EngineManager(rpc, new Aria2ReleaseUpdater(http));
        typeof(Aria2EngineManager).GetProperty(nameof(manager.CurrentRpcPort))!.SetValue(manager, 16888);
        typeof(Aria2EngineManager).GetProperty(nameof(manager.CurrentRpcSecret))!.SetValue(manager, "managed-secret");
        var settings = new AppSettings { BtPort = 51414, EnableDht = false };
        foreach (var key in new[]
        {
            "enable-rpc", "rpc-listen-port", "rpc-secret", "rpc-listen-all", "rpc-allow-origin-all", "rpc-secure",
            "input-file", "save-session", "save-session-interval", "log", "log-level", "listen-port",
            "dht-listen-port", "dht-file-path", "dht-file-path6", "enable-dht", "enable-dht6", "daemon", "rpc-user", "rpc-passwd"
        }) settings.ExtraAria2Options[key] = "ignored-custom-value";
        settings.ExtraAria2Options["disk-cache"] = "64M";
        settings.ExtraAria2Options["file-allocation"] = "none";
        settings.ExtraAria2Options["bt-enable-lpd"] = "true";
        settings.ExtraAria2Options["bt-exclude-tracker"] = "udp://one.test:80\r\nudp://two.test:80";
        var configuration = Configuration(manager, settings).ToDictionary(
            line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        Assert.Equal("64M", configuration["disk-cache"]);
        Assert.Equal("none", configuration["file-allocation"]);
        Assert.Equal("true", configuration["bt-enable-lpd"]);
        Assert.Equal("udp://one.test:80,udp://two.test:80", configuration["bt-exclude-tracker"]);
        Assert.Equal("true", configuration["enable-rpc"]);
        Assert.Equal("16888", configuration["rpc-listen-port"]);
        Assert.Equal("managed-secret", configuration["rpc-secret"]);
        Assert.Equal("false", configuration["rpc-listen-all"]);
        Assert.Equal("true", configuration["rpc-allow-origin-all"]);
        Assert.Equal("false", configuration["rpc-secure"]);
        Assert.Equal("false", configuration["daemon"]);
        Assert.Equal("", configuration["rpc-user"]);
        Assert.Equal("", configuration["rpc-passwd"]);
        Assert.Equal(Path.Combine(manager.ConfigDirectory, "aria2.session"), configuration["input-file"]);
        Assert.Equal(configuration["input-file"], configuration["save-session"]);
        Assert.Equal("30", configuration["save-session-interval"]);
        Assert.Equal(Path.Combine(manager.ConfigDirectory, "aria2.log"), configuration["log"]);
        Assert.Equal("warn", configuration["log-level"]);
        Assert.Equal("51414", configuration["listen-port"]);
        Assert.Equal("51414", configuration["dht-listen-port"]);
        Assert.Equal(Path.Combine(manager.ConfigDirectory, "dht.dat"), configuration["dht-file-path"]);
        Assert.Equal(Path.Combine(manager.ConfigDirectory, "dht6.dat"), configuration["dht-file-path6"]);
        Assert.Equal("false", configuration["enable-dht"]);
        Assert.Equal("false", configuration["enable-dht6"]);
        settings.ExtraAria2Options["user-agent"] = "ignored\ncustom";
        settings.UserAgent = "invalid\nsetting";
        Assert.Throws<ArgumentException>(() => Configuration(manager, settings).ToArray());
    }

    [Fact]
    public async Task LiveOptionsExcludeStartupAndTaskOnlyKeysButPreserveRuntimeOptions()
    {
        using var http = new HttpClient();
        var rpc = DispatchProxy.Create<IAria2RpcClient, RpcClientStub>();
        var stub = (RpcClientStub)rpc;
        var manager = new Aria2EngineManager(rpc, new Aria2ReleaseUpdater(http));
        var settings = new AppSettings();
        string[] excludedKeys =
        [
            "enable-rpc", "rpc-listen-port", "rpc-listen-all", "rpc-secret", "rpc-allow-origin-all", "rpc-secure",
            "rpc-certificate", "rpc-private-key", "rpc-max-request-size", "rpc-user", "rpc-passwd", "conf-path",
            "no-conf", "daemon", "input-file", "save-session", "listen-port", "dht-listen-port", "enable-dht",
            "enable-dht6", "dht-file-path", "dht-file-path6", "log", "disk-cache", "dht-entry-point", "bt-lpd-interface",
            "save-session-interval", "disable-ipv6", "out", "checksum", "index-out", "pause", "select-file", "unknown-option"
        ];
        foreach (var key in excludedKeys) settings.ExtraAria2Options[key] = "startup-only";
        settings.ExtraAria2Options["file-allocation"] = "none";
        settings.ExtraAria2Options["bt-enable-lpd"] = "true";
        settings.ExtraAria2Options["min-split-size"] = "4M";
        settings.ExtraAria2Options["log-level"] = "error";
        settings.ExtraAria2Options["bt-exclude-tracker"] = "udp://one.test:80\nudp://two.test:80";
        settings.ExtraAria2Options["blank-option"] = " ";
        using var cancellation = new CancellationTokenSource();
        await manager.ApplyGlobalOptionsAsync(settings, cancellation.Token);
        var options = stub.Options!;
        foreach (var key in excludedKeys) Assert.False(options.ContainsKey(key), key);
        Assert.Equal("none", options["file-allocation"]);
        Assert.Equal("true", options["bt-enable-lpd"]);
        Assert.Equal("4M", options["min-split-size"]);
        Assert.Equal("error", options["log-level"]);
        Assert.Equal("udp://one.test:80,udp://two.test:80", options["bt-exclude-tracker"]);
        Assert.Equal(settings.DefaultSplit.ToString(), options["split"]);
        Assert.Equal(settings.DownloadDirectory, options["dir"]);
        Assert.Equal("", options["all-proxy"]);
        Assert.False(options.ContainsKey("blank-option"));
        Assert.Equal(cancellation.Token, stub.CancellationToken);
    }

    private static IEnumerable<string> Configuration(Aria2EngineManager manager, AppSettings settings) =>
        (IEnumerable<string>)typeof(Aria2EngineManager).GetMethod("BuildConfiguration", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(manager, [settings])!;

    public class RpcClientStub : DispatchProxy
    {
        public IReadOnlyDictionary<string, string>? Options { get; private set; }
        public CancellationToken CancellationToken { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IAria2RpcClient.ChangeGlobalOptionAsync)) throw new NotSupportedException();
            Options = (IReadOnlyDictionary<string, string>)args![0]!;
            CancellationToken = (CancellationToken)args[1]!;
            return Task.CompletedTask;
        }
    }
}
