using FluentAria.App.Dialogs;
using FluentAria.App.ViewModels;
using FluentAria.Core.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FluentAria.App.Views;

public sealed partial class NewTaskPage : Page
{
    private readonly ISettingsStore _settingsStore;
    private readonly MainViewModel _mainViewModel;

    public NewTaskViewModel ViewModel { get; }

    public NewTaskPage()
    {
        ViewModel = App.Services.GetRequiredService<NewTaskViewModel>();
        _settingsStore = App.Services.GetRequiredService<ISettingsStore>();
        _mainViewModel = App.Services.GetRequiredService<MainViewModel>();
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ModeSegmented.SelectedIndex = Math.Max(0, ViewModel.ModeIndex);
        OptionCatSegmented.SelectedIndex = Math.Max(0, ViewModel.OptionCategoryIndex);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is IReadOnlyList<string> payloads && payloads.Count > 0)
        {
            ApplyPayloads(payloads);
        }
    }

    public void ApplyPayloads(IReadOnlyList<string> payloads)
    {
        ViewModel.LoadInitialPayloads(payloads);
        if (ModeSegmented is not null)
            ModeSegmented.SelectedIndex = Math.Max(0, ViewModel.ModeIndex);
    }

    private async void OnBrowseTorrentClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add(".torrent");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.LoadTorrentFile(file.Path);
            ViewModel.ModeIndex = 1;
        }
    }

    private async void OnBrowseMetalinkClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add(".metalink");
        picker.FileTypeFilter.Add(".meta4");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.LoadMetalinkFile(file.Path);
            ViewModel.ModeIndex = 2;
        }
    }

    private async void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
            ViewModel.DownloadDirectory = folder.Path;
    }

    private async void OnDownloadNowClick(object sender, RoutedEventArgs e)
        => await SubmitAsync(pauseAfterAdd: false);

    private async void OnDownloadLaterClick(object sender, RoutedEventArgs e)
        => await SubmitAsync(pauseAfterAdd: true);

    private async Task SubmitAsync(bool pauseAfterAdd)
    {
        var (ok, paused) = await ViewModel.SubmitAsync(pauseAfterAdd);
        if (ok && _settingsStore.Current.NavigateToDownloadingAfterCreate)
        {
            _mainViewModel.NavigateTo(paused ? AppNavigationSection.Waiting : AppNavigationSection.Downloading);
        }
    }

    private async void OnExportCommandClick(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var preview = ViewModel.BuildCommandPreview();
        var dialog = new CommandPreviewDialog(preview) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
    }
}
