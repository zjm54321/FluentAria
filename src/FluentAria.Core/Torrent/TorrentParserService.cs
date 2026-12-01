using BencodeNET.Parsing;
using FluentAria.Core.Contracts;
using FluentAria.Core.Models;

namespace FluentAria.Core.Torrent;

public sealed class TorrentParserService : ITorrentParserService
{
    public TorrentMetadata ParseFile(string filePath) => ParseBytes(File.ReadAllBytes(filePath));

    public TorrentMetadata ParseBytes(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var torrent = new BencodeParser().Parse<BencodeNET.Torrents.Torrent>(bytes);
        var files = torrent.File is { } single
            ? new[] { new TorrentFileEntry(1, single.FileNameUtf8 ?? single.FileName, single.FileSize) }
            : torrent.Files.Select((file, index) => new TorrentFileEntry(index + 1,
                Path.Combine(torrent.DisplayNameUtf8 ?? torrent.DisplayName, Path.Combine((file.PathUtf8 ?? file.Path).ToArray())), file.FileSize)).ToArray();
        return new TorrentMetadata(torrent.DisplayNameUtf8 ?? torrent.DisplayName,
            (torrent.OriginalInfoHash ?? torrent.GetInfoHash()).ToLowerInvariant(), torrent.TotalSize,
            torrent.Comment, files, torrent.Trackers.SelectMany(tier => tier).Distinct(StringComparer.Ordinal).ToArray());
    }
}
