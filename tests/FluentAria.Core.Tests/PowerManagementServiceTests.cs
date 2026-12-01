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
        service.UpdateDownloadActivity(true, true);
        Assert.True(service.IsKeepingAwake);
        service.UpdateDownloadActivity(true, true);
        service.UpdateDownloadActivity(false, true);
        Assert.False(service.IsKeepingAwake);
        Assert.Equal(new[] { true, false }, changes);
    }

    [Fact]
    public async Task OwnsExecutionStateOnOneThreadAcrossCallerThreadsAndReleasesOnDispose()
    {
        var service = new PowerManagementService();
        await Task.Run(() => service.UpdateDownloadActivity(true, true));
        Assert.True(service.IsKeepingAwake);
        await Task.Run(service.Dispose);
        Assert.False(service.IsKeepingAwake);
        service.Dispose();
        Assert.Throws<ObjectDisposedException>(() => service.UpdateDownloadActivity(true, true));
    }
}
