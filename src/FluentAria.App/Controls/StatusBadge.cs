using DevWinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace FluentAria.App.Controls;

public enum BadgeTone
{
    Neutral,
    Attention,
    Success,
    Caution,
    Critical,
    Purple
}

public enum BadgeShape
{
    Compact,
    Pill
}

/// <summary>
/// Wraps DevWinUI's IssueLabel with Windows 11 ThemeResource-aware tone overrides
/// and safe DataTemplate rendering across Light/Dark/HighContrast themes.
/// </summary>
public sealed partial class StatusBadge : ContentControl
{
    private const string Namespaces = " xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"";
    private const string XNamespace = " xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private const string InkBrushKey = "FluentAriaBadgeInkBrush";

    private const string NeutralTone =
        "<SolidColorBrush x:Key=\"IssueLabelGrayBackgroundBrush\" Color=\"{ThemeResource ControlAltFillColorTertiary}\" />"
        + "<SolidColorBrush x:Key=\"IssueLabelGrayBorderBrush\" Color=\"{ThemeResource ControlStrokeColorDefault}\" />"
        + "<SolidColorBrush x:Key=\"IssueLabelGrayForegroundBrush\" Color=\"{ThemeResource TextFillColorSecondary}\" />";

    private const string StatusRings =
        "<SolidColorBrush x:Key=\"SystemFillColorSuccessBrush\" Color=\"{ThemeResource SystemFillColorSuccess}\" Opacity=\"0.4\" />"
        + "<SolidColorBrush x:Key=\"SystemFillColorCautionBrush\" Color=\"{ThemeResource SystemFillColorCaution}\" Opacity=\"0.4\" />"
        + "<SolidColorBrush x:Key=\"SystemFillColorCriticalBrush\" Color=\"{ThemeResource SystemFillColorCritical}\" Opacity=\"0.4\" />";

    private const string DarkTones =
        "<SolidColorBrush x:Key=\"IssueLabelBlueBackgroundBrush\" Color=\"{ThemeResource SystemAccentColorLight2}\" Opacity=\"0.14\" />"
        + "<SolidColorBrush x:Key=\"IssueLabelBlueBorderBrush\" Color=\"{ThemeResource SystemAccentColorLight2}\" Opacity=\"0.4\" />"
        + "<SolidColorBrush x:Key=\"IssueLabelBlueForegroundBrush\" Color=\"{ThemeResource SystemAccentColorLight3}\" />"
        + NeutralTone + StatusRings;

    private const string LightTones =
        "<SolidColorBrush x:Key=\"IssueLabelBlueBackgroundBrush\" Color=\"{ThemeResource SystemAccentColorDark1}\" Opacity=\"0.12\" />"
        + "<SolidColorBrush x:Key=\"IssueLabelBlueBorderBrush\" Color=\"{ThemeResource SystemAccentColorDark1}\" Opacity=\"0.4\" />"
        + "<SolidColorBrush x:Key=\"IssueLabelBlueForegroundBrush\" Color=\"{ThemeResource SystemAccentColorDark2}\" />"
        + NeutralTone + StatusRings;

    private const string ToneResources =
        "<ResourceDictionary" + Namespaces + XNamespace + "><ResourceDictionary.ThemeDictionaries>"
        + "<ResourceDictionary x:Key=\"Default\">" + DarkTones + "</ResourceDictionary>"
        + "<ResourceDictionary x:Key=\"Light\">" + LightTones + "</ResourceDictionary>"
        + "<ResourceDictionary x:Key=\"HighContrast\" />"
        + "</ResourceDictionary.ThemeDictionaries></ResourceDictionary>";

