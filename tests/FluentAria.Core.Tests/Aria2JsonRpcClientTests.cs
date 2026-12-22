using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using FluentAria.Core.Models;
using FluentAria.Core.Rpc;
using Xunit;

namespace FluentAria.Core.Tests;

public sealed class Aria2JsonRpcClientTests
{
    [Theory]
    [InlineData("")]
    [InlineData("test-secret")]
    public async Task WebSocketVersionAddUriAuthenticationAndCompletionNotification(string secret)
    {
        await using var server = new RpcServer();
        await using var client = new Aria2JsonRpcClient();
        var changes = new List<bool>();
        client.ConnectionChanged += (_, connected) => changes.Add(connected);
        var completed = new TaskCompletionSource<Aria2TaskEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.TaskEvent += (_, args) => completed.TrySetResult(args);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Port, secret, timeout.Token);
        Assert.True(client.IsConnected);
        var version = await client.GetVersionAsync(timeout.Token);
        Assert.Equal("1.2.3", version.Version);
        Assert.Equal("aria2-next", version.Product);
        Assert.Equal("2", version.RpcVersion);
        Assert.Equal(new[] { "BitTorrent", "HTTPS" }, version.EnabledFeatures);
        var gid = await client.AddUriAsync(new[] { "https://example.test/file.zip" },
            new AddTaskOptions { Dir = @"D:\下载", Split = 8, PauseAfterAdd = true }, timeout.Token);
        Assert.Equal("0123456789abcdef", gid);
        var notification = await completed.Task.WaitAsync(timeout.Token);
        Assert.Equal(Aria2TaskEventType.Complete, notification.EventType);
        Assert.Equal(gid, notification.Gid);
        var requests = server.Requests.ToArray();
        Assert.Equal(2, requests.Length);
        var offset = secret.Length == 0 ? 0 : 1;
        var versionArgs = requests[0].GetProperty("params");
        Assert.Equal(offset, versionArgs.GetArrayLength());
        var addArgs = requests[1].GetProperty("params");
        Assert.Equal(offset + 2, addArgs.GetArrayLength());
        if (offset > 0)
        {
            Assert.Equal("token:" + secret, versionArgs[0].GetString());
            Assert.Equal("token:" + secret, addArgs[0].GetString());
        }
        Assert.Equal("https://example.test/file.zip", addArgs[offset][0].GetString());
        Assert.Equal("8", addArgs[offset + 1].GetProperty("split").GetString());
        Assert.Equal("true", addArgs[offset + 1].GetProperty("pause").GetString());
        Assert.Equal(@"D:\下载", addArgs[offset + 1].GetProperty("dir").GetString());
        await client.DisconnectAsync();
        Assert.False(client.IsConnected);
        Assert.Equal(new[] { true, false }, changes);
    }

    [Fact]
    public async Task CustomOptionsArePreservedAndTypedOptionsTakePrecedence()
    {
        await using var server = new RpcServer();
        await using var client = new Aria2JsonRpcClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Port, "", timeout.Token);
        var options = new AddTaskOptions
        {
            Dir = @"D:\Downloads", Out = "typed.zip", Split = 12, MaxConnectionPerServer = 6,
            MaxDownloadLimit = "2M", UserAgent = "typed-agent", Referer = "https://typed.test/",
            AllProxy = "http://typed.test:8080", SelectFile = "1,3", PauseAfterAdd = true
        };
        string[] customKeys =
        [
            "dir", "out", "split", "max-connection-per-server", "max-download-limit", "user-agent", "referer",
            "all-proxy", "select-file", "pause", "header", "min-split-size", "max-tries", "retry-wait", "timeout",
            "connect-timeout", "check-integrity", "continue", "allow-overwrite", "auto-file-renaming", "file-allocation",
            "http-user", "http-passwd", "http-proxy", "https-proxy", "ftp-proxy", "bt-max-peers", "bt-tracker",
            "bt-exclude-tracker", "seed-time", "seed-ratio", "bt-prioritize-piece"
        ];
        foreach (var key in customKeys) options.CustomOptions[key] = "custom-value";
        options.CustomOptions["header"] = "X-First: one\r\n\nX-Second: two";
        options.CustomOptions["ignored-blank"] = " \r\n ";
        await client.AddUriAsync(["https://example.test/file.zip"], options, timeout.Token);
        var sent = Assert.Single(server.Requests).GetProperty("params")[1];
        Assert.Equal(32, sent.EnumerateObject().Count());
        Assert.False(sent.TryGetProperty("ignored-blank", out _));
        Assert.Equal(@"D:\Downloads", sent.GetProperty("dir").GetString());
        Assert.Equal("typed.zip", sent.GetProperty("out").GetString());
        Assert.Equal("12", sent.GetProperty("split").GetString());
        Assert.Equal("6", sent.GetProperty("max-connection-per-server").GetString());
        Assert.Equal("2M", sent.GetProperty("max-download-limit").GetString());
        Assert.Equal("typed-agent", sent.GetProperty("user-agent").GetString());
        Assert.Equal("https://typed.test/", sent.GetProperty("referer").GetString());
        Assert.Equal("http://typed.test:8080", sent.GetProperty("all-proxy").GetString());
        Assert.Equal("1,3", sent.GetProperty("select-file").GetString());
        Assert.Equal("true", sent.GetProperty("pause").GetString());
        Assert.Equal(new[] { "X-First: one", "X-Second: two" }, sent.GetProperty("header").EnumerateArray().Select(header => header.GetString()));
        foreach (var key in customKeys.Skip(11)) Assert.Equal("custom-value", sent.GetProperty(key).GetString());
    }

    [Fact]
    public async Task ExtraHeadersOverrideCustomHeadersAndCustomOnlyOptionsReachAllAddMethods()
    {
        await using var server = new RpcServer();
        await using var client = new Aria2JsonRpcClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Port, "", timeout.Token);
        var options = new AddTaskOptions();
        options.CustomOptions["header"] = "X-Ignored: one\nX-Ignored: two";
        options.CustomOptions["pause"] = "true";
        options.CustomOptions["split"] = "16";
        options.ExtraHeaders.Add("X-Typed: value");
        await client.AddTorrentAsync([1, 2, 3], options, timeout.Token);
        await client.AddMetalinkAsync([4, 5, 6], options, timeout.Token);
        var requests = server.Requests.ToArray();
        Assert.Equal(2, requests.Length);
        foreach (var request in requests)
        {
            var args = request.GetProperty("params");
            var sent = args[args.GetArrayLength() - 1];
            Assert.Equal("X-Typed: value", Assert.Single(sent.GetProperty("header").EnumerateArray()).GetString());
            Assert.Equal("true", sent.GetProperty("pause").GetString());
            Assert.Equal("16", sent.GetProperty("split").GetString());
        }
    }

    [Theory]
    [InlineData("POS_SET", false)]
    [InlineData("POS_CUR", true)]
    [InlineData("POS_END", false)]
    public async Task ChangesPositionWithAuthenticationAndParsesNumericOrStringResult(string how, bool stringResult)
    {
        await using var server = new RpcServer(positionAsString: stringResult);
        await using var client = new Aria2JsonRpcClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Port, "secret", timeout.Token);
        Assert.Equal(4, await client.ChangePositionAsync("gid", -2, how, timeout.Token));
        var request = Assert.Single(server.Requests);
        Assert.Equal("aria2.changePosition", request.GetProperty("method").GetString());
        var args = request.GetProperty("params");
        Assert.Equal(4, args.GetArrayLength());
        Assert.Equal("token:secret", args[0].GetString());
        Assert.Equal("gid", args[1].GetString());
        Assert.Equal(-2, args[2].GetInt32());
        Assert.Equal(how, args[3].GetString());
    }

    [Fact]
    public async Task MulticallAuthenticatesEachInnerCallWithoutTopLevelToken()
    {
        await using var server = new RpcServer();
        await using var client = new Aria2JsonRpcClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Port, "secret", timeout.Token);
        var calls = new[]
        {
            new { methodName = "aria2.getVersion", @params = Array.Empty<object>() },
            new { methodName = "aria2.tellStatus", @params = new object[] { "gid" } }
        };
        await client.InvokeAsync("system.multicall", [calls], timeout.Token);
        var request = Assert.Single(server.Requests);
        var args = request.GetProperty("params");
        Assert.Equal(1, args.GetArrayLength());
        Assert.Equal("token:secret", args[0][0].GetProperty("params")[0].GetString());
        Assert.Equal("token:secret", args[0][1].GetProperty("params")[0].GetString());
        Assert.Equal("gid", args[0][1].GetProperty("params")[1].GetString());
    }

    [Fact]
    public async Task ParsesAria2NextTaskStringsAndNestedMetadata()
    {
        await using var server = new RpcServer();
        await using var client = new Aria2JsonRpcClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Port, "", timeout.Token);
        var task = await client.TellStatusAsync("gid", timeout.Token);
        Assert.Equal(DownloadTaskStatus.Error, task.Status);
        Assert.Equal(1000, task.TotalLength);
        Assert.Equal(250, task.CompletedLength);
        Assert.Equal("3", task.ErrorCode);
        Assert.Equal("Not found", task.ErrorMessage);
        Assert.Equal("parent", task.BelongsTo);
        Assert.Equal("child", Assert.Single(task.FollowedBy));
        Assert.Equal("Torrent title", task.Bittorrent!.Name);
        Assert.Equal(1700000000, task.Bittorrent.CreationDate);
        Assert.Equal("https://tracker.test/announce", Assert.Single(Assert.Single(task.Bittorrent.AnnounceList)));
        var file = Assert.Single(task.Files);
        Assert.Equal(1, file.Index);
        Assert.True(file.Selected);
        Assert.Equal(1000, file.Length);
        Assert.Equal("high", file.Priority);
        Assert.Equal("https://example.test/file", Assert.Single(file.Uris).Uri);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public async Task ParsesSeederStringsAndMissingFieldForPartialBitTorrentTasks(string? seeder, bool expectedSeeder)
    {
        var response = new Dictionary<string, string>
        {
            ["gid"] = "gid",
            ["status"] = "active",
            ["totalLength"] = "1000",
            ["completedLength"] = "250",
            ["infoHash"] = "0123456789abcdef0123456789abcdef01234567"
        };
        if (seeder is not null) response["seeder"] = seeder;
        await using var server = new RpcServer(taskResult: JsonSerializer.SerializeToElement(response));
        await using var client = new Aria2JsonRpcClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Port, "", timeout.Token);
        var activeTask = Assert.Single(await client.TellActiveAsync(timeout.Token));
        var statusTask = await client.TellStatusAsync("gid", timeout.Token);
        foreach (var task in new[] { activeTask, statusTask })
        {
            Assert.Equal(DownloadTaskStatus.Active, task.Status);
            Assert.True(task.IsBitTorrent);
            Assert.Equal(1000, task.TotalLength);
            Assert.Equal(250, task.CompletedLength);
            Assert.True(task.CompletedLength < task.TotalLength);
            Assert.Equal(expectedSeeder, task.Seeder);
            Assert.Equal(expectedSeeder, task.IsSeeding);
        }
    }

    [Fact]
    public async Task ParsesOptionalPriorityFromGetFiles()
    {
        await using var server = new RpcServer();
        await using var client = new Aria2JsonRpcClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Port, "", timeout.Token);
        var files = await client.GetFilesAsync("gid", timeout.Token);
        Assert.Equal(2, files.Count);
        Assert.Equal("low", files[0].Priority);
        Assert.Null(files[1].Priority);
    }

    [Theory]
    [InlineData("aria2.onDownloadStart", Aria2TaskEventType.Start)]
    [InlineData("aria2.onDownloadPause", Aria2TaskEventType.Pause)]
    [InlineData("aria2.onDownloadStop", Aria2TaskEventType.Stop)]
    [InlineData("aria2.onDownloadError", Aria2TaskEventType.Error)]
    [InlineData("aria2.onBtDownloadComplete", Aria2TaskEventType.BtComplete)]
    public async Task DispatchesAllAria2Notifications(string method, Aria2TaskEventType eventType)
    {
        await using var server = new RpcServer(method);
        await using var client = new Aria2JsonRpcClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var notified = new TaskCompletionSource<Aria2TaskEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.TaskEvent += (_, args) => notified.TrySetResult(args);
        await client.ConnectAsync(server.Port, "", timeout.Token);
        await client.AddUriAsync(new[] { "https://example.test/file" }, cancellationToken: timeout.Token);
        Assert.Equal(eventType, (await notified.Task.WaitAsync(timeout.Token)).EventType);
    }

    private sealed class RpcServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _shutdown = new(TimeSpan.FromSeconds(15));
        private readonly Task _serverTask;
        private readonly string _notification;
        private readonly bool _positionAsString;
        private readonly JsonElement? _taskResult;
        public int Port { get; }
        public ConcurrentQueue<JsonElement> Requests { get; } = new();

        public RpcServer(string notification = "aria2.onDownloadComplete", bool positionAsString = false, JsonElement? taskResult = null)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _notification = notification;
            _positionAsString = positionAsString;
            _taskResult = taskResult;
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _serverTask = ServeAsync();
        }

        private async Task ServeAsync()
        {
            try
            {
                var context = await _listener.GetContextAsync().WaitAsync(_shutdown.Token);
                Assert.Equal("/jsonrpc", context.Request.Url!.AbsolutePath);
                using var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
                var buffer = new byte[8192];
                while (!_shutdown.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    using var message = new MemoryStream();
                    WebSocketReceiveResult received;
                    do
                    {
                        received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), _shutdown.Token);
                        if (received.MessageType == WebSocketMessageType.Close) return;
                        message.Write(buffer, 0, received.Count);
                    } while (!received.EndOfMessage);
                    using var document = JsonDocument.Parse(message.ToArray());
                    var request = document.RootElement.Clone();
                    Requests.Enqueue(request);
                    var method = request.GetProperty("method").GetString();
                    object result = method switch
                    {
                        "aria2.getVersion" => new { version = "1.2.3", product = "aria2-next", rpcVersion = "2", enabledFeatures = new[] { "BitTorrent", "HTTPS" } },
                        "aria2.tellActive" => _taskResult is { } task ? new[] { task } : Array.Empty<JsonElement>(),
                        "aria2.tellStatus" => _taskResult ?? JsonSerializer.Deserialize<JsonElement>("""
                            {"gid":"gid","status":"error","totalLength":"1000","completedLength":"250","errorCode":"3","errorMessage":"Not found","belongsTo":"parent","followedBy":["child"],
                             "bittorrent":{"info":{"name":"Torrent title"},"creationDate":"1700000000","announceList":[["https://tracker.test/announce"]]},
                              "files":[{"index":"1","path":"D:/file","length":"1000","completedLength":"250","selected":"true","priority":"high","uris":[{"uri":"https://example.test/file","status":"used"}]}]}
                            """),
                        "aria2.getFiles" => JsonSerializer.Deserialize<JsonElement>("""
                            [{"index":"1","path":"D:/first","length":"10","completedLength":"0","selected":"true","priority":"low","uris":[]},
                             {"index":"2","path":"D:/second","length":"20","completedLength":"0","selected":"false","uris":[]}]
                            """),
                        "aria2.changePosition" => _positionAsString ? (object)"4" : 4,
                        "aria2.addMetalink" => new[] { "0123456789abcdef" },
                        "system.multicall" => new[] { new[] { "OK" } },
                        _ => "0123456789abcdef"
                    };
                    await SendAsync(socket, new { jsonrpc = "2.0", id = request.GetProperty("id"), result });
                    if (method == "aria2.addUri")
                        await SendAsync(socket, new { jsonrpc = "2.0", method = _notification, @params = new[] { new { gid = "0123456789abcdef" } } });
                }
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
            catch (WebSocketException) { }
            catch (HttpListenerException) when (_shutdown.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (_shutdown.IsCancellationRequested) { }
        }

        private Task SendAsync(WebSocket socket, object value) => socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(value)), WebSocketMessageType.Text, true, _shutdown.Token);

        public async ValueTask DisposeAsync()
        {
            await _shutdown.CancelAsync();
            _listener.Close();
            await _serverTask;
            _shutdown.Dispose();
        }
    }
}
