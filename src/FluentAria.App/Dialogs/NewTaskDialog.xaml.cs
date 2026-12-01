using FluentAria.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FluentAria.App.Dialogs;

public sealed partial class NewTaskDialog : ContentDialog
{
    public NewTaskViewModel ViewModel { get; }

    public ElementTheme DialogTheme =>
        App.Current.MainWindow?.Content is FrameworkElement fe ? fe.ActualTheme : ElementTheme.Default;

    public NewTaskDialog(IReadOnlyList<string>? initialPayloads = null)
    {
        ViewModel = App.Services.GetRequiredService<NewTaskViewModel>();
        InitializeComponent();

        if (initialPayloads is { Count: > 0 })
        {
            ViewModel.LoadInitialPayloads(initialPayloads);
        }

        UpdateModePanels();
    }

    private void OnModeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateModePanels();
    }

    private void UpdateModePanels()
    {
        if (UriModePanel is null || TorrentModePanel is null) return;
        var isTorrent = ViewModel.ModeIndex == 1;
        UriModePanel.Visibility = isTorrent ? Visibility.Collapsed : Visibility.Visible;
        TorrentModePanel.Visibility = isTorrent ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnBrowseTorrentClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.Downloads
        };
        picker.FileTypeFilter.Add(".torrent");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.LoadTorrentFile(file.Path);
        }
    }

    private async void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.Downloads
        };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            ViewModel.DownloadDirectory = folder.Path;
        }
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            IsPrimaryButtonEnabled = false;
            var ok = await ViewModel.SubmitAsync();
            if (!ok)
            {
                args.Cancel = true;
            }
        }
        finally
        {
            IsPrimaryButtonEnabled = true;
            deferral.Complete();
        }
    }
}
