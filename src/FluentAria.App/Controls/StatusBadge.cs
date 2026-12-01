using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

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
/// Pure WinUI 3 status badge using native Border + TextBlock and ThemeResource styles.
/// Reacts natively to Light, Dark, and HighContrast theme changes without external dependencies.
/// </summary>
public sealed partial class StatusBadge : ContentControl
{
    private readonly Border _border;
    private readonly TextBlock _textBlock;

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
        VerticalAlignment = VerticalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;

        _textBlock = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            IsTextSelectionEnabled = false
        };

        _border = new Border
        {
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _textBlock
        };

        Content = _border;
        ApplyVisualState();
    }

    private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusBadge badge) badge.ApplyVisualState();
    }

    private void ApplyVisualState()
    {
        var text = Text ?? string.Empty;
        _textBlock.Text = text;
        Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, text);

        if (Shape == BadgeShape.Pill)
        {
            _border.CornerRadius = new CornerRadius(10);
            _border.Padding = new Thickness(8, 2, 8, 2);
            _textBlock.FontSize = 12;
        }
        else
        {
            _border.CornerRadius = new CornerRadius(4);
            _border.Padding = new Thickness(6, 1, 6, 2);
            _textBlock.FontSize = 11;
        }

        var (borderStyleKey, textStyleKey) = Tone switch
        {
            BadgeTone.Attention => ("BadgeBorderAttentionStyle", "BadgeTextAttentionStyle"),
            BadgeTone.Success => ("BadgeBorderSuccessStyle", "BadgeTextSuccessStyle"),
            BadgeTone.Caution => ("BadgeBorderCautionStyle", "BadgeTextCautionStyle"),
            BadgeTone.Critical => ("BadgeBorderCriticalStyle", "BadgeTextCriticalStyle"),
            BadgeTone.Purple => ("BadgeBorderPurpleStyle", "BadgeTextPurpleStyle"),
            _ => ("BadgeBorderNeutralStyle", "BadgeTextNeutralStyle")
        };

        if (TryResource(borderStyleKey) is Style borderStyle)
            _border.Style = borderStyle;

        if (TryResource(textStyleKey) is Style textStyle)
            _textBlock.Style = textStyle;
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
