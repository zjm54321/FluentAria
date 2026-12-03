using FluentAria.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FluentAria.App.Views;

public sealed partial class NewTaskDialog : ContentDialog
{
    private CommandApiPreview? _currentPreview;

    public NewTaskViewModel ViewModel { get; }
    public bool SubmittedSuccess { get; private set; }
    public bool SubmittedPaused { get; private set; }
    public string SubmittedMessage { get; private set; } = string.Empty;

    public ElementTheme DialogTheme =>
        App.Current.MainWindow?.Content is FrameworkElement fe ? fe.ActualTheme : ElementTheme.Default;

    public NewTaskDialog() : this(App.Services.GetRequiredService<NewTaskViewModel>())
    {
    }

    public NewTaskDialog(NewTaskViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public void ApplyPayloads(IReadOnlyList<string> payloads)
    {
        if (payloads.Count == 0) return;
        ViewModel.LoadInitialPayloads(payloads);
        if (ModeSegmented is not null)
            ModeSegmented.SelectedIndex = Math.Max(0, ViewModel.ModeIndex);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ModeSegmented.SelectedIndex = Math.Max(0, ViewModel.ModeIndex);
        OptionCatSegmented.SelectedIndex = Math.Max(0, ViewModel.OptionCategoryIndex);

        if (XamlRoot is not null && XamlRoot.Size.Height > 0)
        {
            BodyScrollViewer.MaxHeight = Math.Clamp(XamlRoot.Size.Height - 210, 260, 560);
        }

        if (ViewModel.IsUriMode)
        {
            UriInputBox.Focus(FocusState.Programmatic);
        }
    }

    private void OnErrorInfoBarClosed(InfoBar sender, object args)
    {
        ViewModel.ErrorMessage = string.Empty;
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        => await HandleSubmitAsync(args, pauseAfterAdd: false);

    private async void OnSecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        => await HandleSubmitAsync(args, pauseAfterAdd: true);

    private async Task HandleSubmitAsync(ContentDialogButtonClickEventArgs args, bool pauseAfterAdd)
    {
        var deferral = args.GetDeferral();
        try
        {
            var (ok, paused) = await ViewModel.SubmitAsync(pauseAfterAdd);
            if (!ok)
            {
                args.Cancel = true;
                BodyScrollViewer.ChangeView(null, 0, null);
                return;
            }

            SubmittedSuccess = true;
            SubmittedPaused = paused;
            SubmittedMessage = ViewModel.SuccessMessage;
        }
        finally
        {
            deferral.Complete();
        }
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
            ModeSegmented.SelectedIndex = 1;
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
            ModeSegmented.SelectedIndex = 2;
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

    private void OnExportFlyoutOpening(object sender, object e)
    {
        _currentPreview = ViewModel.BuildCommandPreview();
        UpdateExportPreviewText();
    }

    private void OnExportFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateExportPreviewText();
    }

    private void UpdateExportPreviewText()
    {
        if (ExportPreviewBox is null || _currentPreview is null) return;
        ExportPreviewBox.Text = ExportFormatSegmented.SelectedIndex switch
        {
            1 => _currentPreview.CurlCommand,
            2 => _currentPreview.JsonRpcPayload,
            _ => _currentPreview.CliCommand
        };
    }

    private void OnCopyPreviewCommandClick(object sender, RoutedEventArgs e)
    {
        if (ExportPreviewBox is null || string.IsNullOrEmpty(ExportPreviewBox.Text)) return;
        var dp = new DataPackage();
        dp.SetText(ExportPreviewBox.Text);
        Clipboard.SetContent(dp);
        CopyCommandLabel.Text = "已复制 ✓";
        _ = ResetCopyLabelAsync();
    }

    private async Task ResetCopyLabelAsync()
    {
        await Task.Delay(1200);
        CopyCommandLabel.Text = "复制当前命令";
    }
}
