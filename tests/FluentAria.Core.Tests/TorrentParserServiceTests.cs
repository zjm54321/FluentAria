using System.Security.Cryptography;
using BencodeNET.Objects;
using FluentAria.Core.Torrent;
using Xunit;

namespace FluentAria.Core.Tests;

public sealed class TorrentParserServiceTests
{
    [Fact]
    public void ParsesSingleFileAndOriginalInfoHash()
    {
        var info = CreateInfo("测试.iso");
        info.Add("length", 12345L);
        var bytes = CreateTorrent(info).EncodeAsBytes();
        var metadata = new TorrentParserService().ParseBytes(bytes);
        Assert.Equal("测试.iso", metadata.Name);
        Assert.Equal(12345, metadata.TotalSize);
        Assert.Equal(Convert.ToHexString(SHA1.HashData(info.EncodeAsBytes())).ToLowerInvariant(), metadata.InfoHash);
        var file = Assert.Single(metadata.Files);
        Assert.Equal(1, file.Index);
        Assert.Equal("测试.iso", file.RelativePath);
        Assert.Equal(12345, file.Size);
        Assert.True(file.IsSelected);
        Assert.Equal("Synthetic torrent", metadata.Comment);
        Assert.Equal(new[] { "https://tracker.example/announce", "udp://tracker.example:80" }, metadata.Trackers);
    }

    [Fact]
    public void ParsesMultipleFilesWithOneBasedIndicesAndRelativePaths()
    {
        var info = CreateInfo("Collection");
        var first = new BDictionary { ["length"] = new BNumber(10), ["path"] = new BList(new[] { "a.txt" }) };
        var second = new BDictionary { ["length"] = new BNumber(20), ["path"] = new BList(new[] { "子目录", "b.txt" }) };
        info["files"] = new BList(new IBObject[] { first, second });
        using var directory = new TestDirectory();
        var path = directory.File("multi.torrent");
        File.WriteAllBytes(path, CreateTorrent(info).EncodeAsBytes());
        var metadata = new TorrentParserService().ParseFile(path);
        Assert.Equal(30, metadata.TotalSize);
        Assert.Equal(Convert.ToHexString(SHA1.HashData(info.EncodeAsBytes())).ToLowerInvariant(), metadata.InfoHash);
        Assert.Collection(metadata.Files,
            file => { Assert.Equal(1, file.Index); Assert.Equal(System.IO.Path.Combine("Collection", "a.txt"), file.RelativePath); Assert.Equal(10, file.Size); },
            file => { Assert.Equal(2, file.Index); Assert.Equal(System.IO.Path.Combine("Collection", "子目录", "b.txt"), file.RelativePath); Assert.Equal(20, file.Size); });
    }

    [Fact]
    public void RejectsInvalidTorrent() => Assert.ThrowsAny<Exception>(() => new TorrentParserService().ParseBytes("not bencoded"u8.ToArray()));

    private static BDictionary CreateInfo(string name) => new()
    {
        ["name"] = new BString(name), ["piece length"] = new BNumber(16384), ["pieces"] = new BString(new byte[20])
    };

    private static BDictionary CreateTorrent(BDictionary info) => new()
    {
        ["info"] = info, ["announce"] = new BString("https://tracker.example/announce"),
        ["comment"] = new BString("Synthetic torrent"),
        ["announce-list"] = new BList(new IBObject[]
        {
            new BList(new[] { "https://tracker.example/announce" }),
            new BList(new[] { "udp://tracker.example:80", "https://tracker.example/announce" })
        })
    };
}
