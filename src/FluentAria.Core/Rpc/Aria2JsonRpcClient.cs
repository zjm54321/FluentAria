using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using FluentAria.Core.Contracts;
using FluentAria.Core.Models;
using StreamJsonRpc;

namespace FluentAria.Core.Rpc;

public sealed class Aria2JsonRpcClient : IAria2RpcClient
{
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private ClientWebSocket? _socket;
    private JsonRpc? _rpc;
    private string _secret = "";
    private bool _connected;
    public bool IsConnected => _connected && _socket?.State == WebSocketState.Open;
    public event EventHandler<bool>? ConnectionChanged;
    public event EventHandler<Aria2TaskEventArgs>? TaskEvent;

    public async Task ConnectAsync(int port, string secret, CancellationToken cancellationToken = default)
    {
        await _connectionGate.WaitAsync(cancellationToken);
        try
        {
            DisconnectCore();
            var socket = new ClientWebSocket();
            try
            {
                await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/jsonrpc"), cancellationToken);
                var rpc = new JsonRpc(new WebSocketMessageHandler(socket, new SystemTextJsonFormatter()));
                rpc.AddLocalRpcTarget(new NotificationTarget(this), new JsonRpcTargetOptions { NotifyClientOfEvents = false });
                rpc.Disconnected += (_, _) => { if (ReferenceEquals(_rpc, rpc)) SetConnected(false); };
                _secret = secret ?? "";
                _socket = socket;
                _rpc = rpc;
                SetConnected(true);
                rpc.StartListening();
            }
            catch { DisconnectCore(); socket.Dispose(); throw; }
        }
        finally { _connectionGate.Release(); }
    }

    public async Task DisconnectAsync()
    {
        await _connectionGate.WaitAsync();
        try { DisconnectCore(); }
        finally { _connectionGate.Release(); }
    }

    private void DisconnectCore()
    {
        var rpc = _rpc;
        _rpc = null;
        rpc?.Dispose();
        _socket?.Dispose();
        _socket = null;
        SetConnected(false);
    }

    private void SetConnected(bool connected)
    {
        if (_connected == connected) return;
        _connected = connected;
        ConnectionChanged?.Invoke(this, connected);
    }

    /// <summary>Invokes an aria2 method, placing authentication inside each system.multicall entry.</summary>
    public Task<JsonElement> InvokeAsync(string methodName, IReadOnlyList<object?>? parameters = null, CancellationToken cancellationToken = default)
    {
        var rpc = _rpc ?? throw new InvalidOperationException("The aria2 RPC client is not connected.");
        var arguments = parameters?.ToList() ?? [];
        if (!string.IsNullOrEmpty(_secret))
        {
            if (methodName == "system.multicall")
            {
                if (arguments.Count != 1) throw new ArgumentException("system.multicall requires one array of calls.", nameof(parameters));
                var calls = JsonSerializer.SerializeToElement(arguments[0]);
                arguments[0] = calls.EnumerateArray().Select(call => new Dictionary<string, object?>
                {
                    ["methodName"] = call.GetProperty("methodName").GetString(),
                    ["params"] = new object?[] { "token:" + _secret }.Concat(
                        Array(call, "params").Select(value => (object?)value.Clone())).ToArray()
                }).ToArray();
            }
            else arguments.Insert(0, "token:" + _secret);
        }
        return rpc.InvokeWithCancellationAsync<JsonElement>(methodName, arguments, cancellationToken);
    }

    public async Task<Aria2VersionInfo> GetVersionAsync(CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync("aria2.getVersion", cancellationToken: cancellationToken);
        return new(Text(result, "version"), Text(result, "product"), Text(result, "rpcVersion"), Strings(result, "enabledFeatures"));
    }

