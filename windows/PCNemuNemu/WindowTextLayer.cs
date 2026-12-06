using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Binding = System.Windows.Data.Binding;
using Image = System.Windows.Controls.Image;
using TextBox = System.Windows.Controls.TextBox;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using FontFamily = System.Windows.Media.FontFamily;
using Brushes = System.Windows.Media.Brushes;
using Control = System.Windows.Controls.Control;

namespace PCNemuNemu;

// MS Gothic contains small bitmap strikes. Drawing its TrueType outlines avoids
// those coarse bitmaps while keeping the original Japanese letter shapes.
internal sealed class OutlineText : Control
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(OutlineText), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public TextAlignment TextAlignment { get; set; }
    public TextWrapping TextWrapping { get; set; }
    public TextTrimming TextTrimming { get; set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new OutlinePeer(this);

    private sealed class OutlinePeer(OutlineText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetClassNameCore() => nameof(OutlineText);
        protected override string GetNameCore() => ((OutlineText)Owner).Text;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (string.IsNullOrEmpty(Text) || ActualWidth <= 0 || ActualHeight <= 0) return;
        var formatted = new FormattedText(Text, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), FontSize, Foreground,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = ActualWidth,
            MaxTextHeight = ActualHeight,
            MaxLineCount = TextWrapping == TextWrapping.Wrap ? 2 : 1,
            TextAlignment = TextAlignment,
            Trimming = TextTrimming
        };
        drawingContext.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        drawingContext.DrawGeometry(Foreground, null, formatted.BuildGeometry(new Point()));
        drawingContext.Pop();
    }
}

/// <summary>Draw lettering in window coordinates, outside the scaled artwork.</summary>
internal sealed class WindowTextLayer
{
    private sealed class LabelSpec
    {
        public string Name { get; set; } = "";
        public string Text { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Dark { get; set; }
    }

    private readonly MainWindow _window;
    private readonly Grid _root;
    private readonly Func<string> _language;
    private readonly List<(string Page, Canvas Source, Canvas Layer)> _pages = [];
    private readonly List<(string Page, Canvas Source, LabelSpec Spec, OutlineText Text)> _labels = [];
    private readonly List<(Canvas Canvas, Rect SourceRect, FrameworkElement Text)> _live = [];

