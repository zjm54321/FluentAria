using System.Globalization;
using FluentAria.App.Controls;
using FluentAria.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FluentAria.App.Views;

public sealed partial class Aria2SettingsPage : Page
{
    private Aria2SettingsSection _section = Aria2SettingsSection.Basic;
    private readonly Dictionary<string, Action<string>> _controlUpdaters = new(StringComparer.Ordinal);
    private Aria2SettingsSection? _builtSection;
    private ToggleSwitch? _fallbackRpcPortToggle;
    private bool _suppressUiEvents;
    private bool _suppressNavSelection;

    public Aria2SettingsViewModel ViewModel { get; }

    public Aria2SettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<Aria2SettingsViewModel>();
        InitializeComponent();

        // 透明叠加：复用宿主 NavigationView 的原生 LayerFillColorDefaultBrush 与分隔（保留 HighContrast 默认值）
        var transparent = new SolidColorBrush(Colors.Transparent);
        SettingsCardHelper.Override(CategoryNav, "NavigationViewContentBackground", transparent, includeHighContrast: false);
        SettingsCardHelper.Override(CategoryNav, "NavigationViewContentGridBorderThickness", new Thickness(0), includeHighContrast: false);
        SettingsCardHelper.Override(CategoryNav, "NavigationViewContentGridCornerRadius", new CornerRadius(0), includeHighContrast: false);
        SettingsCardHelper.Override(CategoryNav, "NavigationViewBorderThickness", new Thickness(0), includeHighContrast: false);
        SettingsCardHelper.Override(CategoryNav, "NavigationViewDefaultPaneBackground", transparent, includeHighContrast: false);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public InfoBarSeverity GetSeverity(bool isError) => isError ? InfoBarSeverity.Error : InfoBarSeverity.Success;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is Aria2SettingsSection section)
            _section = section;
        LoadSection(_section);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.OptionsReloaded += OnOptionsReloaded;
        _ = ViewModel.RefreshLiveOptionsAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.OptionsReloaded -= OnOptionsReloaded;
    }

    private void OnOptionsReloaded(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_builtSection == _section && _controlUpdaters.Count > 0) UpdateControlsInPlace();
            else if (_builtSection != _section) BuildSectionUi(_section);
        });
    }

    private void UpdateControlsInPlace()
    {
        _suppressUiEvents = true;
        try
        {
            foreach (var desc in Aria2SettingsViewModel.GetDescriptors(_section))
            {
                if (_controlUpdaters.TryGetValue(desc.Key, out var update))
                    update(ViewModel.GetValue(desc.Key, desc.DefaultValue));
            }

            if (_fallbackRpcPortToggle is not null && _fallbackRpcPortToggle.IsOn != ViewModel.AutoFallbackRpcPort)
                _fallbackRpcPortToggle.IsOn = ViewModel.AutoFallbackRpcPort;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void OnCategorySelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavSelection) return;
        if (args.SelectedItem is NavigationViewItem { Tag: string tag }
            && Enum.TryParse<Aria2SettingsSection>(tag, out var section))
        {
            LoadSection(section);
        }
    }

    public void LoadSection(Aria2SettingsSection section)
    {
        _section = section;
        ViewModel.CurrentSection = section;
        SyncCategorySelection(section);
        BuildSectionUi(section);
        CategoryScroll?.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void SyncCategorySelection(Aria2SettingsSection section)
    {
        if (CategoryNav is null) return;
        var tag = section.ToString();
        var match = CategoryNav.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Tag is string s && string.Equals(s, tag, StringComparison.Ordinal));
        if (match is null || ReferenceEquals(CategoryNav.SelectedItem, match)) return;

        _suppressNavSelection = true;
        try
        {
            CategoryNav.SelectedItem = match;
        }
        finally
        {
            _suppressNavSelection = false;
        }
    }

    private void BuildSectionUi(Aria2SettingsSection section)
    {
        if (CardsHost is null) return;
        if (_builtSection == section)
        {
            UpdateControlsInPlace();
            return;
        }

        _suppressUiEvents = true;
        try
        {
            SectionTitleText.Text = Aria2SettingsViewModel.GetSectionTitle(section);
            SectionSubtitleText.Text = Aria2SettingsViewModel.GetSectionDescription(section);
            CardsHost.Children.Clear();
            _controlUpdaters.Clear();
            _fallbackRpcPortToggle = null;

            var descriptors = Aria2SettingsViewModel.GetDescriptors(section);
            foreach (var desc in descriptors)
            {
                CardsHost.Children.Add(BuildOptionElement(section, desc));
            }

            if (section == Aria2SettingsSection.Rpc)
            {
                var fallbackToggle = new ToggleSwitch { IsOn = ViewModel.AutoFallbackRpcPort };
                _fallbackRpcPortToggle = fallbackToggle;
                fallbackToggle.Toggled += (_, _) =>
                {
                    if (!_suppressUiEvents) ViewModel.AutoFallbackRpcPort = fallbackToggle.IsOn;
                };
                CardsHost.Children.Add(SettingsCardHelper.Card(
                    "\uE9CE",
                    "RPC 端口被占用时自动回退",
                    "首选端口已被占用时自动选择 16800-16899 可用端口（修改后将重启引擎）",
                    fallbackToggle));
            }

            _builtSection = section;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private UIElement BuildOptionElement(Aria2SettingsSection section, Aria2OptionDescriptor desc)
    {
        var glyph = GetGlyphForOption(section, desc.Key);
        var currentVal = ViewModel.GetValue(desc.Key, desc.DefaultValue);

        if (desc.Kind == Aria2OptionKind.Multiline)
        {
            var box = new TextBox
            {
                MinHeight = 100,
                MaxHeight = 200,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Text = currentVal,
                IsReadOnly = desc.IsReadOnly
            };
            ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
            box.TextChanged += (_, _) =>
            {
                if (!_suppressUiEvents) ViewModel.SetValue(desc.Key, box.Text);
            };
            _controlUpdaters[desc.Key] = value =>
            {
                if (box.Text != value) box.Text = value;
            };
            return SettingsCardHelper.Expander(
                glyph,
                desc.Label,
                desc.Description,
                null,
                SettingsCardHelper.SubContent(box));
        }

        if (desc.Kind == Aria2OptionKind.Folder)
        {
            var grid = SettingsCardHelper.Sized(new Grid { ColumnSpacing = 6 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tb = new TextBox { Text = currentVal };
            tb.TextChanged += (_, _) =>
            {
                if (!_suppressUiEvents) ViewModel.SetValue(desc.Key, tb.Text);
            };
            _controlUpdaters[desc.Key] = value =>
            {
                if (tb.Text != value) tb.Text = value;
            };

            var browseBtn = new Button { Content = "浏览" };
            browseBtn.Click += async (_, _) =>
            {
                var window = App.Current.MainWindow;
                if (window is null) return;
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
                var folder = await picker.PickSingleFolderAsync();
                if (folder is not null)
                {
                    if (tb.Text != folder.Path) tb.Text = folder.Path;
                    ViewModel.SetValue(desc.Key, folder.Path);
                }
            };

            Grid.SetColumn(tb, 0);
            Grid.SetColumn(browseBtn, 1);
            grid.Children.Add(tb);
            grid.Children.Add(browseBtn);
            return SettingsCardHelper.Card(glyph, desc.Label, desc.Description, grid);
        }

        if (desc.Kind == Aria2OptionKind.Bool)
        {
            var toggle = new ToggleSwitch
            {
                IsOn = currentVal.Equals("true", StringComparison.OrdinalIgnoreCase),
                IsEnabled = !desc.IsReadOnly
            };
            toggle.Toggled += (_, _) =>
            {
                if (!_suppressUiEvents) ViewModel.SetValue(desc.Key, toggle.IsOn ? "true" : "false");
            };
            _controlUpdaters[desc.Key] = value =>
            {
                var isOn = value.Equals("true", StringComparison.OrdinalIgnoreCase);
                if (toggle.IsOn != isOn) toggle.IsOn = isOn;
            };
            return SettingsCardHelper.Card(glyph, desc.Label, desc.Description, toggle);
        }

        if (desc.Kind == Aria2OptionKind.Choice && desc.Choices is { Length: > 0 })
        {
            var combo = SettingsCardHelper.Sized(new ComboBox { IsEnabled = !desc.IsReadOnly });
            foreach (var c in desc.Choices) combo.Items.Add(c);
            combo.SelectedItem = desc.Choices.FirstOrDefault(c => c.Equals(currentVal, StringComparison.OrdinalIgnoreCase))
                ?? desc.Choices[0];
            combo.SelectionChanged += (_, _) =>
            {
                if (!_suppressUiEvents && combo.SelectedItem is string s)
                    ViewModel.SetValue(desc.Key, s);
            };
            _controlUpdaters[desc.Key] = value =>
            {
                var selected = desc.Choices.FirstOrDefault(c => c.Equals(value, StringComparison.OrdinalIgnoreCase))
                    ?? desc.Choices[0];
                if (!Equals(combo.SelectedItem, selected)) combo.SelectedItem = selected;
            };
            return SettingsCardHelper.Card(glyph, desc.Label, desc.Description, combo);
        }

        if (desc.Kind == Aria2OptionKind.Number)
        {
            double ParseValue(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? Math.Clamp(d, desc.Min, desc.Max)
                : Math.Clamp(double.TryParse(desc.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var dd) ? dd : desc.Min, desc.Min, desc.Max);

            var num = SettingsCardHelper.Sized(new NumberBox
            {
                Minimum = desc.Min,
                Maximum = desc.Max,
                Value = ParseValue(currentVal),
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                IsEnabled = !desc.IsReadOnly
            });
            num.ValueChanged += (_, args) =>
            {
                if (!_suppressUiEvents && !double.IsNaN(args.NewValue))
                {
                    var clamped = Math.Clamp(Math.Round(args.NewValue), desc.Min, desc.Max);
                    ViewModel.SetValue(desc.Key, ((long)clamped).ToString(CultureInfo.InvariantCulture));
                }
            };
            _controlUpdaters[desc.Key] = value =>
            {
                var parsed = ParseValue(value);
                if (!num.Value.Equals(parsed)) num.Value = parsed;
            };
            return SettingsCardHelper.Card(glyph, desc.Label, desc.Description, num);
        }

        // Default Text
        var textBox = SettingsCardHelper.Sized(new TextBox
        {
            Text = currentVal,
            IsReadOnly = desc.IsReadOnly
        });
        textBox.TextChanged += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.SetValue(desc.Key, textBox.Text);
        };
        _controlUpdaters[desc.Key] = value =>
        {
            if (textBox.Text != value) textBox.Text = value;
        };
        return SettingsCardHelper.Card(glyph, desc.Label, desc.Description, textBox);
    }

    private static string GetGlyphForOption(Aria2SettingsSection section, string key)
    {
        if (key is "dir" or "conf-path" or "save-session" or "log") return "\uE8B7";
        if (key.Contains("proxy", StringComparison.Ordinal) || key.Contains("rpc", StringComparison.Ordinal)) return "\uE968";
        if (key.Contains("download", StringComparison.Ordinal)) return "\uE896";
        if (key.Contains("upload", StringComparison.Ordinal) || key.Contains("seed", StringComparison.Ordinal)) return "\uE898";
        if (key.Contains("dht", StringComparison.Ordinal) || key.Contains("bt-", StringComparison.Ordinal) || key.Contains("peer", StringComparison.Ordinal)) return "\uE72D";
        if (key.Contains("cert", StringComparison.Ordinal) || key.Contains("tls", StringComparison.Ordinal) || key.Contains("crypto", StringComparison.Ordinal) || key.Contains("passwd", StringComparison.Ordinal)) return "\uE72E";

        return section switch
        {
            Aria2SettingsSection.Http => "\uE71B",
            Aria2SettingsSection.HttpFtpSftp => "\uE774",
            Aria2SettingsSection.FtpSftp => "\uE753",
            Aria2SettingsSection.BitTorrent => "\uE72D",
            Aria2SettingsSection.Metalink => "\uE8A5",
            Aria2SettingsSection.Rpc => "\uE968",
            Aria2SettingsSection.Advanced => "\uE90F",
            _ => "\uE713"
        };
    }

    private async void OnPickConfFileClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add(".conf");
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
            ViewModel.ImportFromFile(file.Path);
    }
}