    public async Task<Aria2GlobalStat> GetGlobalStatAsync(CancellationToken cancellationToken = default)
    {
        var value = await InvokeAsync("aria2.getGlobalStat", cancellationToken: cancellationToken);
        return new(Number(value, "downloadSpeed"), Number(value, "uploadSpeed"), (int)Number(value, "numActive"),
            (int)Number(value, "numWaiting"), (int)Number(value, "numStopped"), (int)Number(value, "numStoppedTotal"));
    }

    public Task<IReadOnlyList<Aria2TaskItem>> TellActiveAsync(CancellationToken cancellationToken = default) => TasksAsync("aria2.tellActive", [], cancellationToken);
    public Task<IReadOnlyList<Aria2TaskItem>> TellWaitingAsync(int offset = 0, int count = 100, CancellationToken cancellationToken = default) => TasksAsync("aria2.tellWaiting", [offset, count], cancellationToken);
    public Task<IReadOnlyList<Aria2TaskItem>> TellStoppedAsync(int offset = 0, int count = 100, CancellationToken cancellationToken = default) => TasksAsync("aria2.tellStopped", [offset, count], cancellationToken);
    public async Task<Aria2TaskItem> TellStatusAsync(string gid, CancellationToken cancellationToken = default) => ParseTask(await InvokeAsync("aria2.tellStatus", [gid], cancellationToken));

    private async Task<IReadOnlyList<Aria2TaskItem>> TasksAsync(string method, object?[] args, CancellationToken token) =>
        (await InvokeAsync(method, args, token)).EnumerateArray().Select(ParseTask).ToArray();

    public async Task<IReadOnlyList<Aria2FileInfo>> GetFilesAsync(string gid, CancellationToken cancellationToken = default) =>
        (await InvokeAsync("aria2.getFiles", [gid], cancellationToken)).EnumerateArray().Select(ParseFile).ToArray();

    public async Task<IReadOnlyList<Aria2PeerInfo>> GetPeersAsync(string gid, CancellationToken cancellationToken = default) =>
        (await InvokeAsync("aria2.getPeers", [gid], cancellationToken)).EnumerateArray().Select(value => new Aria2PeerInfo(
            Text(value, "peerId"), Text(value, "ip"), (int)Number(value, "port"), OptionalText(value, "bitfield"),
            Boolean(value, "amChoking"), Boolean(value, "peerChoking"), Number(value, "downloadSpeed"), Number(value, "uploadSpeed"),
            Boolean(value, "seeder"), OptionalText(value, "clientName"))).ToArray();

    public async Task<IReadOnlyList<Aria2ServerGroup>> GetServersAsync(string gid, CancellationToken cancellationToken = default) =>
        (await InvokeAsync("aria2.getServers", [gid], cancellationToken)).EnumerateArray().Select(value => new Aria2ServerGroup(
            (int)Number(value, "index"), Array(value, "servers").Select(server => new Aria2ServerInfo(Text(server, "uri"),
                Text(server, "currentUri"), Number(server, "downloadSpeed"))).ToArray())).ToArray();

    public Task<IReadOnlyDictionary<string, string>> GetOptionAsync(string gid, CancellationToken cancellationToken = default) => OptionsAsync("aria2.getOption", [gid], cancellationToken);
    public async Task ChangeOptionAsync(string gid, IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken = default) => await InvokeAsync("aria2.changeOption", [gid, options], cancellationToken);
    public Task<IReadOnlyDictionary<string, string>> GetGlobalOptionAsync(CancellationToken cancellationToken = default) => OptionsAsync("aria2.getGlobalOption", [], cancellationToken);
    public async Task ChangeGlobalOptionAsync(IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken = default) => await InvokeAsync("aria2.changeGlobalOption", [options], cancellationToken);

    private async Task<IReadOnlyDictionary<string, string>> OptionsAsync(string method, object?[] args, CancellationToken token) =>
        (await InvokeAsync(method, args, token)).EnumerateObject().ToDictionary(property => property.Name, property => property.Value.ToString());

