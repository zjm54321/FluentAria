using FluentAria.Core.Contracts;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.UI.Shell;

namespace FluentAria.Core.SystemIntegration;

public sealed class FileProtocolAssociationService : IFileProtocolAssociationService
{
    private const string Classes = @"Software\Classes\";
    public bool IsTorrentAssociated() => IsFileAssociated(".torrent", "FluentAria.Torrent");
    public bool IsMetalinkAssociated() => IsFileAssociated(".metalink", "FluentAria.Metalink");
    public bool IsMagnetAssociated() => IsProtocolAssociated("magnet");
    public bool IsEd2kAssociated() => IsProtocolAssociated("ed2k");

    private static bool IsFileAssociated(string extension, string progId)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Classes + extension);
        return string.Equals(key?.GetValue("") as string, progId, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProtocolAssociated(string protocol)
    {
        using var protocolKey = Registry.CurrentUser.OpenSubKey(Classes + protocol);
        using var key = Registry.CurrentUser.OpenSubKey(Classes + protocol + @"\shell\open\command");
        return protocolKey?.GetValue("FluentAriaOwner") as string == "FluentAria"
            && key?.GetValue("") is string command && !string.IsNullOrWhiteSpace(command);
    }

    public unsafe void ApplyAssociations(string executablePath, bool torrent, bool magnet, bool ed2k)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        var path = Path.GetFullPath(executablePath);
        var command = $"\"{path}\" \"%1\"";
        SetFileAssociation(".torrent", "FluentAria.Torrent", "BitTorrent 文件", command, path, torrent);
        SetFileAssociation(".metalink", "FluentAria.Metalink", "Metalink 文件", command, path, torrent);
        SetFileAssociation(".meta4", "FluentAria.Metalink", "Metalink 文件", command, path, torrent);
        SetProtocol("magnet", "Magnet", command, magnet);
        SetProtocol("ed2k", "ED2K", command, ed2k);
        PInvoke.SHChangeNotify(SHCNE_ID.SHCNE_ASSOCCHANGED, SHCNF_FLAGS.SHCNF_IDLIST, null, null);
    }

    private static void SetFileAssociation(string extension, string progId, string description, string command, string executablePath, bool enabled)
    {
        if (enabled)
        {
            using (var extensionKey = Registry.CurrentUser.CreateSubKey(Classes + extension)) extensionKey.SetValue("", progId);
            using (var progIdKey = Registry.CurrentUser.CreateSubKey(Classes + progId)) progIdKey.SetValue("", description);
            using (var icon = Registry.CurrentUser.CreateSubKey(Classes + progId + @"\DefaultIcon")) icon.SetValue("", $"\"{executablePath}\",0");
            using var open = Registry.CurrentUser.CreateSubKey(Classes + progId + @"\shell\open\command");
            open.SetValue("", command);
        }
        else
        {
            using var extensionKey = Registry.CurrentUser.OpenSubKey(Classes + extension, writable: true);
            if (string.Equals(extensionKey?.GetValue("") as string, progId, StringComparison.OrdinalIgnoreCase))
                extensionKey!.DeleteValue("", throwOnMissingValue: false);
            Registry.CurrentUser.DeleteSubKeyTree(Classes + progId, throwOnMissingSubKey: false);
        }
    }

    private static void SetProtocol(string protocol, string description, string command, bool enabled)
    {
        if (enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Classes + protocol))
            {
                key.SetValue("", "URL:" + description + " Protocol");
                key.SetValue("URL Protocol", "");
                key.SetValue("FluentAriaOwner", "FluentAria");
            }
            using var open = Registry.CurrentUser.CreateSubKey(Classes + protocol + @"\shell\open\command");
            open.SetValue("", command);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(Classes + protocol);
            var owned = key?.GetValue("FluentAriaOwner") as string == "FluentAria";
            key?.Dispose();
            if (owned) Registry.CurrentUser.DeleteSubKeyTree(Classes + protocol, throwOnMissingSubKey: false);
        }
    }
}
