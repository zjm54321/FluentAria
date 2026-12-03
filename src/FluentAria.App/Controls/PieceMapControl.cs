using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FluentAria.App.Controls;

/// <summary>
/// AriaNg 风格分片区块图（Piece Map）：根据 Aria2 Bitfield 十六进制位图与 NumPieces 绘制高密度分片状态格。
/// 使用 WriteableBitmap 像素级绘制，即使 10,000+ 分片也能以极低 CPU/内存开销流畅渲染。
/// </summary>
public sealed partial class PieceMapControl : UserControl
{
    private readonly Image _image;
    private readonly TextBlock _emptyHint;
    private WriteableBitmap? _bitmap;
    private double _lastWidth = 640;

    public static readonly DependencyProperty BitfieldProperty =
        DependencyProperty.Register(nameof(Bitfield), typeof(string), typeof(PieceMapControl),
            new PropertyMetadata(null, OnVisualPropertyChanged));

    public static readonly DependencyProperty NumPiecesProperty =
        DependencyProperty.Register(nameof(NumPieces), typeof(int), typeof(PieceMapControl),
            new PropertyMetadata(0, OnVisualPropertyChanged));

    public static readonly DependencyProperty MaxDisplayPiecesProperty =
        DependencyProperty.Register(nameof(MaxDisplayPieces), typeof(int), typeof(PieceMapControl),
            new PropertyMetadata(10240, OnVisualPropertyChanged));

    public string? Bitfield
    {
        get => (string?)GetValue(BitfieldProperty);
        set => SetValue(BitfieldProperty, value);
    }

    public int NumPieces
    {
        get => (int)GetValue(NumPiecesProperty);
        set => SetValue(NumPiecesProperty, value);
    }

    public int MaxDisplayPieces
    {
        get => (int)GetValue(MaxDisplayPiecesProperty);
        set => SetValue(MaxDisplayPiecesProperty, value);
    }

    public PieceMapControl()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Top;

        _image = new Image
        {
            Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };

        _emptyHint = new TextBlock
        {
            Text = "暂无分片位图数据",
            Opacity = 0.65,
            FontSize = 12,
            Visibility = Visibility.Collapsed
        };

        var host = new Grid();
        host.Children.Add(_image);
        host.Children.Add(_emptyHint);
        Content = host;

        SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width > 40 && Math.Abs(args.NewSize.Width - _lastWidth) > 8)
            {
                _lastWidth = args.NewSize.Width;
                Render();
            }
        };
        ActualThemeChanged += (_, _) => Render();
        Loaded += (_, _) => Render();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PieceMapControl ctrl) ctrl.Render();
    }

    public void Render()
    {
        var total = NumPieces;
        var bitfield = Bitfield;
        if (total <= 0)
        {
            _bitmap = null;
            _image.Source = null;
            _image.Visibility = Visibility.Collapsed;
            _emptyHint.Text = "当前任务尚未分配分片信息";
            _emptyHint.Visibility = Visibility.Visible;
            return;
        }

        if (MaxDisplayPieces > 0 && total > MaxDisplayPieces)
        {
            _bitmap = null;
            _image.Source = null;
            _image.Visibility = Visibility.Collapsed;
            _emptyHint.Text = $"分片数量 ({total}) 超过当前显示上限 ({MaxDisplayPieces})，可在“应用设置 → 外观与显示”调整分片区块显示阈值。";
            _emptyHint.Visibility = Visibility.Visible;
            return;
        }

        _emptyHint.Visibility = Visibility.Collapsed;
        _image.Visibility = Visibility.Visible;

        int cell = total switch
        {
            <= 200 => 14,
            <= 800 => 10,
            <= 2500 => 7,
            <= 6000 => 5,
            _ => 4
        };
        int gap = cell >= 10 ? 3 : 2;
        int stride = cell + gap;

        int availW = Math.Max(180, (int)Math.Floor(_lastWidth));
        int cols = Math.Max(8, availW / stride);
        int rows = (total + cols - 1) / cols;

        int width = cols * stride - gap;
        int height = Math.Max(cell, rows * stride - gap);

        // BGRA8888 colors matched to theme
        bool dark = ActualTheme == ElementTheme.Dark;
        byte doneB = 0xFF, doneG = dark ? (byte)0xCD : (byte)0x84, doneR = dark ? (byte)0x60 : (byte)0x00, doneA = 0xFF;
        if (!dark)
        {
            doneR = 0x00; doneG = 0x67; doneB = 0xC0;
        }
        byte todoB = dark ? (byte)0x38 : (byte)0xE2, todoG = dark ? (byte)0x38 : (byte)0xE2, todoR = dark ? (byte)0x38 : (byte)0xE2, todoA = 0xFF;

        var pixels = new byte[width * height * 4];

        for (int index = 0; index < total; index++)
        {
            bool completed = IsPieceCompleted(bitfield, index);
            byte b = completed ? doneB : todoB;
            byte g = completed ? doneG : todoG;
            byte r = completed ? doneR : todoR;
            byte a = completed ? doneA : todoA;

            int row = index / cols;
            int col = index % cols;
            int x0 = col * stride;
            int y0 = row * stride;

            for (int y = y0; y < y0 + cell && y < height; y++)
            {
                int rowOffset = (y * width + x0) * 4;
                for (int x = 0; x < cell && x0 + x < width; x++)
                {
                    int p = rowOffset + x * 4;
                    pixels[p] = b;
                    pixels[p + 1] = g;
                    pixels[p + 2] = r;
                    pixels[p + 3] = a;
                }
            }
        }

        var needsNewBitmap = _bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height;
        if (needsNewBitmap)
        {
            _bitmap = new WriteableBitmap(width, height);
        }

        using (var stream = _bitmap!.PixelBuffer.AsStream())
        {
            stream.Write(pixels, 0, pixels.Length);
        }
        _bitmap.Invalidate();

        if (needsNewBitmap || !ReferenceEquals(_image.Source, _bitmap))
        {
            _image.Source = _bitmap;
        }
    }

    public static bool IsPieceCompleted(string? hexBitfield, int pieceIndex)
    {
        if (string.IsNullOrEmpty(hexBitfield) || pieceIndex < 0) return false;
        int nibbleIndex = pieceIndex >> 2;
        if (nibbleIndex >= hexBitfield.Length) return false;
        char c = hexBitfield[nibbleIndex];
        int nibble = c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => 0
        };
        int bitInNibble = 3 - (pieceIndex & 3);
        return (nibble & (1 << bitInNibble)) != 0;
    }
}
