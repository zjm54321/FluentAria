using System.Runtime.InteropServices;
using FluentAria.App.Contracts;
using FluentAria.Core.Models;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace FluentAria.App.Services;

public sealed class NotificationAndSoundService : INotificationAndSoundService
{
    private DispatcherQueue? _dispatcher;
    private MediaPlayer? _player;
    private bool _registered;
    private bool _subscribed;
    private bool _disposed;

    public void Initialize()
    {
        if (_disposed || _registered) return;
        _dispatcher ??= DispatcherQueue.GetForCurrentThread();
        try
        {
            if (!AppNotificationManager.IsSupported()) return;
            AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
            _subscribed = true;
            if (HasPackageIdentity()) AppNotificationManager.Default.Register();
            else AppNotificationManager.Default.Register("FluentAria",
                new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon", "app-48.png")));
            _registered = true;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Windows notification registration is unavailable");
            if (_subscribed)
            {
                AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
                _subscribed = false;
            }
        }
    }

    private static bool HasPackageIdentity()
    {
        try { _ = Windows.ApplicationModel.Package.Current.Id; return true; }
        catch { return false; }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
        => Dispatch(() => App.Current.MainWindow?.ShowAndActivate());

    public void NotifyDownloadCompleted(string title, string? filePath, AppSettings settings)
    {
        if (_disposed) return;
        if (settings.EnableToastNotifications) ShowNotification("下载已完成", title, filePath);
        if (settings.EnableCompletionSound) PlayTestSound(settings);
    }

    public void NotifyDownloadFailed(string title, string? errorMessage, AppSettings settings)
    {
        if (_disposed) return;
        if (settings.EnableToastNotifications) ShowNotification("下载失败", title, errorMessage);
    }

    private void ShowNotification(string heading, string title, string? details)
    {
        if (_disposed || !_registered) return;
        try
        {
            var builder = new AppNotificationBuilder().AddText(heading).AddText(title).MuteAudio();
            if (!string.IsNullOrWhiteSpace(details)) builder.AddText(details);
            AppNotificationManager.Default.Show(builder.BuildNotification());
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to show download notification");
        }
    }

    public void PlayTestSound(AppSettings settings) => Dispatch(() =>
    {
        if (_disposed) return;
        try
        {
            string? path = settings.CompletionSoundMode == CompletionSoundMode.CustomFile
                && File.Exists(settings.CustomSoundPath) ? settings.CustomSoundPath : null;
            var mediaDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
            path ??= new[] { "Windows Notify System Generic.wav", "Windows Notify Messaging.wav" }
                .Select(name => Path.Combine(mediaDirectory, name)).FirstOrDefault(File.Exists);
            if (path is null)
            {
                PlayAsterisk();
                return;
            }
            _player?.Dispose();
            _player = new MediaPlayer { Source = MediaSource.CreateFromUri(new Uri(Path.GetFullPath(path))) };
            _player.MediaFailed += OnMediaFailed;
            _player.Play();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to play configured completion sound");
            PlayAsterisk();
        }
    });

    private void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        Serilog.Log.Debug("Completion sound failed: {Error}", args.ErrorMessage);
        if (!_disposed) PlayAsterisk();
    }

    // Same system alias used by System.Media.SystemSounds.Asterisk, without adding
    // System.Windows.Extensions or a Windows Forms dependency to this WinUI app.
    private static void PlayAsterisk() => PlaySound("SystemAsterisk", IntPtr.Zero, 0x00010000 | 0x0001 | 0x0002);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string sound, IntPtr module, uint flags);

    private void Dispatch(Action action)
    {
        if (_disposed) return;
        if (_dispatcher is null || _dispatcher.HasThreadAccess) action();
        else _dispatcher.TryEnqueue(() => { if (!_disposed) action(); });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_subscribed)
        {
            try { AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked; }
            catch (Exception ex) { Serilog.Log.Debug(ex, "Unable to detach notification activation"); }
            _subscribed = false;
        }
        if (_registered)
        {
            try { AppNotificationManager.Default.Unregister(); }
            catch (Exception ex) { Serilog.Log.Debug(ex, "Unable to unregister notifications"); }
            _registered = false;
        }
        _player?.Dispose();
        _player = null;
    }
}
