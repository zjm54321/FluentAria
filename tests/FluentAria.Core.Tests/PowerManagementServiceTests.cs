using FluentAria.Core.Models;
using FluentAria.Core.SystemIntegration;
using Xunit;

namespace FluentAria.Core.Tests;

public sealed class PowerManagementServiceTests
{
    private static Aria2TaskItem MakeTask(
        string gid,
        DownloadTaskStatus status,
        long total = 1000,
        long completed = 500,
        bool isBt = false,
        bool seeder = false) =>
        new(
            Gid: gid,
            Status: status,
            TotalLength: total,
            CompletedLength: completed,
            UploadLength: 0,
            DownloadSpeed: status == DownloadTaskStatus.Active && !seeder ? 1024 : 0,
            UploadSpeed: seeder ? 512 : 0,
            Connections: 4,
            NumSeeders: isBt ? 2 : 0,
            PieceLength: 16384,
            NumPieces: 1,
            Bitfield: null,
            InfoHash: isBt ? "0123456789abcdef0123456789abcdef01234567" : null,
            Dir: @"D:\Download",
            ErrorCode: null,
            ErrorMessage: null,
            Bittorrent: isBt ? new Aria2BittorrentInfo("Sample.Torrent", null, null, []) : null,
            Files: [],
            FollowedBy: [],
            BelongsTo: null,
            Seeder: seeder);
    [Fact]
    public void RequiresBothDownloadActivityAndSleepPrevention()
    {
        using var service = new PowerManagementService();
        var changes = new List<bool>();
        service.KeepAwakeChanged += (_, value) => changes.Add(value);
        service.UpdateDownloadActivity(false, true);
        service.UpdateDownloadActivity(true, false);
        Assert.False(service.IsKeepingAwake);
        Assert.Null(service.ActiveReason);
        service.UpdateDownloadActivity(true, true);
        Assert.True(service.IsKeepingAwake);
        Assert.NotNull(service.ActiveReason);
        service.UpdateDownloadActivity(true, true);
        service.UpdateDownloadActivity(false, true);
        Assert.False(service.IsKeepingAwake);
        Assert.Null(service.ActiveReason);
        Assert.Equal(new[] { true, false }, changes);
    }

    [Fact]
    public void WaitingDownloadsKeepAwakeAndReasonTracksCountsUntilIdle()
    {
        using var service = new PowerManagementService();
        var changes = new List<bool>();
        service.KeepAwakeChanged += (_, value) => changes.Add(value);
        service.UpdateDownloadActivity(0, 3, true);
        Assert.True(service.IsKeepingAwake);
        Assert.Equal("正在阻止系统休眠（0 个下载中 · 3 个排队）", service.ActiveReason);
        service.UpdateDownloadActivity(2, 1, true);
        Assert.Equal("正在阻止系统休眠（2 个下载中 · 1 个排队）", service.ActiveReason);
        Assert.Equal(new[] { true }, changes);
        service.UpdateDownloadActivity(0, 0, true);
        Assert.False(service.IsKeepingAwake);
        Assert.Null(service.ActiveReason);
        Assert.Equal(new[] { true, false }, changes);
        service.UpdateDownloadActivity(0, 1, true);
        Assert.True(service.IsKeepingAwake);
        service.UpdateDownloadActivity(1, 1, false);
        Assert.False(service.IsKeepingAwake);
        Assert.Null(service.ActiveReason);
    }

    [Fact]
    public async Task OwnsExecutionStateOnOneThreadAcrossCallerThreadsAndReleasesOnDispose()
    {
        var service = new PowerManagementService();
        await Task.Run(() => service.UpdateDownloadActivity(true, true));
        Assert.True(service.IsKeepingAwake);
        await Task.Run(service.Dispose);
        Assert.False(service.IsKeepingAwake);
        Assert.Null(service.ActiveReason);
        service.Dispose();
        Assert.Throws<ObjectDisposedException>(() => service.UpdateDownloadActivity(true, true));
    }

    [Fact]
    public void PureSeedingAndPausedTasksDoNotKeepSystemAwake()
    {
        var btSeederFlag = MakeTask("seed1", DownloadTaskStatus.Active, total: 1000, completed: 400, isBt: true, seeder: true);
        var btCompleted = MakeTask("seed2", DownloadTaskStatus.Active, total: 1000, completed: 1000, isBt: true, seeder: false);
        var httpDownloading = MakeTask("dl1", DownloadTaskStatus.Active, total: 1000, completed: 500, isBt: false, seeder: false);
        var paused = MakeTask("pause1", DownloadTaskStatus.Paused, total: 1000, completed: 200);
        var queued = MakeTask("wait1", DownloadTaskStatus.Waiting, total: 1000, completed: 0);

        Assert.True(btSeederFlag.IsSeeding);
        Assert.True(btCompleted.IsSeeding);
        Assert.False(httpDownloading.IsSeeding);

        using var service = new PowerManagementService();

        // Only seeding + paused tasks -> must NOT block sleep
        var seedOnly = DownloadActivitySummary.From([btSeederFlag, btCompleted], [paused]);
        Assert.Equal(0, seedOnly.DownloadingCount);
        Assert.Equal(2, seedOnly.SeedingCount);
        Assert.Equal(0, seedOnly.QueuedWaitingCount);
        service.UpdateDownloadActivity(seedOnly.DownloadingCount, seedOnly.QueuedWaitingCount, true);
        Assert.False(service.IsKeepingAwake);
        Assert.Null(service.ActiveReason);

        // Active download + seeding -> must block sleep
        var mixed = DownloadActivitySummary.From([btSeederFlag, httpDownloading], [paused, queued]);
        Assert.Equal(1, mixed.DownloadingCount);
        Assert.Equal(1, mixed.SeedingCount);
        Assert.Equal(1, mixed.QueuedWaitingCount);
        service.UpdateDownloadActivity(mixed.DownloadingCount, mixed.QueuedWaitingCount, true);
        Assert.True(service.IsKeepingAwake);
        Assert.Equal("正在阻止系统休眠（1 个下载中 · 1 个排队）", service.ActiveReason);

        // Once download & queue clear and only seeding remains -> immediately release wake lock
        var backToSeedOnly = DownloadActivitySummary.From([btSeederFlag], []);
        service.UpdateDownloadActivity(backToSeedOnly.DownloadingCount, backToSeedOnly.QueuedWaitingCount, true);
        Assert.False(service.IsKeepingAwake);
        Assert.Null(service.ActiveReason);
    }
}
