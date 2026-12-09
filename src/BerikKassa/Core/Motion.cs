using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BerikKassa.Core;

// Веб-кассадағыдай жұмсақ қозғалыс: тек мөлдірлік пен жылжу (GPU-ға жеңіл, әлсіз компьютерде де).
//  - диалогтар мен мәзір: ашылғанда 0→1 және 12px жоғары сырғиды
//  - бет ауысқанда: мазмұн жұмсақ пайда болады (Fade)
//  - тінтуір дөңгелегі: тізімдер секірмей, жайлап айналады
public static class Motion
{
    static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
    static Duration D(int ms) => new(TimeSpan.FromMilliseconds(ms));

    public static void Init()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Enter((Window)s)));
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(Wheel));
    }

    // Мөлдір (жиегі жоқ) диалог: терезенің өзі пайда болады — ақ жарқыл болмайды
    static void Enter(Window w)
    {
        if (!w.AllowsTransparency || w.Owner == null || w.Tag as string == "nomotion") return;
        if (VisualTreeHelper.GetChildrenCount(w) == 0 || VisualTreeHelper.GetChild(w, 0) is not UIElement root) return;
        w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, D(160)) { EasingFunction = Out });
        var t = new TranslateTransform(0, 12);
        root.RenderTransform = t;
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, D(200)) { EasingFunction = Out });
    }

    // Элемент жұмсақ пайда болады
    public static void Fade(UIElement e, int ms = 150)
    {
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, D(ms)) { EasingFunction = Out });
    }

    // Оң жақтан сырғып шығатын панель (Сатылымдар чегі)
    public static void SlideIn(FrameworkElement panel, UIElement? shade)
    {
        var t = panel.RenderTransform as TranslateTransform ?? new TranslateTransform();
        panel.RenderTransform = t;
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(Math.Max(120, panel.ActualWidth > 0 ? panel.ActualWidth : panel.Width) * .35, 0, D(220)) { EasingFunction = Out });
        Fade(panel, 160);
        if (shade != null) Fade(shade, 180);
    }

    // ---------- Жайлап айналу ----------
    static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached("Target", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN));
    static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached("Offset", typeof(double), typeof(Motion),
        new PropertyMetadata(0.0, (d, e) => ((ScrollViewer)d).ScrollToVerticalOffset((double)e.NewValue)));

    static void Wheel(object s, MouseWheelEventArgs e)
    {
        var sv = (ScrollViewer)s;
        // Элемент бойынша айналатын (виртуалды) тізімдерге және айналмайтынға тимейміз
        var pixel = !sv.CanContentScroll || sv.TemplatedParent is ItemsControl ic && VirtualizingPanel.GetScrollUnit(ic) == ScrollUnit.Pixel;
        if (!pixel || sv.ScrollableHeight <= 0 || e.Handled) return;
        var cur = (double)sv.GetValue(TargetProperty);
        if (double.IsNaN(cur) || Math.Abs(cur - sv.VerticalOffset) > sv.ViewportHeight) cur = sv.VerticalOffset;
        var to = Math.Max(0, Math.Min(sv.ScrollableHeight, cur - e.Delta * 1.1));
        // Шетіне жетсе — ішкі тізім сыртқыға жібереді
        if (to == cur && Math.Abs(to - sv.VerticalOffset) < 0.5) return;
        e.Handled = true;
        sv.SetValue(TargetProperty, to);
        sv.SetValue(OffsetProperty, sv.VerticalOffset);
        var a = new DoubleAnimation(sv.VerticalOffset, to, D(220)) { EasingFunction = Out };
        a.Completed += (_, _) => { if ((double)sv.GetValue(TargetProperty) == to) sv.SetValue(TargetProperty, double.NaN); };
        sv.BeginAnimation(OffsetProperty, a);
    }
}
