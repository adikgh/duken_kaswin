using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BerikKassa.Core;

// Ашылу беті: логотип, атау, күй жазуы және жүгіретін жолақ.
// Терезелер ауысқанда (PIN → касса, кассир ауысқанда) артта тұрады: жұмыс үстелі жылт етіп көрінбейді.
public static class Splash
{
    static Window? win;
    static TextBlock? status;

    public static void Show(string? text = null)
    {
        if (win != null) { Status(text); return; }
        var bg = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF3));
        var logo = new Border
        {
            Width = 76, Height = 76, CornerRadius = new CornerRadius(20), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")), Stretch = Stretch.UniformToFill },
        };
        RenderOptions.SetBitmapScalingMode(logo.Child, BitmapScalingMode.HighQuality);
        status = new TextBlock { Text = text ?? "", FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x80, 0x7C)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };

        // Жолақ: сұр трек бойымен жасыл бөлік жүгіреді
        var run = new Border { Width = 72, Height = 5, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromRgb(0x0E, 0xA7, 0x68)), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new TranslateTransform() };
        var track = new Border { Width = 220, Height = 5, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromRgb(0xE6, 0xE8, 0xE5)), ClipToBounds = true, Margin = new Thickness(0, 24, 0, 0), Child = run };
        var anim = new DoubleAnimation(-72, 220, TimeSpan.FromMilliseconds(1300)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        run.RenderTransform.BeginAnimation(TranslateTransform.XProperty, anim);

        var box = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        box.Children.Add(logo);
        box.Children.Add(new TextBlock { Text = "Berik Duken", FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0x1D, 0x1F, 0x1E)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) });
        box.Children.Add(status);
        box.Children.Add(track);

        win = new Window
        {
            Title = "Berik Duken", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowState = WindowState.Maximized,
            Background = bg, Content = box, ShowActivated = true,
            FontFamily = (FontFamily)Application.Current.FindResource("Font"),
        };
#if DEBUG
        // тексеру: экраннан тыс, фокус алмайды
        if (Environment.GetEnvironmentVariable("BERIK_SIZE") != null) { win.WindowState = WindowState.Normal; win.Width = 1366; win.Height = 768; win.Left = -5000; win.Top = 0; win.ShowActivated = false; win.ShowInTaskbar = false; win.WindowStartupLocation = WindowStartupLocation.Manual; }
#endif
        win.Show();
        // Сурет бірден салынсын (ары қарай UI ағыны біраз бос болмауы мүмкін)
        win.Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
    }

    public static void Status(string? text)
    {
        if (status == null || text == null) return;
        status.Text = text;
        status.Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
    }

    // Жаңа терезе салынып болған соң, ашылу беті ақырын жоғалады
    public static void Close()
    {
        var w = win; if (w == null) return;
        win = null; status = null;
        var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180));
        a.Completed += (_, _) => w.Close();
        w.BeginAnimation(UIElement.OpacityProperty, a);
    }

    // Терезе (PIN, касса) толық салынған соң көрінеді де, ашылу бетін жабады
    public static void Hand(Window next)
    {
        next.ContentRendered += (_, _) => Close();
    }
}
