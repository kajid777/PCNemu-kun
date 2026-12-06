using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using MessageBox = System.Windows.MessageBox;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;

namespace PCNemuNemu;

public sealed class EmergencyDialog : Window
{
    private readonly TextBox _confirmation = new();
    private readonly TextBox _reason = new();
    private readonly string _confirmationText;
    public string Reason => _reason.Text.Trim();

    public EmergencyDialog(Window owner, string language)
    {
        string T(string ja, string en, string zh) => language switch { "en" => en, "zh" => zh, _ => ja };
        _confirmationText = T("今日は制限を解除し、理由を記録します", "Pause limits for today", "今天暂停限制并记录原因");
        Owner = owner;
        Topmost = true;
        Title = T("今日だけ停止する", "Pause for today", "仅暂停今天");
        FontFamily = new System.Windows.Media.FontFamily(language == "zh" ? "SimHei" : "ＭＳ ゴシック");
        Width = 530;
        Height = 360;
        MinWidth = 450;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(25) };
        panel.Children.Add(new TextBlock { Text = T("緊急解除", "Emergency pause", "紧急暂停"), FontSize = 23, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock
        {
            Text = T("事故や急用のため、その利用日の制限を解除します。確認文を正確に入力してください。",
                "This pauses restrictions for the rest of today. Type the confirmation phrase exactly.",
                "这将暂停今天剩余时间的限制。请准确输入确认语句。"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12)
        });
        panel.Children.Add(new TextBlock { Text = _confirmationText, FontWeight = FontWeights.SemiBold });
        _confirmation.Margin = new Thickness(0, 5, 0, 12);
        panel.Children.Add(_confirmation);
        panel.Children.Add(new TextBlock { Text = T("理由（一言以上）", "Reason (required)", "原因（必填）") });
        _reason.Margin = new Thickness(0, 5, 0, 12);
        panel.Children.Add(_reason);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var cancel = new Button { Content = T("戻る", "Back", "返回"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 10, 0) };
        cancel.Click += (_, _) =>
        {
            ButtonSound.Play();
            DialogResult = false;
        };
        var confirm = new Button { Content = T("今日だけ解除する", "Pause today", "暂停今天"), Padding = new Thickness(14, 7, 14, 7) };
        confirm.Click += (_, _) =>
        {
            ButtonSound.Play();
            if (_confirmation.Text != _confirmationText || string.IsNullOrWhiteSpace(_reason.Text))
            {
                MessageBox.Show(this,
                    T("確認文を正確に入力し、解除理由を書いてください。",
                        "Enter the confirmation phrase exactly and provide a reason.",
                        "请准确输入确认语句并填写原因。"),
                    T("確認", "Confirm", "确认"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        panel.Children.Add(buttons);
        Content = panel;
    }
}

public sealed class NoticeWindow : Window
{
    private readonly TextBlock _body;

    public NoticeWindow(string title, string message, bool fullScreen, Action bypass, string language)
    {
        string T(string ja, string en, string zh) => language switch { "en" => en, "zh" => zh, _ => ja };
        Title = title;
        FontFamily = new System.Windows.Media.FontFamily(language == "zh" ? "SimHei" : "ＭＳ ゴシック");
        Topmost = true;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(23, 36, 59));
        Foreground = Brushes.White;
        WindowStartupLocation = fullScreen ? WindowStartupLocation.CenterScreen : WindowStartupLocation.Manual;
        if (fullScreen)
        {
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
        else
        {
            Width = 410;
            Height = 220;
            ResizeMode = ResizeMode.NoResize;
            Left = SystemParameters.WorkArea.Right - Width - 20;
            Top = SystemParameters.WorkArea.Bottom - Height - 20;
        }
        var panel = new StackPanel { Margin = new Thickness(fullScreen ? 70 : 24), VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = title, FontSize = fullScreen ? 36 : 23, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
        _body = new TextBlock
        {
            Text = message, TextWrapping = TextWrapping.Wrap, FontSize = fullScreen ? 24 : 16,
            Foreground = Brushes.White, Margin = new Thickness(0, 16, 0, 20)
        };
        panel.Children.Add(_body);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var emergency = new Button { Content = T("今日だけ停止する（緊急解除）", "Pause today (emergency)", "暂停今天（紧急）"), Padding = new Thickness(15, 8, 15, 8) };
        emergency.Click += (_, _) => bypass();
        buttons.Children.Add(emergency);
        if (!fullScreen)
        {
            var close = new Button { Content = T("閉じる", "Close", "关闭"), Padding = new Thickness(15, 8, 15, 8), Margin = new Thickness(10, 0, 0, 0) };
            close.Click += (_, _) =>
            {
                ButtonSound.Play();
                Close();
            };
            buttons.Children.Add(close);
        }
        panel.Children.Add(buttons);
        Content = panel;
    }

    public void UpdateMessage(string message) => _body.Text = message;
}
