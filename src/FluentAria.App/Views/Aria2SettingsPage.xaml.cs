using FluentAria.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FluentAria.App.Views;

public sealed partial class Aria2SettingsPage : Page
{
    public Aria2SettingsViewModel ViewModel { get; }

    public Aria2SettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<Aria2SettingsViewModel>();
        InitializeComponent();
    }

    public InfoBarSeverity GetSeverity(bool isError) => isError ? InfoBarSeverity.Error : InfoBarSeverity.Success;

    private async void OnPickDownloadDirectoryClick(object sender, RoutedEventArgs e)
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

    private async void OnPickConfFileClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        picker.FileTypeFilter.Add(".conf");
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.ImportFromFile(file.Path);
        }
    }
}
