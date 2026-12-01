using FluentAria.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace FluentAria.App.Dialogs;

public sealed partial class CommandPreviewDialog : ContentDialog
{
    public string CliCommand { get; }
    public string CurlCommand { get; }
    public string JsonRpcPayload { get; }

    public ElementTheme DialogTheme =>
        App.Current.MainWindow?.Content is FrameworkElement fe ? fe.ActualTheme : ElementTheme.Default;

    public CommandPreviewDialog(CommandApiPreview preview)
    {
        CliCommand = preview.CliCommand;
        CurlCommand = preview.CurlCommand;
        JsonRpcPayload = preview.JsonRpcPayload;
        InitializeComponent();
    }

    private void OnCopyCliClick(object sender, RoutedEventArgs e) => CopyToClipboard(CliCommand, sender as Button);
    private void OnCopyCurlClick(object sender, RoutedEventArgs e) => CopyToClipboard(CurlCommand, sender as Button);
    private void OnCopyJsonClick(object sender, RoutedEventArgs e) => CopyToClipboard(JsonRpcPayload, sender as Button);

    private static void CopyToClipboard(string text, Button? button)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        Clipboard.SetContent(dp);
        if (button?.Content is StackPanel sp && sp.Children.Count > 1 && sp.Children[1] is TextBlock tb)
        {
            var prev = tb.Text;
            tb.Text = "已复制 ✓";
            _ = ResetLabelAsync(tb, prev);
        }
    }

    private static async Task ResetLabelAsync(TextBlock tb, string original)
    {
        await Task.Delay(1200);
        tb.Text = original;
    }
}
