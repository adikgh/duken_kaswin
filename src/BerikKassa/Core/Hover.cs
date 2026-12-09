using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace BerikKassa.Core;

// Сенсорлы экран: саусақпен басқаннан кейін батырма «үстінде тұр» (hover) күйінде жабысып қалмауы керек.
// Hover.On тек нағыз тінтуір қозғалғанда true; саусақ тигенде false. Theme.xaml-дағы hover триггерлері осыған қарайды.
public static class Hover
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Hover),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);
    public static void SetOn(DependencyObject d, bool v) => d.SetValue(OnProperty, v);

    public static void Init()
    {
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewTouchDownEvent, new EventHandler<TouchEventArgs>((s, _) => Set((Window)s, false)), true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseMoveEvent, new MouseEventHandler((s, e) => { if (e.StylusDevice == null) Set((Window)s, true); }), true);
        // Тізімді шетіне дейін сырғытқанда бүкіл терезе «секірмейді»
        EventManager.RegisterClassHandler(typeof(Window), UIElement.ManipulationBoundaryFeedbackEvent, new EventHandler<ManipulationBoundaryFeedbackEventArgs>((_, e) => e.Handled = true), true);
    }

    static void Set(Window w, bool on) { if (GetOn(w) != on) SetOn(w, on); }
}

// Диалог ашық тұрғанда иесін күңгірттейді (веб-кассадағы модал фоны). Мөлдір толық экранды терезеден әлдеқайда жеңіл.
public static class Dim
{
    sealed class Shade : Adorner
    {
        static readonly Brush fill = Ui.Brush(Color.FromArgb(0x59, 0, 0, 0));
        public Shade(UIElement el) : base(el) { IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext dc)
        {
            // Мазмұнның сыртқы жиегін (Margin) қоса жабамыз
            var m = (AdornedElement as FrameworkElement)?.Margin ?? default;
            var s = AdornedElement.RenderSize;
            dc.DrawRectangle(fill, null, new Rect(-m.Left, -m.Top, s.Width + m.Left + m.Right, s.Height + m.Top + m.Bottom));
        }
    }

    static readonly Dictionary<Window, (Shade shade, int n)> on = new();

    public static void Init()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            var w = (Window)s;
            if (w.Owner is not { } o || w.ShowActivated == false || w.Tag as string == "nodim") return;
            if (on.TryGetValue(o, out var cur)) { on[o] = (cur.shade, cur.n + 1); }
            else
            {
                if (o.Content is not UIElement el || AdornerLayer.GetAdornerLayer(el) is not { } layer) return;
                var sh = new Shade(el); layer.Add(sh); on[o] = (sh, 1); Motion.Fade(sh, 160);
            }
            w.Closed += (_, _) =>
            {
                if (!on.TryGetValue(o, out var c)) return;
                if (c.n > 1) { on[o] = (c.shade, c.n - 1); return; }
                on.Remove(o);
                (VisualTreeHelper.GetParent(c.shade) as AdornerLayer)?.Remove(c.shade);
            };
        }));
    }
}