    public async Task<string> AddUriAsync(IReadOnlyList<string> uris, AddTaskOptions? options = null, CancellationToken cancellationToken = default) =>
        (await InvokeAsync("aria2.addUri", [uris, BuildOptions(options)], cancellationToken)).GetString()!;
    public async Task<string> AddTorrentAsync(byte[] torrentBytes, AddTaskOptions? options = null, CancellationToken cancellationToken = default) =>
        (await InvokeAsync("aria2.addTorrent", [Convert.ToBase64String(torrentBytes), System.Array.Empty<string>(), BuildOptions(options)], cancellationToken)).GetString()!;
    public async Task<IReadOnlyList<string>> AddMetalinkAsync(byte[] metalinkBytes, AddTaskOptions? options = null, CancellationToken cancellationToken = default) =>
        (await InvokeAsync("aria2.addMetalink", [Convert.ToBase64String(metalinkBytes), BuildOptions(options)], cancellationToken)).EnumerateArray().Select(value => value.GetString()!).ToArray();

    public Task<string> PauseAsync(string gid, bool force = false, CancellationToken cancellationToken = default) => StringAsync(force ? "aria2.forcePause" : "aria2.pause", [gid], cancellationToken);
    public async Task PauseAllAsync(bool force = false, CancellationToken cancellationToken = default) => await InvokeAsync(force ? "aria2.forcePauseAll" : "aria2.pauseAll", cancellationToken: cancellationToken);
    public Task<string> UnpauseAsync(string gid, CancellationToken cancellationToken = default) => StringAsync("aria2.unpause", [gid], cancellationToken);
    public async Task UnpauseAllAsync(CancellationToken cancellationToken = default) => await InvokeAsync("aria2.unpauseAll", cancellationToken: cancellationToken);
    public Task<string> RemoveAsync(string gid, bool force = false, CancellationToken cancellationToken = default) => StringAsync(force ? "aria2.forceRemove" : "aria2.remove", [gid], cancellationToken);
    public async Task<int> ChangePositionAsync(string gid, int pos, string how, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync("aria2.changePosition", [gid, pos, how], cancellationToken);
        return result.ValueKind == JsonValueKind.Number ? result.GetInt32() : int.Parse(result.GetString()!, CultureInfo.InvariantCulture);
    }
    public async Task RemoveDownloadResultAsync(string gid, CancellationToken cancellationToken = default) => await InvokeAsync("aria2.removeDownloadResult", [gid], cancellationToken);
    public async Task PurgeDownloadResultAsync(CancellationToken cancellationToken = default) => await InvokeAsync("aria2.purgeDownloadResult", cancellationToken: cancellationToken);
    public async Task ShutdownAsync(bool force = false, CancellationToken cancellationToken = default) => await InvokeAsync(force ? "aria2.forceShutdown" : "aria2.shutdown", cancellationToken: cancellationToken);
    private async Task<string> StringAsync(string method, object?[] args, CancellationToken token) => (await InvokeAsync(method, args, token)).GetString()!;

    private static Dictionary<string, object> BuildOptions(AddTaskOptions? options)
    {
        var result = new Dictionary<string, object>();
        if (options is null) return result;
        foreach (var (key, value) in options.CustomOptions)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (key == "header")
            {
                if (options.ExtraHeaders.Count == 0)
                    result[key] = value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
            else result[key] = value;
        }
        void Add(string name, object? value) { if (value is not null) result[name] = Convert.ToString(value, CultureInfo.InvariantCulture)!; }
        Add("dir", options.Dir); Add("out", options.Out); Add("split", options.Split);
        Add("max-connection-per-server", options.MaxConnectionPerServer); Add("max-download-limit", options.MaxDownloadLimit);
        Add("user-agent", options.UserAgent); Add("referer", options.Referer); Add("all-proxy", options.AllProxy); Add("select-file", options.SelectFile);
        if (options.PauseAfterAdd) result["pause"] = "true";
        if (options.ExtraHeaders.Count > 0) result["header"] = options.ExtraHeaders.ToArray();
        return result;
    }

