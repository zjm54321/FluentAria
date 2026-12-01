using FluentAria.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FluentAria.App.Views;

public sealed partial class AppSettingsPage : Page
{
    public AppSettingsViewModel ViewModel { get; }

    public AppSettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<AppSettingsViewModel>();
        InitializeComponent();
    }

    private async void OnPickSoundFileClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.MusicLibrary
        };
        picker.FileTypeFilter.Add(".wav");
        picker.FileTypeFilter.Add(".mp3");
        picker.FileTypeFilter.Add(".m4a");
        picker.FileTypeFilter.Add(".wma");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.SetCustomSoundFile(file.Path);
        }
    }
}
