using FluentAria.Core.SystemIntegration;
using Xunit;

namespace FluentAria.Core.Tests;

public sealed class PowerManagementServiceTests
{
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
}