    private static Aria2TaskItem ParseTask(JsonElement value)
    {
        Enum.TryParse<DownloadTaskStatus>(Text(value, "status"), true, out var status);
        Aria2BittorrentInfo? bittorrent = null;
        if (value.TryGetProperty("bittorrent", out var bt) && bt.ValueKind == JsonValueKind.Object)
        {
            var name = bt.TryGetProperty("info", out var info) ? OptionalText(info, "name") : OptionalText(bt, "name");
            bittorrent = new(name, OptionalText(bt, "comment"), bt.TryGetProperty("creationDate", out _) ? Number(bt, "creationDate") : null,
                Array(bt, "announceList").Select(tier => (IReadOnlyList<string>)tier.EnumerateArray().Select(item => item.GetString()!).ToArray()).ToArray());
        }
        return new(Text(value, "gid"), status, Number(value, "totalLength"), Number(value, "completedLength"), Number(value, "uploadLength"),
            Number(value, "downloadSpeed"), Number(value, "uploadSpeed"), (int)Number(value, "connections"), (int)Number(value, "numSeeders"),
            Number(value, "pieceLength"), (int)Number(value, "numPieces"), OptionalText(value, "bitfield"), OptionalText(value, "infoHash"),
            OptionalText(value, "dir"), OptionalText(value, "errorCode"), OptionalText(value, "errorMessage"), bittorrent,
            Array(value, "files").Select(ParseFile).ToArray(), Strings(value, "followedBy"), OptionalText(value, "belongsTo"),
            Boolean(value, "seeder"));
    }

    private static Aria2FileInfo ParseFile(JsonElement value) => new((int)Number(value, "index"), Text(value, "path"),
        Number(value, "length"), Number(value, "completedLength"), Boolean(value, "selected"),
        Array(value, "uris").Select(uri => new Aria2UriInfo(Text(uri, "uri"), Text(uri, "status"))).ToArray(), OptionalText(value, "priority"));
    private static string? OptionalText(JsonElement value, string name) => value.TryGetProperty(name, out var property) && property.ValueKind != JsonValueKind.Null ? property.ToString() : null;
    private static string Text(JsonElement value, string name) => OptionalText(value, name) ?? "";
    private static long Number(JsonElement value, string name) => long.TryParse(Text(value, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;
    private static bool Boolean(JsonElement value, string name) => bool.TryParse(Text(value, name), out var result) && result;
    private static IEnumerable<JsonElement> Array(JsonElement value, string name) => value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Array ? property.EnumerateArray() : [];
    private static IReadOnlyList<string> Strings(JsonElement value, string name) => Array(value, name).Select(item => item.GetString()!).ToArray();

    private sealed class NotificationTarget(Aria2JsonRpcClient owner)
    {
        private void Dispatch(Aria2TaskEventType type, JsonElement notification) => owner.TaskEvent?.Invoke(owner, new(type, Text(notification, "gid")));
        [JsonRpcMethod("aria2.onDownloadStart")] public void OnStart(JsonElement notification) => Dispatch(Aria2TaskEventType.Start, notification);
        [JsonRpcMethod("aria2.onDownloadPause")] public void OnPause(JsonElement notification) => Dispatch(Aria2TaskEventType.Pause, notification);
        [JsonRpcMethod("aria2.onDownloadStop")] public void OnStop(JsonElement notification) => Dispatch(Aria2TaskEventType.Stop, notification);
        [JsonRpcMethod("aria2.onDownloadComplete")] public void OnComplete(JsonElement notification) => Dispatch(Aria2TaskEventType.Complete, notification);
        [JsonRpcMethod("aria2.onDownloadError")] public void OnError(JsonElement notification) => Dispatch(Aria2TaskEventType.Error, notification);
        [JsonRpcMethod("aria2.onBtDownloadComplete")] public void OnBtComplete(JsonElement notification) => Dispatch(Aria2TaskEventType.BtComplete, notification);
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
