using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FluentAria.App.Controls;

/// <summary>
/// Windows 11 设置页卡片构建器（适配自 FluentCode SettingsCards）：
/// 左侧 20 DIP 图标 · 标题 / 说明 · 右对齐控件（窄宽度时自动换到标题下方且不裁切）。
/// 组标题 BodyStrong；行间距 4，组间距 28，右列控件最大宽度 280 DIP，左侧内容列最大 1000 DIP（左对齐）。
/// </summary>
internal static class SettingsCardHelper
{
    internal const double RowSpacing = 4;
    internal const double GroupSpacing = 28;
    internal const double ControlWidth = 280;
    internal const double MaxContentWidth = 1000;

    internal static T Styled<T>(T element, string styleKey) where T : FrameworkElement
    {
        if (Application.Current?.Resources is { } resources
            && resources.TryGetValue(styleKey, out object? value)
            && value is Style style
            && style.TargetType is { } target
            && target.IsAssignableFrom(element.GetType()))
        {
            element.Style = style;
        }
        return element;
    }

    /// <summary>
    /// Win11 设置页内容列：随窗口变宽直到 <paramref name="maxWidth"/>，之后靠左（不居中）。
    /// 不直接在 Stretch 元素上设 MaxWidth，避免在 ScrollViewer 中居中裁切。
    /// </summary>
    internal static Grid LeftAlignedColumn(FrameworkElement content, double maxWidth = MaxContentWidth)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = maxWidth });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Auto) });
        grid.Children.Add(content);
        return grid;
    }

    /// <summary>一组设置卡片（组标题可省略）。</summary>
    internal static StackPanel Group(string? title, params UIElement[] rows)
    {
        var panel = new StackPanel { Spacing = RowSpacing };
        if (!string.IsNullOrWhiteSpace(title))
        {
            panel.Children.Add(Styled(
                new TextBlock { Text = title, Margin = new Thickness(1, 0, 0, 4) },
                "BodyStrongTextBlockStyle"));
        }
        foreach (var row in rows)
            panel.Children.Add(row);
        return panel;
    }

    /// <summary>一张设置卡片：图标 · 标题 / 说明 · 右侧控件。</summary>
    internal static SettingsCard Card(string glyph, string header, string? description, FrameworkElement? control, string? automationId = null)
    {
        var card = new SettingsCard
        {
            Header = header,
            HeaderIcon = Icon(glyph),
            Content = Slotted(control)
        };
        if (!string.IsNullOrEmpty(description))
            card.Description = description;
        AutomationProperties.SetName(card, header);
        if (automationId is not null)
            AutomationProperties.SetAutomationId(card, automationId);
        return card;
    }

    /// <summary>无图标子卡片（用于 SettingsExpander.Items 内）。</summary>
    internal static SettingsCard ItemCard(string header, string? description, FrameworkElement? control, string? automationId = null)
    {
        var card = new SettingsCard
        {
            Header = header,
            Content = Slotted(control)
        };
        if (!string.IsNullOrEmpty(description))
            card.Description = description;
        AutomationProperties.SetName(card, header);
        if (automationId is not null)
            AutomationProperties.SetAutomationId(card, automationId);
        return card;
    }

    /// <summary>说明文字随状态变化的卡片：<paramref name="note"/> 为空时折叠。</summary>
    internal static SettingsCard Card(string glyph, string header, out TextBlock note, FrameworkElement? control, string? automationId = null)
    {
        var card = Card(glyph, header, null, control, automationId);
        card.Description = note = Note();
        return card;
    }

    internal static void SetNote(TextBlock note, string? text)
    {
        note.Text = text ?? string.Empty;
        note.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>可展开卡片：标题行仅放置单个主控件，其余操作放入 <paramref name="rows"/>。</summary>
    internal static SettingsExpander Expander(string glyph, string header, string? description, FrameworkElement? headerControl, params UIElement[] rows)
    {
        var expander = new SettingsExpander
        {
            Header = header,
            HeaderIcon = Icon(glyph)
        };
        if (!string.IsNullOrEmpty(description))
            expander.Description = description;
        if (headerControl is not null)
            expander.Content = Slotted(headerControl);
        foreach (var row in rows)
            expander.Items.Add(row);
        AutomationProperties.SetName(expander, header);
        return expander;
    }

    internal static SettingsExpander Expander(string glyph, string header, out TextBlock note, FrameworkElement? headerControl, params UIElement[] rows)
    {
        var expander = Expander(glyph, header, null, headerControl, rows);
        expander.Description = note = Note();
        return expander;
    }

    /// <summary>可展开卡片内的整行自由内容（如多行文本框、进度条等）。</summary>
    internal static SettingsCard SubContent(UIElement content) => new()
    {
        ContentAlignment = ContentAlignment.Vertical,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        Content = content
    };

    /// <summary>实例级主题资源覆盖（不修改全局模板、不影响高对比度默认行为）。</summary>
    internal static void Override<T>(FrameworkElement scope, string key, T value, bool includeHighContrast = true)
    {
        foreach (var theme in ThemeKeys)
        {
            if (!includeHighContrast && theme == HighContrastTheme) continue;
            if (!scope.Resources.ThemeDictionaries.TryGetValue(theme, out object? existing) || existing is not ResourceDictionary dictionary)
            {
                dictionary = new ResourceDictionary();
                scope.Resources.ThemeDictionaries[theme] = dictionary;
            }
            dictionary[key] = value!;
        }
    }

    private const string HighContrastTheme = "HighContrast";
    private static readonly string[] ThemeKeys = ["Default", "Dark", "Light", HighContrastTheme];

    /// <summary>
    /// 卡片右侧控件的标准自适应宽度：有地方时正好 <paramref name="width"/>，窄卡片换行后随可用宽度收窄，永不裁切。
    /// </summary>
    internal static T Sized<T>(T control, double width = ControlWidth) where T : FrameworkElement
    {
        control.MaxWidth = width;
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        return control;
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(control))]
    internal static FrameworkElement? Slotted(FrameworkElement? control)
        => control is not null && double.IsNaN(control.Width) && !double.IsInfinity(control.MaxWidth)
            ? new SettingsControlSlot(control, control.MaxWidth)
            : control;

    internal static FontIcon Icon(string glyph) => new() { Glyph = glyph };

    private static TextBlock Note() => new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
}

internal sealed partial class SettingsControlSlot : Panel
{
    private readonly double _width;

    internal SettingsControlSlot(FrameworkElement control, double width)
    {
        _width = width;
        Children.Add(control);
    }

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
    {
        UIElement control = Children[0];
        if (control.Visibility == Visibility.Collapsed)
            return new Windows.Foundation.Size(0, 0);
        double width = Math.Min(_width, availableSize.Width);
        control.Measure(new Windows.Foundation.Size(width, availableSize.Height));
        return new Windows.Foundation.Size(width, control.DesiredSize.Height);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size finalSize)
    {
        Children[0].Arrange(new Windows.Foundation.Rect(0, 0, finalSize.Width, finalSize.Height));
        return finalSize;
    }
}
