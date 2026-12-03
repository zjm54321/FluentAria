using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAria.Core.Contracts;
using FluentAria.Core.Engine;
using FluentAria.Core.Models;

namespace FluentAria.App.ViewModels;

public enum Aria2SettingsSection
{
    Basic,
    HttpFtpSftp,
    Http,
    FtpSftp,
    BitTorrent,
    Metalink,
    Rpc,
    Advanced
}

public enum Aria2OptionKind
{
    Text,
    Number,
    Bool,
    Choice,
    Folder,
    Multiline
}

public sealed record Aria2OptionDescriptor(
    string Key,
    string Label,
    string Description,
    Aria2OptionKind Kind,
    string DefaultValue,
    bool RequiresRestart = false,
    bool IsReadOnly = false,
    string[]? Choices = null,
    double Min = 0,
    double Max = 999999);

public sealed partial class Aria2SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly IAria2EngineManager _engineManager;
    private readonly IAria2RpcClient _rpcClient;

    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _restartKeys = new(StringComparer.Ordinal)
    {
        "dir", "log", "rpc-listen-port", "rpc-secret", "rpc-allow-origin-all", "rpc-listen-all",
        "rpc-max-request-size", "rpc-save-upload-metadata", "rpc-secure", "listen-port",
        "dht-listen-port", "enable-dht", "enable-dht6", "dht-file-path", "dht-file-path6",
        "disable-ipv6", "disk-cache", "enable-mmap", "file-allocation", "no-file-allocation-limit",
        "conf-path", "daemon", "async-dns", "event-poll", "min-tls-version", "rlimit-nofile"
    };

    [ObservableProperty] private Aria2SettingsSection _currentSection = Aria2SettingsSection.Basic;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private bool _isLoadingLive;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _hasStatusMessage;
    [ObservableProperty] private bool _isStatusError;
    [ObservableProperty] private bool _hasLegacyDefaultConf;
    [ObservableProperty] private bool _autoFallbackRpcPort = true;

    public string LegacyDefaultConfPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aria2-next", "aria2.conf");

    public event EventHandler? OptionsReloaded;

    public Aria2SettingsViewModel(
        ISettingsStore settingsStore,
        IAria2EngineManager engineManager,
        IAria2RpcClient rpcClient)
    {
        _settingsStore = settingsStore;
        _engineManager = engineManager;
        _rpcClient = rpcClient;

        HasLegacyDefaultConf = File.Exists(LegacyDefaultConfPath);
        LoadFromSettings(_settingsStore.Current);
    }

    public string GetValue(string key, string fallback = "")
        => _values.TryGetValue(key, out var val) ? val : fallback;

    public void SetValue(string key, string value)
    {
        _values[key] = value ?? string.Empty;
    }

    public void LoadFromSettings(AppSettings s)
    {
        _values.Clear();
        foreach (var opt in GetAllDescriptors())
        {
            _values[opt.Key] = opt.DefaultValue;
        }

        if (s.ExtraAria2Options is not null)
        {
            foreach (var (k, v) in s.ExtraAria2Options)
            {
                _values[k] = v;
            }
        }

        // Typed settings override ExtraAria2Options so there is one source of truth
        _values["dir"] = s.DownloadDirectory;
        _values["max-concurrent-downloads"] = s.DefaultMaxConcurrentDownloads.ToString(CultureInfo.InvariantCulture);
        _values["split"] = s.DefaultSplit.ToString(CultureInfo.InvariantCulture);
        _values["max-connection-per-server"] = s.DefaultMaxConnectionPerServer.ToString(CultureInfo.InvariantCulture);
        _values["max-overall-download-limit"] = s.DefaultMaxDownloadLimit;
        _values["max-overall-upload-limit"] = s.DefaultMaxUploadLimit;
        _values["user-agent"] = s.UserAgent;
        _values["all-proxy"] = s.ProxyUrl;
        _values["seed-ratio"] = s.SeedRatio;
        _values["listen-port"] = s.BtPort.ToString(CultureInfo.InvariantCulture);
        _values["dht-listen-port"] = s.BtPort.ToString(CultureInfo.InvariantCulture);
        _values["enable-dht"] = s.EnableDht ? "true" : "false";
        _values["enable-dht6"] = s.EnableDht ? "true" : "false";
        _values["bt-tracker"] = s.BtTrackers;
        _values["rpc-listen-port"] = s.PreferredRpcPort.ToString(CultureInfo.InvariantCulture);
        _values["rpc-secret"] = s.RpcSecret;
        AutoFallbackRpcPort = s.AutoFallbackRpcPort;

        OptionsReloaded?.Invoke(this, EventArgs.Empty);
    }

    public async Task RefreshLiveOptionsAsync()
    {
        if (!_rpcClient.IsConnected || IsLoadingLive) return;
        IsLoadingLive = true;
        try
        {
            var live = await _rpcClient.GetGlobalOptionAsync();
            foreach (var (k, v) in live)
            {
                // Keep user's preferred RPC port if fallback shifted runtime port
                if (k == "rpc-listen-port") continue;
                _values[k] = v;
            }
            OptionsReloaded?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
        }
        finally
        {
            IsLoadingLive = false;
        }
    }

    public void ImportFromFile(string confPath)
    {
        try
        {
            if (!File.Exists(confPath))
            {
                ShowStatus($"找不到配置文件：{confPath}", isError: true);
                return;
            }

            var snapshot = CloneSettings(_settingsStore.Current);
            Aria2EngineManager.ImportLegacyConfig(confPath, snapshot);
            foreach (var line in File.ReadLines(confPath))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith(';')) continue;
                var sep = trimmed.IndexOf('=');
                if (sep < 1) continue;
                var key = trimmed[..sep].Trim();
                var val = trimmed[(sep + 1)..].Trim();
                snapshot.ExtraAria2Options[key] = val;
            }
            LoadFromSettings(snapshot);
            ShowStatus($"已从 {Path.GetFileName(confPath)} 导入配置，点击“应用并保存”即可生效。", isError: false);
        }
        catch (Exception ex)
        {
            ShowStatus($"导入配置失败：{ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    private void ImportLegacyDefault() => ImportFromFile(LegacyDefaultConfPath);

    [RelayCommand]
    public async Task SaveAndApplyAsync()
    {
        if (IsSaving) return;
        IsSaving = true;
        try
        {
            var s = _settingsStore.Current;
            var oldRpcPort = s.PreferredRpcPort;
            var oldAutoFallback = s.AutoFallbackRpcPort;
            var oldBtPort = s.BtPort;
            var oldDht = s.EnableDht;
            var oldSecret = s.RpcSecret;

            if (TryGetInt("max-concurrent-downloads", 1, 64, out var mcd)) s.DefaultMaxConcurrentDownloads = mcd;
            if (TryGetInt("split", 1, 128, out var split)) s.DefaultSplit = split;
            if (TryGetInt("max-connection-per-server", 1, 128, out var mcps)) s.DefaultMaxConnectionPerServer = mcps;
            if (TryGetInt("listen-port", 1024, 65535, out var btPort)) s.BtPort = btPort;
            if (TryGetInt("rpc-listen-port", 1024, 65535, out var rpcPort)) s.PreferredRpcPort = rpcPort;

            var dir = GetValue("dir", s.DownloadDirectory).Trim();
            if (!string.IsNullOrWhiteSpace(dir)) s.DownloadDirectory = dir;

            s.DefaultMaxDownloadLimit = NonEmptyOr("max-overall-download-limit", "0");
            s.DefaultMaxUploadLimit = NonEmptyOr("max-overall-upload-limit", "0");
            s.UserAgent = GetValue("user-agent", s.UserAgent).Trim();
            s.ProxyUrl = GetValue("all-proxy", string.Empty).Trim();
            s.SeedRatio = NonEmptyOr("seed-ratio", "1.0");
            s.EnableDht = GetValue("enable-dht", "true").Equals("true", StringComparison.OrdinalIgnoreCase);
            s.BtTrackers = GetValue("bt-tracker", string.Empty).Trim();
            s.RpcSecret = GetValue("rpc-secret", s.RpcSecret);
            s.AutoFallbackRpcPort = AutoFallbackRpcPort;

            s.ExtraAria2Options ??= new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var desc in GetAllDescriptors())
            {
                if (desc.IsReadOnly) continue;
                var val = GetValue(desc.Key, desc.DefaultValue);
                if (!string.Equals(val, desc.DefaultValue, StringComparison.Ordinal))
                    s.ExtraAria2Options[desc.Key] = val;
                else
                    s.ExtraAria2Options.Remove(desc.Key);
            }

            await _settingsStore.SaveAsync(s);

            bool needRestart =
                oldRpcPort != s.PreferredRpcPort ||
                oldAutoFallback != s.AutoFallbackRpcPort ||
                oldBtPort != s.BtPort ||
                oldDht != s.EnableDht ||
                !string.Equals(oldSecret, s.RpcSecret, StringComparison.Ordinal);

            if (needRestart)
            {
                await _engineManager.RestartAsync(s);
                ShowStatus("已保存设置并重启 Aria2 引擎使端口 / DHT / RPC 变更生效。", isError: false);
            }
            else if (_rpcClient.IsConnected)
            {
                await _engineManager.ApplyGlobalOptionsAsync(s);
                var dynamicOpts = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var desc in GetAllDescriptors())
                {
                    if (desc.IsReadOnly || desc.RequiresRestart || _restartKeys.Contains(desc.Key)) continue;
                    var val = GetValue(desc.Key, desc.DefaultValue);
                    if (desc.Key == "bt-tracker")
                        val = val.Replace("\r\n", ",").Replace('\n', ',').Replace('\r', ',');
                    if (!string.IsNullOrWhiteSpace(val))
                        dynamicOpts[desc.Key] = val;
                }
                if (dynamicOpts.Count > 0)
                {
                    try { await _rpcClient.ChangeGlobalOptionAsync(dynamicOpts); }
                    catch { }
                }
                ShowStatus("Aria2 全局配置已应用并保存。", isError: false);
            }
            else
            {
                ShowStatus("配置已保存，将在引擎启动后生效。", isError: false);
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"保存或应用配置失败：{ex.Message}", isError: true);
        }
        finally
        {
            IsSaving = false;
        }
    }

    private bool TryGetInt(string key, int min, int max, out int result)
    {
        if (double.TryParse(GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
        {
            result = Math.Clamp((int)Math.Round(d), min, max);
            return true;
        }
        result = min;
        return false;
    }

    private string NonEmptyOr(string key, string fallback)
    {
        var v = GetValue(key, fallback).Trim();
        return string.IsNullOrWhiteSpace(v) ? fallback : v;
    }

    private void ShowStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsStatusError = isError;
        HasStatusMessage = !string.IsNullOrWhiteSpace(message);
    }

    private static AppSettings CloneSettings(AppSettings source) => new()
    {
        DownloadDirectory = source.DownloadDirectory,
        PreferredRpcPort = source.PreferredRpcPort,
        AutoFallbackRpcPort = source.AutoFallbackRpcPort,
        RpcSecret = source.RpcSecret,
        MinimizeToTrayOnClose = source.MinimizeToTrayOnClose,
        StartMinimized = source.StartMinimized,
        LaunchAtStartup = source.LaunchAtStartup,
        TrimMemoryOnTrayHide = source.TrimMemoryOnTrayHide,
        PreventSleepWhileDownloading = source.PreventSleepWhileDownloading,
        EnableToastNotifications = source.EnableToastNotifications,
        EnableCompletionSound = source.EnableCompletionSound,
        CompletionSoundMode = source.CompletionSoundMode,
        CustomSoundPath = source.CustomSoundPath,
        AutoCheckEngineUpdates = source.AutoCheckEngineUpdates,
        AutoInstallEngineUpdates = source.AutoInstallEngineUpdates,
        EngineUpdateCheckIntervalHours = source.EngineUpdateCheckIntervalHours,
        LastEngineUpdateCheckUtc = source.LastEngineUpdateCheckUtc,
        AssociateTorrentFiles = source.AssociateTorrentFiles,
        AssociateMagnetLinks = source.AssociateMagnetLinks,
        AssociateEd2kLinks = source.AssociateEd2kLinks,
        Theme = source.Theme,
        ReduceMotion = source.ReduceMotion,
        DefaultMaxConcurrentDownloads = source.DefaultMaxConcurrentDownloads,
        DefaultSplit = source.DefaultSplit,
        DefaultMaxConnectionPerServer = source.DefaultMaxConnectionPerServer,
        DefaultMaxDownloadLimit = source.DefaultMaxDownloadLimit,
        DefaultMaxUploadLimit = source.DefaultMaxUploadLimit,
        SeedRatio = source.SeedRatio,
        BtPort = source.BtPort,
        EnableDht = source.EnableDht,
        UserAgent = source.UserAgent,
        ProxyUrl = source.ProxyUrl,
        BtTrackers = source.BtTrackers,
        ExtraAria2Options = new Dictionary<string, string>(source.ExtraAria2Options, StringComparer.Ordinal),
        WindowWidth = source.WindowWidth,
        WindowHeight = source.WindowHeight
    };

    public static string GetSectionTitle(Aria2SettingsSection section) => section switch
    {
        Aria2SettingsSection.Basic => "Aria2 基本设置",
        Aria2SettingsSection.HttpFtpSftp => "HTTP / FTP / SFTP 设置",
        Aria2SettingsSection.Http => "HTTP 设置",
        Aria2SettingsSection.FtpSftp => "FTP / SFTP 设置",
        Aria2SettingsSection.BitTorrent => "BitTorrent 设置",
        Aria2SettingsSection.Metalink => "Metalink 设置",
        Aria2SettingsSection.Rpc => "RPC 设置",
        Aria2SettingsSection.Advanced => "Aria2 高级设置",
        _ => "Aria2 设置"
    };

    public static string GetSectionDescription(Aria2SettingsSection section) => section switch
    {
        Aria2SettingsSection.Basic => "配置默认下载目录、并发数、全局限速与会话保存策略。",
        Aria2SettingsSection.HttpFtpSftp => "配置通用代理、分片策略、单服务器连接数与重试参数。",
        Aria2SettingsSection.Http => "配置 HTTP 认证、User-Agent、Referer、Cookie 与管线请求。",
        Aria2SettingsSection.FtpSftp => "配置 FTP 账号、传输模式、PASV 与 SFTP 主机指纹校验。",
        Aria2SettingsSection.BitTorrent => "配置 BT 监听端口、DHT、做种分享率、加密及 Tracker 列表。",
        Aria2SettingsSection.Metalink => "配置 Metalink 协议偏好、语言、地区及自动跟踪策略。",
        Aria2SettingsSection.Rpc => "配置本机 JSON-RPC 通信端口、访问密钥与安全选项（修改后将重启引擎）。",
        Aria2SettingsSection.Advanced => "配置磁盘缓存、文件预分配、IPv6、事件轮询与实验性参数。",
        _ => string.Empty
    };

    public static Aria2OptionDescriptor[] GetAllDescriptors()
        => Enum.GetValues<Aria2SettingsSection>().SelectMany(GetDescriptors).ToArray();

    public static Aria2OptionDescriptor[] GetDescriptors(Aria2SettingsSection section) => section switch
    {
        Aria2SettingsSection.Basic =>
        [
            new("dir", "下载路径 (dir)", "存储下载文件的默认本地目录", Aria2OptionKind.Folder, ""),
            new("log", "日志文件路径 (log)", "Aria2 日志写入路径（只读/启动时决定）", Aria2OptionKind.Text, "", RequiresRestart: true, IsReadOnly: true),
            new("max-concurrent-downloads", "最大同时下载数 (max-concurrent-downloads)", "同时进行的活动下载任务数上限", Aria2OptionKind.Number, "5", Min: 1, Max: 64),
            new("check-integrity", "检查完整性 (check-integrity)", "通过校验块哈希检查文件完整性", Aria2OptionKind.Bool, "false"),
            new("continue", "断点续传 (continue)", "继续下载部分下载的文件", Aria2OptionKind.Bool, "true"),
            new("max-overall-download-limit", "全局最大下载速度 (max-overall-download-limit)", "支持单位 K 或 M（如 10M），0 为不限制", Aria2OptionKind.Text, "0"),
            new("max-overall-upload-limit", "全局最大上传速度 (max-overall-upload-limit)", "支持单位 K 或 M（如 2M），0 为不限制", Aria2OptionKind.Text, "0"),
            new("max-download-limit", "单任务最大下载速度 (max-download-limit)", "单个任务默认下载限速，0 为不限制", Aria2OptionKind.Text, "0"),
            new("max-upload-limit", "单任务最大上传速度 (max-upload-limit)", "单个任务默认上传限速，0 为不限制", Aria2OptionKind.Text, "0"),
            new("save-session-interval", "保存会话间隔 (save-session-interval)", "每隔多少秒保存一次未完成任务会话（0 为仅退出时保存）", Aria2OptionKind.Number, "30", Min: 0, Max: 86400)
        ],
        Aria2SettingsSection.HttpFtpSftp =>
        [
            new("all-proxy", "全局代理服务器 (all-proxy)", "用于所有协议的 HTTP/HTTPS 代理地址", Aria2OptionKind.Text, ""),
            new("all-proxy-user", "代理用户名 (all-proxy-user)", "全局代理认证用户名", Aria2OptionKind.Text, ""),
            new("all-proxy-passwd", "代理密码 (all-proxy-passwd)", "全局代理认证密码", Aria2OptionKind.Text, ""),
            new("proxy-method", "代理请求方法 (proxy-method)", "HTTP 代理连接方法", Aria2OptionKind.Choice, "get", Choices: ["get", "tunnel"]),
            new("no-proxy", "不使用代理列表 (no-proxy)", "逗号分隔的域名/IP 列表", Aria2OptionKind.Text, ""),
            new("max-connection-per-server", "单服务器最大连接数 (max-connection-per-server)", "同一服务器允许建立的最大并发连接数（1 - 128）", Aria2OptionKind.Number, "16", Min: 1, Max: 128),
            new("split", "单任务分片数 (split)", "使用多少个连接下载同一文件（1 - 128）", Aria2OptionKind.Number, "16", Min: 1, Max: 128),
            new("min-split-size", "最小分片大小 (min-split-size)", "小于此大小的文件不再继续拆分（支持 K / M）", Aria2OptionKind.Text, "20M"),
            new("lowest-speed-limit", "最低速度限制 (lowest-speed-limit)", "速度低于此值时关闭连接（0 为禁用）", Aria2OptionKind.Text, "0"),
            new("stream-piece-selector", "分片选择算法 (stream-piece-selector)", "HTTP/FTP 分段选择算法", Aria2OptionKind.Choice, "default", Choices: ["default", "inorder", "random", "geom"]),
            new("uri-selector", "URI 选择算法 (uri-selector)", "多镜像源选择策略", Aria2OptionKind.Choice, "feedback", Choices: ["inorder", "feedback", "adaptive"]),
            new("timeout", "连接读取超时 (timeout)", "超时秒数", Aria2OptionKind.Number, "60", Min: 1, Max: 600),
            new("connect-timeout", "握手连接超时 (connect-timeout)", "建立连接的超时秒数", Aria2OptionKind.Number, "60", Min: 1, Max: 600),
            new("max-tries", "最大重试次数 (max-tries)", "失败后最大重试次数（0 表示无限重试）", Aria2OptionKind.Number, "5", Min: 0, Max: 100),
            new("retry-wait", "重试等待时间 (retry-wait)", "两次重试之间的间隔秒数", Aria2OptionKind.Number, "0", Min: 0, Max: 600),
            new("max-file-not-found", "文件未找到重试上限 (max-file-not-found)", "收到 404 后终止下载的次数阈值", Aria2OptionKind.Number, "0", Min: 0, Max: 100),
            new("reuse-uri", "复用 URI (reuse-uri)", "当连接不足时是否复用已有 URI", Aria2OptionKind.Bool, "true"),
            new("remote-time", "同步远程文件时间 (remote-time)", "将远程文件的修改时间应用到本地文件", Aria2OptionKind.Bool, "false"),
            new("dry-run", "空运行检查 (dry-run)", "仅检查远程文件可用性而不写入本地磁盘", Aria2OptionKind.Bool, "false"),
            new("netrc-path", "netrc 路径 (netrc-path)", ".netrc 凭据文件路径", Aria2OptionKind.Text, ""),
            new("no-netrc", "禁用 netrc (no-netrc)", "不读取 .netrc 凭据文件", Aria2OptionKind.Bool, "false"),
            new("server-stat-of", "服务器状态输出文件 (server-stat-of)", "保存服务器测速统计的文件路径", Aria2OptionKind.Text, ""),
            new("server-stat-timeout", "服务器统计有效期 (server-stat-timeout)", "服务器测速记录保留秒数", Aria2OptionKind.Number, "86400", Min: 0, Max: 9999999)
        ],
        Aria2SettingsSection.Http =>
        [
            new("user-agent", "User-Agent (user-agent)", "HTTP(S) 请求使用的客户端标识", Aria2OptionKind.Text, ""),
            new("referer", "默认来源页 (referer)", "HTTP(S) 请求携带的 Referer 头", Aria2OptionKind.Text, ""),
            new("http-user", "HTTP 用户名 (http-user)", "默认 HTTP 基本认证用户名", Aria2OptionKind.Text, ""),
            new("http-passwd", "HTTP 密码 (http-passwd)", "默认 HTTP 基本认证密码", Aria2OptionKind.Text, ""),
            new("http-auth-challenge", "按需发送认证头 (http-auth-challenge)", "仅当服务器要求认证时发送 HTTP 凭据", Aria2OptionKind.Bool, "false"),
            new("http-accept-gzip", "启用 Gzip 压缩传输 (http-accept-gzip)", "发送 Accept-Encoding: gzip, deflate", Aria2OptionKind.Bool, "false"),
            new("http-no-cache", "禁用 HTTP 缓存 (http-no-cache)", "发送 Cache-Control: no-cache 与 Pragma: no-cache", Aria2OptionKind.Bool, "false"),
            new("enable-http-keep-alive", "启用长连接 (enable-http-keep-alive)", "启用 HTTP/1.1 Keep-Alive", Aria2OptionKind.Bool, "true"),
            new("enable-http-pipelining", "启用 HTTP 管线化 (enable-http-pipelining)", "允许在同一连接并发发送多个请求", Aria2OptionKind.Bool, "false"),
            new("use-head", "使用 HEAD 请求 (use-head)", "首次探测文件大小时发送 HEAD 请求", Aria2OptionKind.Bool, "false"),
            new("check-certificate", "验证 HTTPS 证书 (check-certificate)", "校验证书有效性（关闭可能降低安全性）", Aria2OptionKind.Bool, "true"),
            new("ca-certificate", "CA 证书路径 (ca-certificate)", "自定义 PEM 格式根证书路径", Aria2OptionKind.Text, ""),
            new("save-cookies", "保存 Cookies 路径 (save-cookies)", "将响应 Cookies 导出到文件", Aria2OptionKind.Text, ""),
            new("header", "自定义请求头 (header)", "每行一条请求头（例如 Cookie: ...）", Aria2OptionKind.Multiline, "")
        ],
        Aria2SettingsSection.FtpSftp =>
        [
            new("ftp-user", "FTP 用户名 (ftp-user)", "默认 FTP 登录用户名", Aria2OptionKind.Text, "anonymous"),
            new("ftp-passwd", "FTP 密码 (ftp-passwd)", "默认 FTP 登录密码", Aria2OptionKind.Text, "ARIA2USER@"),
            new("ftp-pasv", "使用被动模式 (ftp-pasv)", "在 FTP 中启用 PASV 被动模式", Aria2OptionKind.Bool, "true"),
            new("ftp-type", "FTP 传输类型 (ftp-type)", "二进制或 ASCII 文本模式", Aria2OptionKind.Choice, "binary", Choices: ["binary", "ascii"]),
            new("ftp-reuse-connection", "复用 FTP 连接 (ftp-reuse-connection)", "同一服务器下载多个文件时复用控制连接", Aria2OptionKind.Bool, "true"),
            new("ftp-proxy", "FTP 代理服务器 (ftp-proxy)", "FTP 协议专用代理地址", Aria2OptionKind.Text, ""),
            new("ftp-proxy-user", "FTP 代理用户名 (ftp-proxy-user)", "FTP 代理用户名", Aria2OptionKind.Text, ""),
            new("ftp-proxy-passwd", "FTP 代理密码 (ftp-proxy-passwd)", "FTP 代理密码", Aria2OptionKind.Text, ""),
            new("ssh-host-key-md", "SSH 主机公钥摘要 (ssh-host-key-md)", "用于 SFTP 主机指纹校验（如 sha-256=...）", Aria2OptionKind.Text, "")
        ],
        Aria2SettingsSection.BitTorrent =>
        [
            new("listen-port", "BT 监听端口 (listen-port)", "BitTorrent TCP 监听端口（修改后将重启引擎）", Aria2OptionKind.Number, "51413", RequiresRestart: true, Min: 1024, Max: 65535),
            new("dht-listen-port", "DHT 监听端口 (dht-listen-port)", "DHT UDP 监听端口（通常与 BT 端口一致）", Aria2OptionKind.Number, "51413", RequiresRestart: true, Min: 1024, Max: 65535),
            new("enable-dht", "启用 IPv4 DHT (enable-dht)", "在无 Tracker 时通过分布式哈希表寻找节点（修改后将重启引擎）", Aria2OptionKind.Bool, "true", RequiresRestart: true),
            new("enable-dht6", "启用 IPv6 DHT (enable-dht6)", "启用 IPv6 网络下的 DHT（修改后将重启引擎）", Aria2OptionKind.Bool, "true", RequiresRestart: true),
            new("enable-peer-exchange", "启用节点交换 PEX (enable-peer-exchange)", "与已连接节点互相交换同伴列表", Aria2OptionKind.Bool, "true"),
            new("bt-enable-lpd", "启用本地节点发现 LPD (bt-enable-lpd)", "在局域网广播发现本地节点", Aria2OptionKind.Bool, "false"),
            new("seed-ratio", "做种分享率 (seed-ratio)", "达到此分享率后自动停止做种，0.0 表示一直做种或由 seed-time 控制", Aria2OptionKind.Text, "1.0"),
            new("seed-time", "做种时间 (seed-time)", "做种持续分钟数（0 表示完成即停）", Aria2OptionKind.Number, "0", Min: 0, Max: 525600),
            new("bt-max-peers", "最大连接节点数 (bt-max-peers)", "单个种子最大连接的 Peer 数量（0 为不限）", Aria2OptionKind.Number, "55", Min: 0, Max: 2000),
            new("bt-request-peer-speed-limit", "请求新节点速度阈值 (bt-request-peer-speed-limit)", "总下载速度低于此值时主动请求更多节点", Aria2OptionKind.Text, "50K"),
            new("bt-stop-timeout", "无速度超时停止 (bt-stop-timeout)", "连续无速度秒数达到后自动停止（0 为不超时）", Aria2OptionKind.Number, "0", Min: 0, Max: 86400),
            new("bt-remove-unselected-file", "删除未选中的文件 (bt-remove-unselected-file)", "BT 任务完成时删除未勾选的文件", Aria2OptionKind.Bool, "false"),
            new("bt-hash-check-seed", "做种前哈希校验 (bt-hash-check-seed)", "若文件已存在则先校验再做种", Aria2OptionKind.Bool, "true"),
            new("bt-seed-unverified", "直接做种不校验 (bt-seed-unverified)", "跳过哈希校验直接开始做种", Aria2OptionKind.Bool, "false"),
            new("bt-save-metadata", "保存种子元数据 (bt-save-metadata)", "将磁力链接解析出的元数据保存为 .torrent 文件", Aria2OptionKind.Bool, "false"),
            new("bt-load-saved-metadata", "加载已保存元数据 (bt-load-saved-metadata)", "自动加载之前保存的 .torrent 元数据", Aria2OptionKind.Bool, "false"),
            new("bt-metadata-only", "仅下载元数据 (bt-metadata-only)", "获取种子元数据后停止下载文件", Aria2OptionKind.Bool, "false"),
            new("bt-require-crypto", "要求协议加密 (bt-require-crypto)", "仅接受启用加密的 BT 连接", Aria2OptionKind.Bool, "false"),
            new("bt-force-encryption", "强制完全加密 (bt-force-encryption)", "强制对所有 BT 握手和负载加密", Aria2OptionKind.Bool, "false"),
            new("bt-min-crypto-level", "最低加密等级 (bt-min-crypto-level)", "明文头部或 RC4 完整加密", Aria2OptionKind.Choice, "plain", Choices: ["plain", "arc4"]),
            new("bt-prioritize-piece", "优先下载头尾分片 (bt-prioritize-piece)", "例如 head,tail 方便视频边下边播", Aria2OptionKind.Text, ""),
            new("bt-detach-seed-only", "从活动队列分离纯做种任务 (bt-detach-seed-only)", "纯做种任务不占用最大同时下载数配额", Aria2OptionKind.Bool, "false"),
            new("bt-max-open-files", "BT 最大同时打开文件数 (bt-max-open-files)", "全局打开文件句柄数上限", Aria2OptionKind.Number, "100", Min: 1, Max: 10000),
            new("bt-external-ip", "对外通告 IP (bt-external-ip)", "向 Tracker 通告的公网 IP 地址", Aria2OptionKind.Text, ""),
            new("bt-tracker-connect-timeout", "Tracker 连接超时 (bt-tracker-connect-timeout)", "连接 Tracker 的超时秒数", Aria2OptionKind.Number, "60", Min: 1, Max: 600),
            new("bt-tracker-interval", "Tracker 刷新间隔 (bt-tracker-interval)", "向 Tracker 请求节点的时间间隔（秒，0 为由服务端决定）", Aria2OptionKind.Number, "0", Min: 0, Max: 86400),
            new("bt-tracker-timeout", "Tracker 响应超时 (bt-tracker-timeout)", "等待 Tracker 响应的秒数", Aria2OptionKind.Number, "60", Min: 1, Max: 600),
            new("bt-tracker", "附加 Tracker 列表 (bt-tracker)", "逗号或换行分隔的额外 Tracker URL", Aria2OptionKind.Multiline, ""),
            new("bt-exclude-tracker", "排除 Tracker 列表 (bt-exclude-tracker)", "逗号分隔的要屏蔽的 Tracker URL（* 表示屏蔽全部）", Aria2OptionKind.Text, ""),
            new("follow-torrent", "自动解析下载的种子 (follow-torrent)", "下载完成后自动把 .torrent 加入下载队列", Aria2OptionKind.Choice, "true", Choices: ["true", "false", "mem"]),
            new("peer-id-prefix", "Peer ID 前缀 (peer-id-prefix)", "自定义 BT 客户端 Peer ID 前缀", Aria2OptionKind.Text, "A2-1-37-0-"),
            new("peer-agent", "Peer 客户端标识 (peer-agent)", "扩展握手中通告的客户端名称", Aria2OptionKind.Text, "aria2/1.37.0"),
            new("dht-file-path", "IPv4 DHT 路由表路径 (dht-file-path)", "IPv4 DHT 节点缓存文件路径", Aria2OptionKind.Text, "", RequiresRestart: true),
            new("dht-file-path6", "IPv6 DHT 路由表路径 (dht-file-path6)", "IPv6 DHT 节点缓存文件路径", Aria2OptionKind.Text, "", RequiresRestart: true),
            new("dht-message-timeout", "DHT 消息超时 (dht-message-timeout)", "DHT UDP 消息超时秒数", Aria2OptionKind.Number, "10", Min: 1, Max: 120),
            new("bt-enable-hook-after-hash-check", "校验后触发钩子 (bt-enable-hook-after-hash-check)", "哈希校验完成后允许触发 BT 下载完成事件", Aria2OptionKind.Bool, "true")
        ],
        Aria2SettingsSection.Metalink =>
        [
            new("follow-metalink", "自动解析 Metalink (follow-metalink)", "下载完成后自动把 .metalink/.meta4 加入队列", Aria2OptionKind.Choice, "true", Choices: ["true", "false", "mem"]),
            new("metalink-base-uri", "基准 URI (metalink-base-uri)", "解析 Metalink 相对路径时使用的基准 URI", Aria2OptionKind.Text, ""),
            new("metalink-language", "首选语言 (metalink-language)", "优先选择的资源语言代码", Aria2OptionKind.Text, ""),
            new("metalink-location", "首选地理位置 (metalink-location)", "优先选择的镜像国家/地区代码（如 cn, us）", Aria2OptionKind.Text, ""),
            new("metalink-os", "首选操作系统 (metalink-os)", "优先选择的操作系统标识", Aria2OptionKind.Text, ""),
            new("metalink-version", "首选版本号 (metalink-version)", "优先选择的软件版本号", Aria2OptionKind.Text, ""),
            new("metalink-preferred-protocol", "首选下载协议 (metalink-preferred-protocol)", "Metalink 多协议优先顺序", Aria2OptionKind.Choice, "none", Choices: ["http", "https", "ftp", "none"]),
            new("metalink-enable-unique-protocol", "仅使用首选协议 (metalink-enable-unique-protocol)", "开启后只通过首选协议获取链接", Aria2OptionKind.Bool, "true")
        ],
        Aria2SettingsSection.Rpc =>
        [
            new("rpc-listen-port", "首选 RPC 监听端口 (rpc-listen-port)", "本机 WebSocket JSON-RPC 端口（修改后将重启引擎）", Aria2OptionKind.Number, "6800", RequiresRestart: true, Min: 1024, Max: 65535),
            new("rpc-secret", "RPC 认证密钥 (rpc-secret)", "JSON-RPC token 密钥（修改后将重启引擎）", Aria2OptionKind.Text, "fluentaria-local", RequiresRestart: true),
            new("rpc-allow-origin-all", "允许跨域访问 (rpc-allow-origin-all)", "添加 Access-Control-Allow-Origin: *", Aria2OptionKind.Bool, "true", RequiresRestart: true),
            new("rpc-listen-all", "监听所有网卡 (rpc-listen-all)", "默认仅监听 127.0.0.1 本机回环接口（建议保持关闭）", Aria2OptionKind.Bool, "false", RequiresRestart: true),
            new("rpc-max-request-size", "最大 RPC 请求体积 (rpc-max-request-size)", "单次 JSON-RPC 请求体大小上限", Aria2OptionKind.Text, "2M", RequiresRestart: true),
            new("rpc-save-upload-metadata", "保存上传的种子/Metalink (rpc-save-upload-metadata)", "通过 RPC 添加的种子或 Metalink 是否落盘保存", Aria2OptionKind.Bool, "true", RequiresRestart: true),
            new("rpc-secure", "启用 RPC TLS 加密 (rpc-secure)", "对本机回环 RPC 启用 SSL/TLS（需要证书配置）", Aria2OptionKind.Bool, "false", RequiresRestart: true)
        ],
        Aria2SettingsSection.Advanced =>
        [
            new("allow-overwrite", "允许覆盖已有文件 (allow-overwrite)", "若同名文件存在则直接覆盖", Aria2OptionKind.Bool, "false"),
            new("auto-file-renaming", "自动重命名冲突文件 (auto-file-renaming)", "若文件已存在则在文件名后追加序号", Aria2OptionKind.Bool, "true"),
            new("allow-piece-length-change", "允许变更分片长度 (allow-piece-length-change)", "断点续传时允许分片长度与控制文件不同", Aria2OptionKind.Bool, "false"),
            new("always-resume", "始终尝试断点续传 (always-resume)", "若服务器不支持 Range 则由 max-resume-failure-tries 控制", Aria2OptionKind.Bool, "true"),
            new("max-resume-failure-tries", "续传失败回退阈值 (max-resume-failure-tries)", "续传失败多少次后从头下载（0 表示跳过）", Aria2OptionKind.Number, "0", Min: 0, Max: 100),
            new("conditional-get", "条件 GET 下载 (conditional-get)", "仅当远程文件更新时才下载", Aria2OptionKind.Bool, "false"),
            new("file-allocation", "文件预分配方式 (file-allocation)", "磁盘空间预分配方式（NTFS 推荐 prealloc 或 falloc）", Aria2OptionKind.Choice, "prealloc", RequiresRestart: true, Choices: ["none", "prealloc", "trunc", "falloc"]),
            new("no-file-allocation-limit", "跳过预分配文件大小阈值 (no-file-allocation-limit)", "小于此大小的文件不做预分配", Aria2OptionKind.Text, "5M", RequiresRestart: true),
            new("disk-cache", "磁盘缓存大小 (disk-cache)", "减少磁盘随机 I/O（如 16M、64M，0 表示禁用）", Aria2OptionKind.Text, "16M", RequiresRestart: true),
            new("enable-mmap", "启用内存映射 (enable-mmap)", "使用 mmap 映射下载文件到内存", Aria2OptionKind.Bool, "false", RequiresRestart: true),
            new("max-mmap-limit", "mmap 最大文件大小限制 (max-mmap-limit)", "超过此大小的文件不使用 mmap", Aria2OptionKind.Text, "9223372036854775807"),
            new("disable-ipv6", "禁用 IPv6 (disable-ipv6)", "强制仅使用 IPv4 网络（修改后将重启引擎）", Aria2OptionKind.Bool, "false", RequiresRestart: true),
            new("async-dns", "启用异步 DNS 解析 (async-dns)", "使用 c-ares 异步解析域名", Aria2OptionKind.Bool, "true", RequiresRestart: true),
            new("optimize-concurrent-downloads", "动态优化并发数 (optimize-concurrent-downloads)", "根据可用带宽自动调整同时下载任务数", Aria2OptionKind.Bool, "false"),
            new("piece-length", "HTTP 分片长度 (piece-length)", "HTTP/FTP 默认分片块大小", Aria2OptionKind.Text, "1M"),
            new("realtime-chunk-checksum", "实时块校验 (realtime-chunk-checksum)", "下载过程中实时验证分片校验和", Aria2OptionKind.Bool, "true"),
            new("force-save", "强制保存已完成任务到会话 (force-save)", "在会话文件中保留已完成或出错的任务", Aria2OptionKind.Bool, "false"),
            new("save-not-found", "保存 404 未找到任务 (save-not-found)", "保存因文件未找到而失败的任务到会话", Aria2OptionKind.Bool, "true"),
            new("keep-unfinished-download-result", "保留未完成任务结果 (keep-unfinished-download-result)", "保留等待/错误任务的下载记录", Aria2OptionKind.Bool, "true"),
            new("max-download-result", "内存中最大结果数 (max-download-result)", "tellStopped 最多保留的已停止任务条数", Aria2OptionKind.Number, "1000", Min: 1, Max: 100000),
            new("download-result", "下载结果输出策略 (download-result)", "控制退出时下载结果摘要显示模式", Aria2OptionKind.Choice, "default", Choices: ["default", "full", "hide"]),
            new("remove-control-file", "退出时移除控制文件 (remove-control-file)", "在任务停止或移除前删除 .aria2 控制文件", Aria2OptionKind.Bool, "false"),
            new("content-disposition-default-utf8", "Content-Disposition 默认 UTF-8 (content-disposition-default-utf8)", "处理未标注编码的响应头文件名时使用 UTF-8", Aria2OptionKind.Bool, "false"),
            new("parameterized-uri", "启用参数化 URI (parameterized-uri)", "支持 {a,b,c} 或 [1-10] 批量展开链接", Aria2OptionKind.Bool, "false"),
            new("deferred-input", "延迟读取输入文件 (deferred-input)", "需要时再从会话文件读取任务以降低启动内存", Aria2OptionKind.Bool, "false"),
            new("auto-save-interval", "自动保存控制文件间隔 (auto-save-interval)", "每隔多少秒保存一次 .aria2 进度文件", Aria2OptionKind.Number, "60", Min: 0, Max: 3600),
            new("console-log-level", "控制台日志级别 (console-log-level)", "Aria2 日志输出详细程度", Aria2OptionKind.Choice, "notice", Choices: ["debug", "info", "notice", "warn", "error"]),
            new("dscp", "QoS DSCP 值 (dscp)", "设置出站数据包的 DSCP 优先级标记", Aria2OptionKind.Number, "0", Min: 0, Max: 63),
            new("socket-recv-buffer-size", "Socket 接收缓冲区 (socket-recv-buffer-size)", "SO_RCVBUF 大小（0 为使用系统默认）", Aria2OptionKind.Number, "0", Min: 0, Max: 16777216),
            new("min-tls-version", "最低 TLS 版本 (min-tls-version)", "HTTPS 最低允许的 TLS 协议版本", Aria2OptionKind.Choice, "TLSv1.2", RequiresRestart: true, Choices: ["TLSv1.1", "TLSv1.2", "TLSv1.3"]),
            new("event-poll", "事件轮询后端 (event-poll)", "Aria2 内部 I/O 多路复用方式", Aria2OptionKind.Choice, "select", RequiresRestart: true, Choices: ["select"]),
            new("conf-path", "配置文件路径 (conf-path)", "托管引擎使用的 aria2.conf 路径", Aria2OptionKind.Text, "", RequiresRestart: true, IsReadOnly: true),
            new("save-session", "会话保存路径 (save-session)", "托管引擎使用的 aria2.session 路径", Aria2OptionKind.Text, "", RequiresRestart: true, IsReadOnly: true),
            new("show-console-readout", "控制台进度输出 (show-console-readout)", "后台运行时是否输出实时进度行", Aria2OptionKind.Bool, "false"),
            new("truncate-console-readout", "截断过长控制台输出 (truncate-console-readout)", "限制控制台单行宽度", Aria2OptionKind.Bool, "true"),
            new("human-readable", "易读单位显示 (human-readable)", "使用 K / M 格式化大小与速度", Aria2OptionKind.Bool, "true"),
            new("enable-color", "彩色终端输出 (enable-color)", "终端日志是否输出 ANSI 颜色", Aria2OptionKind.Bool, "false"),
            new("show-files", "打印种子文件列表 (show-files)", "CLI 模式下显示文件清单", Aria2OptionKind.Bool, "false"),
            new("daemon", "守护进程模式 (daemon)", "Windows 托管模式下固定关闭", Aria2OptionKind.Bool, "false", RequiresRestart: true, IsReadOnly: true),
            new("rlimit-nofile", "最大文件描述符限制 (rlimit-nofile)", "POSIX 参数（Windows 下保留只读）", Aria2OptionKind.Text, "", RequiresRestart: true, IsReadOnly: true),
            new("stop", "定时停止秒数 (stop)", "运行指定秒数后自动停止（0 为不停止）", Aria2OptionKind.Number, "0", Min: 0, Max: 999999),
            new("stop-with-process", "跟随父进程 PID 退出 (stop-with-process)", "由 Job Object 托管，无需手动设置", Aria2OptionKind.Text, "", IsReadOnly: true),
            new("gid", "自定义 GID (gid)", "全局默认留空由引擎自动分配", Aria2OptionKind.Text, "", IsReadOnly: true),
            new("no-conf", "忽略配置文件 (no-conf)", "托管模式下固定关闭", Aria2OptionKind.Bool, "false", IsReadOnly: true),
            new("help", "帮助标记 (help)", "CLI 标志（UI 中只读）", Aria2OptionKind.Text, "", IsReadOnly: true)
        ],
        _ => []
    };
}
