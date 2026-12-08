using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BerikKassa.Core;

// Сан өрістері: әріп жазылмайды (пернетақта, сканер, Ctrl+V бәрі сүзіледі).
// int — сома (тек сан), dec — сан/салмақ (бір нүкте не үтір), phone — телефон, disc — жеңілдік (сан не 10%)
public static class NumInput
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBox, string> modes = new();
    public static string? ModeOf(TextBox tb) => modes.TryGetValue(tb, out var m) ? m : null;

    public static T Only<T>(T tb, string mode) where T : TextBox
    {
        modes.Remove(tb); modes.Add(tb, mode);
        tb.MaxLength = mode switch { "phone" => 18, "disc" => 7, "dec" => 10, _ => 11 };
        InputMethod.SetIsInputMethodEnabled(tb, false);
        tb.PreviewTextInput += (_, e) => e.Handled = !Ok(Next(tb, e.Text), mode);
        tb.PreviewKeyDown += (_, e) => { if (e.Key == Key.Space && mode != "phone") e.Handled = true; };
        DataObject.AddPastingHandler(tb, (_, e) =>
        {
            var s = e.DataObject.GetData(typeof(string)) as string ?? "";
            if (mode == "int") s = new string(s.Where(char.IsDigit).ToArray());
            if (!Ok(Next(tb, s), mode)) { e.CancelCommand(); return; }
            if (mode == "int") { e.CancelCommand(); tb.SelectedText = s; tb.CaretIndex = tb.SelectionStart + s.Length; tb.SelectionLength = 0; }
        });
        return tb;
    }

    // Енгізгеннен кейінгі мәтін (белгіленген бөлік ауысады)
    static string Next(TextBox tb, string add) =>
        tb.Text.Remove(tb.SelectionStart, tb.SelectionLength).Insert(tb.SelectionStart, add);

    public static bool Ok(string s, string mode) => mode switch
    {
        "dec" => s.All(c => char.IsDigit(c) || c is '.' or ',') && s.Count(c => c is '.' or ',') <= 1,
        "phone" => s.All(c => char.IsDigit(c) || c is '+' or ' ' or '(' or ')' or '-'),
        "disc" => s.TrimEnd('%').All(char.IsDigit) && s.Count(c => c == '%') <= 1 && (!s.Contains('%') || s.EndsWith("%")),
        _ => s.All(char.IsDigit),
    };
}
