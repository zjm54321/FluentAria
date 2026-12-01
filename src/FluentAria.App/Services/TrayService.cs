using CommunityToolkit.Mvvm.Input;
using FluentAria.App.Contracts;
using FluentAria.Core.Contracts;
using FluentAria.Core.Models;
using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using FluentSymbol = FluentIcons.Common.Symbol;
using FluentSymbolIcon = FluentIcons.WinUI.SymbolIcon;

namespace FluentAria.App.Services;

public sealed class TrayService(ISettingsStore settingsStore) : ITrayService
{
    private TaskbarIcon? _icon;
    private System.Drawing.Icon? _nativeIcon;
    private ToggleMenuFlyoutItem? _keepAwakeItem;
    private DispatcherQueue? _dispatcher;
    private bool _disposed;

    public void Initialize(IMainWindowController windowController)
    {
        if (_disposed || _icon is not null) return;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        if (_dispatcher is null || !_dispatcher.HasThreadAccess)
            throw new InvalidOperationException("The tray icon must be initialized on the UI thread.");

        var menu = new MenuFlyout();
        menu.Items.Add(CreateItem("显示主窗口", FluentSymbol.Home, windowController.ShowAndActivate));
        menu.Items.Add(CreateItem("新建下载任务", FluentSymbol.Add, () =>
        {
            windowController.ShowAndActivate();
            windowController.RequestNewTaskDialog();
        }));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateItem("全部开始", FluentSymbol.Play, windowController.ResumeAllDownloads));
        menu.Items.Add(CreateItem("全部暂停", FluentSymbol.Pause, windowController.PauseAllDownloads));
        _keepAwakeItem = new ToggleMenuFlyoutItem
        {
            Text = "防睡眠保活",
            Icon = new FluentSymbolIcon { Symbol = FluentSymbol.Power },
            IsChecked = settingsStore.Current.PreventSleepWhileDownloading,
            Command = new RelayCommand(windowController.TogglePreventSleep)
        };
        menu.Items.Add(_keepAwakeItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateItem("退出 FluentAria", FluentSymbol.ArrowExit, windowController.RequestExit));

        try
        {
            // Load the ICO directly; BitmapImage does not reliably decode ICO files.
            _nativeIcon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon", "app.ico"));
            _icon = new TaskbarIcon
            {
                Icon = _nativeIcon,
                ToolTipText = "FluentAria",
                ContextMenuMode = ContextMenuMode.PopupMenu,
                ContextFlyout = menu,
                NoLeftClickDelay = true,
                LeftClickCommand = new RelayCommand(windowController.ShowAndActivate)
            };
            _icon.ForceCreate(enablesEfficiencyMode: false);
            settingsStore.SettingsChanged += OnSettingsChanged;
            SyncKeepAwakeSetting();
        }
        catch
        {
            _icon?.Dispose();
            _icon = null;
            _nativeIcon?.Dispose();
            _nativeIcon = null;
            throw;
        }
    }

    private static MenuFlyoutItem CreateItem(string text, FluentSymbol symbol, Action action) => new()
    {
        Text = text,
        Icon = new FluentSymbolIcon { Symbol = symbol },
        // PopupMenu mode executes commands rather than WinUI Click handlers.
        Command = new RelayCommand(action)
    };

    private void SyncKeepAwakeSetting()
    {
        if (_keepAwakeItem is not null)
            _keepAwakeItem.IsChecked = settingsStore.Current.PreventSleepWhileDownloading;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => Dispatch(SyncKeepAwakeSetting);

    public void UpdateStatus(Aria2GlobalStat stat, bool isKeepingAwake) => Dispatch(() =>
    {
        if (_disposed || _icon is null) return;
        var text = $"FluentAria · ↓ {FormatSpeed(stat.DownloadSpeed)} · {stat.NumActive}/{stat.NumWaiting}"
            + (isKeepingAwake ? " · 防睡眠" : string.Empty);
        _icon.ToolTipText = text.Length >= 63 ? text[..62] : text;
        SyncKeepAwakeSetting();
    });

    private static string FormatSpeed(long speed)
    {
        double value = Math.Max(0, speed);
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s", "TB/s"];
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }

    private void Dispatch(Action action)
    {
        if (_disposed) return;
        if (_dispatcher is null || _dispatcher.HasThreadAccess) action();
        else _dispatcher.TryEnqueue(() => { if (!_disposed) action(); });
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_dispatcher is not null && !_dispatcher.HasThreadAccess)
        {
            _dispatcher.TryEnqueue(Dispose);
            return;
        }
        _disposed = true;
        settingsStore.SettingsChanged -= OnSettingsChanged;
        _icon?.Dispose();
        _icon = null;
        _nativeIcon?.Dispose();
        _nativeIcon = null;
        _keepAwakeItem = null;
    }
}