    private static readonly Dictionary<string, DataTemplate?> CachedTemplates = new(StringComparer.Ordinal);
    private readonly IssueLabel _label;

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(StatusBadge),
            new PropertyMetadata(string.Empty, OnPropertyChanged));

    public static readonly DependencyProperty ToneProperty =
        DependencyProperty.Register(nameof(Tone), typeof(BadgeTone), typeof(StatusBadge),
            new PropertyMetadata(BadgeTone.Neutral, OnPropertyChanged));

    public static readonly DependencyProperty ShapeProperty =
        DependencyProperty.Register(nameof(Shape), typeof(BadgeShape), typeof(StatusBadge),
            new PropertyMetadata(BadgeShape.Compact, OnPropertyChanged));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public BadgeTone Tone
    {
        get => (BadgeTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public BadgeShape Shape
    {
        get => (BadgeShape)GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
    }

    public StatusBadge()
    {
        IsTabStop = false;
        _label = new IssueLabel();
        try
        {
            _label.Resources = (ResourceDictionary)XamlReader.Load(ToneResources);
        }
        catch
        {
        }
        Content = _label;
        ApplyVisualState();
    }

    private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusBadge badge) badge.ApplyVisualState();
    }

    private void ApplyVisualState()
    {
        var styleKey = Shape == BadgeShape.Pill ? "AppPillTextBadgeStyle" : "AppCompactTextBadgeStyle";
        if (TryResource(styleKey) is Style style && !ReferenceEquals(_label.Style, style))
            _label.Style = style;

        var severity = Tone switch
        {
            BadgeTone.Attention => IssueLabelSeverity.Blue,
            BadgeTone.Success => IssueLabelSeverity.Success,
            BadgeTone.Caution => IssueLabelSeverity.Warning,
            BadgeTone.Critical => IssueLabelSeverity.Error,
            BadgeTone.Purple => IssueLabelSeverity.Purple,
            _ => IssueLabelSeverity.Gray
        };

        _label.Severity = severity;
        _label.Title = Text ?? string.Empty;
        _label.TitleTemplate = ResolveTitleTemplate(severity);
        _label.Visibility = string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, Text ?? string.Empty);
    }

    private static DataTemplate? ResolveTitleTemplate(IssueLabelSeverity severity)
    {
        var inkKey = severity switch
        {
            IssueLabelSeverity.Success => "SystemFillColorSuccess",
            IssueLabelSeverity.Warning => "SystemFillColorCaution",
            IssueLabelSeverity.Error => "SystemFillColorCritical",
            _ => null
        };

        if (inkKey is null) return TryResource("AppBadgeTitleTemplate") as DataTemplate;
        if (CachedTemplates.TryGetValue(inkKey, out var cached)) return cached;

        string Brush(string colorKey) => $"<SolidColorBrush x:Key=\"{InkBrushKey}\" Color=\"{{ThemeResource {colorKey}}}\" />";
        var xaml =
            $"<DataTemplate{Namespaces}{XNamespace}>"
            + "<Grid>"
            + "<Grid.Resources><ResourceDictionary><ResourceDictionary.ThemeDictionaries>"
            + $"<ResourceDictionary x:Key=\"Default\">{Brush(inkKey)}</ResourceDictionary>"
            + $"<ResourceDictionary x:Key=\"Light\">{Brush(inkKey)}</ResourceDictionary>"
            + $"<ResourceDictionary x:Key=\"HighContrast\">{Brush("SystemColorWindowTextColor")}</ResourceDictionary>"
            + "</ResourceDictionary.ThemeDictionaries></ResourceDictionary></Grid.Resources>"
            + $"<TextBlock Text=\"{{Binding}}\" FontFamily=\"{{ThemeResource ContentControlThemeFontFamily}}\" Foreground=\"{{ThemeResource {InkBrushKey}}}\" TextWrapping=\"NoWrap\" TextTrimming=\"CharacterEllipsis\" VerticalAlignment=\"Center\" HorizontalAlignment=\"Center\" />"
            + "</Grid></DataTemplate>";

        DataTemplate? template = null;
        try { template = XamlReader.Load(xaml) as DataTemplate; }
        catch { template = TryResource("AppBadgeTitleTemplate") as DataTemplate; }
        CachedTemplates[inkKey] = template;
        return template;
    }

    private static object? TryResource(string key)
    {
        try
        {
            return Application.Current?.Resources is { } resources && resources.TryGetValue(key, out var val) ? val : null;
        }
        catch
        {
            return null;
        }
    }
}
