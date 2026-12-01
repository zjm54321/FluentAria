using FluentAria.Core.Models;
using Xunit;

namespace FluentAria.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void TaskItem_ComputesTitleAndProgress()
    {
        var item = new Aria2TaskItem(
            Gid: "abc123",
            Status: DownloadTaskStatus.Active,
            TotalLength: 1000,
            CompletedLength: 250,
            UploadLength: 0,
            DownloadSpeed: 50,
            UploadSpeed: 0,
            Connections: 4,
            NumSeeders: 0,
            PieceLength: 1024,
            NumPieces: 1,
            Bitfield: null,
            InfoHash: null,
            Dir: @"D:\Download",
            ErrorCode: null,
            ErrorMessage: null,
            Bittorrent: null,
            Files: [new Aria2FileInfo(1, @"D:\Download\ubuntu.iso", 1000, 250, true, [])],
            FollowedBy: [],
            BelongsTo: null);

        Assert.Equal("ubuntu.iso", item.Title);
        Assert.Equal(0.25, item.ProgressRatio, 3);
        Assert.Equal(15, item.EtaSeconds);
    }
}
