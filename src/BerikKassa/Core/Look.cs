using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BerikKassa.Data;

namespace BerikKassa.Core;

// Экран өлшемі (масштаб) және шрифт: барлық терезеге бірден қолданылады
public static class Look
{
    public const string DefScale = "100", DefFont = "";
    public static double Scale => (double.TryParse(Db.Get("ui_scale", DefScale), out var s) ? Math.Max(70, Math.Min(175, s)) : 100) / 100;
    public static string FontName => Db.Get("ui_font", DefFont);

    public static void Init() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Apply((Window)s)));

    public static void Apply(Window w)
    {
        var f = FontName;
        if (f == "") w.ClearValue(Control.FontFamilyProperty); else w.FontFamily = new FontFamily(f);
        // Шаблонның түбірін масштабтаймыз: оң жақ панельдер (төлем) де бірге үлкейеді
        if (VisualTreeHelper.GetChildrenCount(w) > 0 && VisualTreeHelper.GetChild(w, 0) is FrameworkElement root)
            root.LayoutTransform = Math.Abs(Scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(Scale, Scale);
    }

    public static void ApplyAll() { foreach (Window w in Application.Current.Windows) Apply(w); }
}
