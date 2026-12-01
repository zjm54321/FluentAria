using FluentAria.Core.Models;
using FluentAria.Core.Persistence;
using Xunit;

namespace FluentAria.Core.Tests;

public sealed class JsonSettingsStoreTests
{
    [Fact]
    public async Task MissingFileProvidesDefaultSettings()
    {
        using var directory = new TestDirectory();
        var store = new JsonSettingsStore(directory.File("settings.json"));
        var settings = await store.LoadAsync();
        Assert.Same(settings, store.Current);
        Assert.Equal(6800, settings.PreferredRpcPort);
        Assert.True(settings.AutoFallbackRpcPort);
    }

    [Fact]
    public async Task RoundTripsSettingsAndRaisesChangedOnlyAfterAtomicSave()
    {
        using var directory = new TestDirectory();
        var path = directory.File("nested/settings.json");
        var store = new JsonSettingsStore(path);
        var events = 0;
        var settings = new AppSettings { DownloadDirectory = @"D:\下载", RpcSecret = "secret", PreferredRpcPort = 16801, Theme = ThemePreference.Dark, DefaultSplit = 16, EnableDht = false };
        store.SettingsChanged += (_, saved) =>
        {
            Assert.Same(store.Current, saved);
            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".tmp"));
            events++;
        };
        await store.SaveAsync(settings);
        Assert.Same(settings, store.Current);
        Assert.Equal(1, events);
        var loaded = await new JsonSettingsStore(path).LoadAsync();
        Assert.Equal(settings.DownloadDirectory, loaded.DownloadDirectory);
        Assert.Equal("secret", loaded.RpcSecret);
        Assert.Equal(16801, loaded.PreferredRpcPort);
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(16, loaded.DefaultSplit);
        Assert.False(loaded.EnableDht);
        await store.SaveAsync(new AppSettings());
    }

    [Fact]
    public async Task CanceledSavePreservesExistingSettings()
    {
        using var directory = new TestDirectory();
        var path = directory.File("settings.json");
        var store = new JsonSettingsStore(path);
        await store.SaveAsync(new AppSettings { RpcSecret = "original" });
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(new AppSettings { RpcSecret = "replacement" }, cancellation.Token));
        Assert.Equal("original", (await new JsonSettingsStore(path).LoadAsync()).RpcSecret);
        Assert.False(File.Exists(path + ".tmp"));
    }
}