    internal WindowTextLayer(MainWindow window, Func<string> language)
    {
        _window = window;
        _language = language;
        _root = (Grid)window.Content;
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
        RenderOptions.SetBitmapScalingMode(_root, BitmapScalingMode.HighQuality);
        var overlay = new Canvas { SnapsToDevicePixels = true, UseLayoutRounding = true };
        _root.Children.Add(overlay);
        using Stream metadata = System.Windows.Application.GetResourceStream(new Uri(
            "pack://application:,,,/PCNemu-kun;component/Assets/CleanArtwork/Labels.json"))!.Stream;
        var specs = JsonSerializer.Deserialize<Dictionary<string, List<LabelSpec>>>(metadata,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        foreach (string pageName in new[] { "Home", "Schedule", "Setting" })
        {
            var view = (Viewbox)window.FindName(pageName + "Page");
            var canvas = (Canvas)view.Child;
            if (pageName == "Schedule")
            {
                foreach (System.Windows.Controls.CheckBox check in canvas.Children.OfType<System.Windows.Controls.CheckBox>())
                    Canvas.SetTop(check, Canvas.GetTop(check) - 7);
            }
            else if (pageName == "Setting")
            {
                Canvas.SetTop((UIElement)window.FindName("TestModeCheck"), 221.6);
                Canvas.SetTop((UIElement)window.FindName("AutoStartCheck"), 242.9);
            }
            var layer = new Canvas();
            layer.SetBinding(UIElement.VisibilityProperty, new Binding("Visibility") { Source = view });
            overlay.Children.Add(layer);
            _pages.Add((pageName, canvas, layer));

            foreach (LabelSpec spec in specs[pageName])
            {
                var text = new OutlineText { IsHitTestVisible = false, Focusable = false, TextWrapping = TextWrapping.NoWrap,
                    Foreground = spec.Dark ? new SolidColorBrush(Color.FromRgb(30, 43, 34)) : Brushes.White };
                Smooth(text);
                layer.Children.Add(text);
                _labels.Add((pageName, canvas, spec, text));
            }
            foreach (TextBlock original in canvas.Children.OfType<TextBlock>())
            {
                var text = new OutlineText { Foreground = original.Foreground, IsHitTestVisible = false, Focusable = false,
                    TextTrimming = TextTrimming.CharacterEllipsis };
                text.SetBinding(OutlineText.TextProperty, new Binding("Text") { Source = original });
                text.SetBinding(TextBlock.FontFamilyProperty, new Binding("FontFamily") { Source = original });
                Smooth(text);
                original.Visibility = Visibility.Hidden;
                layer.Children.Add(text);
                _live.Add((canvas, SourceRect(original), text));
            }
            foreach (TextBox input in canvas.Children.OfType<TextBox>().ToArray())
            {
                Rect sourceRect = SourceRect(input);
                // Move the real editor, so validation and save handlers continue
                // reading the same TextBox instances used for keyboard input.
                canvas.Children.Remove(input);
                input.BorderThickness = new Thickness(0);
                input.Padding = new Thickness(1, 0, 1, 0);
                input.VerticalContentAlignment = VerticalAlignment.Center;
                input.Foreground = new SolidColorBrush(Color.FromRgb(30, 49, 72));
                input.Background = new SolidColorBrush(Color.FromRgb(244, 247, 250));
                input.CaretBrush = Brushes.DarkBlue;
                input.FontFamily = new FontFamily("Consolas, ＭＳ ゴシック");
                Smooth(input);
                layer.Children.Add(input);
                _live.Add((canvas, sourceRect, input));
            }
            SetTabOrder(canvas, layer, pageName);
            DependencyPropertyDescriptor.FromProperty(UIElement.VisibilityProperty, typeof(Viewbox)).AddValueChanged(view, (_, _) =>
                window.Dispatcher.BeginInvoke(Relayout, DispatcherPriority.Loaded));
        }
        window.SizeChanged += (_, _) => window.Dispatcher.BeginInvoke(Relayout, DispatcherPriority.Loaded);
    }

    private static Rect SourceRect(FrameworkElement element) =>
        new(Canvas.GetLeft(element), Canvas.GetTop(element), element.Width, element.Height);

    private static void SetTabOrder(Canvas original, Canvas layer, string page)
    {
        var editors = layer.Children.OfType<TextBox>().ToArray();
        var checks = original.Children.OfType<System.Windows.Controls.CheckBox>().ToArray();
        for (int i = 0; i < editors.Length; i++)
            KeyboardNavigation.SetTabIndex(editors[i], page == "Schedule" ? i * 2 + 1 : i);
        for (int i = 0; i < checks.Length; i++)
            KeyboardNavigation.SetTabIndex(checks[i], page == "Schedule" ? i * 2 : i + 3);
        int buttonIndex = page == "Home" ? 0 : page == "Schedule" ? 20 : 5;
        foreach (System.Windows.Controls.Button button in original.Children.OfType<System.Windows.Controls.Button>())
            KeyboardNavigation.SetTabIndex(button, buttonIndex++);
    }

    private static void Smooth(FrameworkElement element)
    {
        element.UseLayoutRounding = true;
        element.SnapsToDevicePixels = true;
        TextOptions.SetTextRenderingMode(element, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(element, TextFormattingMode.Ideal);
    }

    internal void Relayout()
    {
        if (_root.ActualWidth <= 0 || _root.ActualHeight <= 0) return;
        string language = _language();
        FontFamily font = new(language == "zh" ? "SimHei" : "ＭＳ ゴシック");
        double pixelsPerDip = VisualTreeHelper.GetDpi(_window).DpiScaleX;
        double Pixel(double value) => Math.Round(value * pixelsPerDip) / pixelsPerDip;
        foreach (var page in _pages)
        {
            page.Layer.Width = _root.ActualWidth;
            page.Layer.Height = _root.ActualHeight;
        }
        foreach (var item in _labels)
        {
            if (!item.Source.IsVisible) continue;
            var spec = item.Spec;
            bool note = spec.Name.EndsWith(" text note", StringComparison.Ordinal);
            Point point = item.Source.TranslatePoint(new Point(note ? 83 : spec.X, note ? 354 : spec.Y), _root);
            Point unit = item.Source.TranslatePoint(new Point(1, 0), _root);
            Point origin = item.Source.TranslatePoint(new Point(), _root);
            double scale = unit.X - origin.X;
            OutlineText text = item.Text;
            text.Text = Localized(spec, language);
            text.FontFamily = font;
            text.FontSize = spec.Dark ? 10 : note ? 9.5 : 11;
            text.TextAlignment = spec.Dark ? TextAlignment.Center : TextAlignment.Left;
            double width = item.Page == "Setting" ? (note ? 410 : 395 - spec.X) * scale
                : item.Page == "Schedule" ? (spec.X < 150 ? 85 : spec.X < 300 ? 156 : 144) * scale
                : (spec.X < 300 ? 225 : 190) * scale;
            double height = note ? 34 : 18;
            if (spec.Dark)
            {
                double centeredWidth = 91 * scale;
                point.X -= (centeredWidth - spec.Width * scale) / 2;
                point.Y += (spec.Height * scale - height) / 2;
                width = centeredWidth;
            }
            else if (!note) point.Y += (spec.Height * scale - 14) / 2;
            text.TextWrapping = note ? TextWrapping.Wrap : TextWrapping.NoWrap;
            text.Width = Math.Max(1, Pixel(width));
            text.Height = height;
            Canvas.SetLeft(text, Pixel(point.X));
            Canvas.SetTop(text, Pixel(point.Y));
        }
        foreach (var item in _live)
        {
            if (!item.Canvas.IsVisible) continue;
            Point point = item.Canvas.TranslatePoint(item.SourceRect.TopLeft, _root);
            Point far = item.Canvas.TranslatePoint(item.SourceRect.BottomRight, _root);
            double width = far.X - point.X, height = far.Y - point.Y;
            if (item.Text is TextBox input)
            {
                input.FontSize = 11;
                input.FontFamily = new FontFamily("Consolas, ＭＳ ゴシック");
                item.Text.Height = Math.Max(15, Pixel(height));
                point.Y -= (item.Text.Height - height) / 2;
            }
            else
            {
                ((OutlineText)item.Text).FontSize = 16;
                item.Text.Height = Math.Max(21, Pixel(height));
            }
            item.Text.Width = Math.Max(1, Pixel(width));
            Canvas.SetLeft(item.Text, Pixel(point.X));
            Canvas.SetTop(item.Text, Pixel(point.Y));
        }
    }

    private static string Localized(LabelSpec spec, string language)
    {
        string japanese = spec.Text;
        string english = japanese, chinese = japanese;
        (english, chinese) = japanese switch
        {
            "現在の状態" => ("Current status", "当前状态"),
            "今日の利用時間" => ("Today's usage", "今日使用时间"),
            "残り利用時間" => ("Time remaining", "剩余使用时间"),
            "今日だけ停止" => ("Pause today", "暂停今天"),
            "アプリ終了" => ("Quit app", "退出应用"),
            "設定を保存" => ("Save", "保存设置"),
            "曜日" => ("Day", "星期"),
            "禁止時間帯を使う" => ("Use blocked hours", "启用禁用时段"),
            "禁止時間帯" => ("Blocked hours", "禁用时段"),
            "月曜日" => ("Monday", "星期一"), "火曜日" => ("Tuesday", "星期二"),
            "水曜日" => ("Wednesday", "星期三"), "木曜日" => ("Thursday", "星期四"),
            "金曜日" => ("Friday", "星期五"), "土曜日" => ("Saturday", "星期六"),
            "日曜日" => ("Sunday", "星期日"),
            _ => (english, chinese)
        };
        if (spec.Name.Contains("switch_label"))
            (japanese, english, chinese) = ("利用日の切替時刻（HH:mm）", "Day rollover (HH:mm)", "每日切换时间（HH:mm）");
        if (spec.Name.Contains("idle_label"))
            (japanese, english, chinese) = ("アイドル判定時間（分）", "Idle threshold (minutes)", "空闲判定时间（分钟）");
        if (spec.Name.Contains("notice_label"))
            (japanese, english, chinese) = ("通知タイミング（分・カンマ区切り）", "Alerts (minutes, comma-separated)", "通知时间（分钟，逗号分隔）");
        if (spec.Name.Contains("test_label"))
            (japanese, english, chinese) = ("テストモード（ロックしない）", "Test mode (no actual lock)", "测试模式（不会真正锁定）");
        if (spec.Name.Contains("startup_label"))
            (japanese, english, chinese) = ("サインイン時に自動起動", "Start automatically at sign-in", "登录时自动启动");
        if (spec.Name.EndsWith(" text note", StringComparison.Ordinal))
            (japanese, english, chinese) = ("初期通知は30・10・1分前です。実際のロックはテストモードを解除すると有効になります。",
                "Default alerts: 30, 10 and 1 minutes before. Actual locking starts when Test mode is off.",
                "默认提前30、10、1分钟通知。关闭测试模式后才会真正锁定。");
        return language switch { "en" => english, "zh" => chinese, _ => japanese };
    }
}
