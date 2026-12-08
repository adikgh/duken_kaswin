using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BerikKassa.Core;

namespace BerikKassa.Views;

// Сенсорлы экранға арналған сандық пернетақта (клавиатурасыз касса).
// Белсенді (фокустағы) сан өрісіне жазады; ондай өріс болмаса — target-қа.
public static class Numpad
{
    public static UniformGrid For(TextBox target, double keyHeight = 58)
    {
        var mode = NumInput.ModeOf(target) ?? "int";
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 12, -4, 0) };
        string mid = mode switch { "dec" => ",", "disc" => "%", _ => "C" };
        foreach (var k in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", mid, "0", "⌫" })
        {
            var b = new Button { Style = (Style)Application.Current.FindResource("PadKey"), Height = keyHeight, Content = k };
            if (k == "⌫")
                b.Content = new Viewbox { Width = 26, Height = 26, Child = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M8,5 H20 V19 H8 L2,12 Z M11,9 L16,15 M16,9 L11,15"),
                    Style = (Style)Application.Current.FindResource("Ic"), StrokeThickness = 1.8,
                } };
            if (k == "C") { b.Foreground = (Brush)Application.Current.FindResource("Muted"); b.FontSize = 20; }
            System.Windows.Automation.AutomationProperties.SetName(b, "pad " + k);
            b.Click += (_, _) => Press(Target(b, target), k);
            grid.Children.Add(b);
        }
        return grid;
    }

    // Терезедегі фокустағы сан өрісі, болмаса әдепкі
    static TextBox Target(DependencyObject from, TextBox fallback)
    {
        var w = Window.GetWindow(from);
        if (w != null && FocusManager.GetFocusedElement(w) is TextBox t && NumInput.ModeOf(t) != null && t.IsVisible) return t;
        return fallback;
    }

    static void Press(TextBox tb, string k)
    {
        var mode = NumInput.ModeOf(tb) ?? "int";
        tb.Focus();
        if (k == "C") { tb.Clear(); return; }
        if (k == "⌫")
        {
            if (tb.SelectionLength > 0) { var st = tb.SelectionStart; tb.Text = tb.Text.Remove(st, tb.SelectionLength); tb.CaretIndex = st; }
            else if (tb.CaretIndex > 0) { var st = tb.CaretIndex - 1; tb.Text = tb.Text.Remove(st, 1); tb.CaretIndex = st; }
            return;
        }
        // Бәрі белгіленген болса (өріс ашылғанда), жаңа сан ескісін ауыстырады
        var start = tb.SelectionStart;
        var next = tb.Text.Remove(start, tb.SelectionLength).Insert(start, k);
        if (next.Length > tb.MaxLength && tb.MaxLength > 0 || !NumInput.Ok(next, mode)) return;
        tb.Text = next; tb.CaretIndex = start + k.Length;
    }
}
