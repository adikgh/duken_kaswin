using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BerikKassa.Data;

namespace BerikKassa.Core;

// Экран өлшемі (масштаб) және мәтін өлшемі: барлық терезеге бірден қолданылады.
//   ui_scale    — бәрі бірге үлкейеді (батырма, мәтін, терезе)
//   ui_fontsize — тек мәтін (батырма өлшемі өзгермейді)
// Шрифт түрі өзгермейді: әрқашан Berik-тің Nunito шрифті.
public static class Look
{
    public const string DefScale = "100", DefFontSize = "100";
    static double Pct(string k, double min, double max) => (double.TryParse(Db.Get(k, "100"), out var s) ? Math.Max(min, Math.Min(max, s)) : 100) / 100;
    public static double Scale => Pct("ui_scale", 70, 175);
    public static double FontK => Pct("ui_fontsize", 80, 150);

    // Элементтің бастапқы (дизайндағы) мәтін өлшемі
    static readonly DependencyProperty BaseProperty = DependencyProperty.RegisterAttached("Base", typeof(double), typeof(Look), new PropertyMetadata(0.0));

    public static void Init()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Apply((Window)s)));
        // Әр мәтін элементі экранға шыққанда өз өлшемін алады (виртуалды тізім жолдары да)
        var h = new RoutedEventHandler((s, _) => Size((DependencyObject)s));
        EventManager.RegisterClassHandler(typeof(TextBlock), FrameworkElement.LoadedEvent, h);
        EventManager.RegisterClassHandler(typeof(Control), FrameworkElement.LoadedEvent, h);
    }

    static void Size(DependencyObject d)
    {
        var p = TextElement.FontSizeProperty;
        var b = (double)d.GetValue(BaseProperty);
        if (b == 0)
        {
            // Өлшемін ата-анасынан алатын элементке тимейміз: ата-анасы өзгерсе, ол да өзгереді
            var src = DependencyPropertyHelper.GetValueSource(d, p).BaseValueSource;
            if (src is BaseValueSource.Default or BaseValueSource.Inherited) return;
            if (FontK == 1) return;
            b = (double)d.GetValue(p);
            d.SetValue(BaseProperty, b);
        }
        var want = Math.Round(b * FontK, 1);
        if ((double)d.GetValue(p) != want) d.SetValue(p, want);
    }

    static void Walk(DependencyObject d)
    {
        if (d is TextBlock or Control) Size(d);
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(d); i < n; i++) Walk(VisualTreeHelper.GetChild(d, i));
    }

    public static void Apply(Window w)
    {
        // Шаблонның түбірін масштабтаймыз: оң жақ панельдер (төлем) де бірге үлкейеді
        if (VisualTreeHelper.GetChildrenCount(w) > 0 && VisualTreeHelper.GetChild(w, 0) is FrameworkElement root)
            root.LayoutTransform = Math.Abs(Scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(Scale, Scale);
    }

    public static void ApplyAll() { foreach (Window w in Application.Current.Windows) { Apply(w); Walk(w); } }
}
