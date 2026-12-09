using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BerikKassa.Core;

namespace BerikKassa.Views;

// Шағын терезелер: сан/мәтін сұрау, салмақ, таңдау, растау, хабар. Бәрі Berik «Dlg» стилімен.
public static class Ask
{
    static T R<T>(string key) => (T)Application.Current.FindResource(key);

    public static Window Shell(Window owner, string title, UIElement body, double width = 420)
    {
        var w = new Window { Owner = owner, Title = title, Style = R<Style>("Dlg"), WindowStartupLocation = WindowStartupLocation.CenterOwner };
        w.Content = new Border { Width = width, Child = body };
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { w.DialogResult = false; e.Handled = true; } };
        return w;
    }

    public static Button Ok(string text, Action click, string style = "WebBtn")
    {
        var b = new Button { Content = text, Style = R<Style>(style), Margin = new Thickness(0, 18, 0, 0), IsDefault = true };
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        System.Windows.Automation.AutomationProperties.SetAutomationId(b, "AskOk");
        b.Click += (_, _) => click();
        return b;
    }

    public static TextBlock Label(string text, double top = 0) =>
        new() { Text = text, FontSize = 13, Foreground = R<Brush>("Muted"), Margin = new Thickness(0, top, 0, 8), TextWrapping = TextWrapping.Wrap };

    public static string? Text(Window owner, string title, string label, string value, string? num = null)
    {
        var box = new TextBox { Style = R<Style>("FormField"), Text = value };
        if (num != null) NumInput.Only(box, num);
        var pad = num == null ? null : Numpad.For(box);
        System.Windows.Automation.AutomationProperties.SetAutomationId(box, "AskBox");
        var body = new StackPanel();
        body.Children.Add(Label(label));
        body.Children.Add(box);
        if (pad != null) body.Children.Add(pad);
        Window w = null!;
        body.Children.Add(Ok(Lng.T("Сақтау"), () => w.DialogResult = true));
        w = Shell(owner, title, body);
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? box.Text : null;
    }

    public static double? Number(Window owner, string title, string label, string value, bool allowDecimal = false)
    {
        while (true)
        {
            var s = Text(owner, title, label, value, allowDecimal ? "dec" : "int");
            if (s == null) return null;
            if (TryNum(s, out var v)) return allowDecimal ? v : Math.Round(v);
            value = s;
        }
    }

    static bool TryNum(string s, out double v) =>
        double.TryParse(s.Replace(',', '.').Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0;

    // Салмақ (кг): үлкен өріс, жылдам чиптер, ±0.1 қадам, сома бірден көрінеді
    public static double? Weight(Window owner, string name, long price, double value = 0, string unit = "кг")
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = Money.Fmt(price) + " / " + unit, FontSize = 15, Foreground = R<Brush>("Muted"), Margin = new Thickness(0, 0, 0, 14) });

        var row = new DockPanel();
        Button Step(string ic, double d)
        {
            var b = new Button { Style = R<Style>("Sq"), Width = 60, Height = 60, Margin = d < 0 ? new Thickness(0, 0, 10, 0) : new Thickness(10, 0, 0, 0) };
            b.Content = new Viewbox { Width = 20, Height = 20, Child = new System.Windows.Shapes.Path { Data = R<Geometry>(ic), Style = R<Style>("Ic"), StrokeThickness = 2.4 } };
            DockPanel.SetDock(b, d < 0 ? Dock.Left : Dock.Right);
            return b;
        }
        var minus = Step("IcMinus", -1); var plus = Step("IcPlus", 1);
        var box = NumInput.Only(new TextBox { Style = R<Style>("BigField"), Tag = "0.000 " + unit, Text = value > 0 ? value.ToString("0.###", CultureInfo.InvariantCulture) : "", HorizontalContentAlignment = HorizontalAlignment.Center }, "dec");
        System.Windows.Automation.AutomationProperties.SetAutomationId(box, "AskBox");
        row.Children.Add(minus); row.Children.Add(plus); row.Children.Add(box);
        body.Children.Add(row);

        double Cur() => TryNum(box.Text, out var v) ? v : 0;
        void Set(double v) { box.Text = Math.Max(0, Math.Round(v, 3)).ToString("0.###", CultureInfo.InvariantCulture); box.CaretIndex = box.Text.Length; box.Focus(); }
        minus.Click += (_, _) => Set(Cur() - 0.1);
        plus.Click += (_, _) => Set(Cur() + 0.1);

        var chips = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6, Margin = new Thickness(0, 12, -8, 0) };
        foreach (var k in new[] { 0.1, 0.25, 0.5, 1, 1.5, 2 })
        {
            var c = new Button { Style = R<Style>("Chip"), MinWidth = 0, Padding = new Thickness(4, 0, 4, 0), Content = k.ToString("0.##", CultureInfo.InvariantCulture) + " " + unit };
            c.Click += (_, _) => Set(k);
            chips.Children.Add(c);
        }
        body.Children.Add(chips);
        body.Children.Add(Numpad.For(box, 54));

        var sum = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = R<Brush>("GreenInk") };
        var sumBox = new Border
        {
            Background = R<Brush>("GreenBg"), CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 12, 20, 12), Margin = new Thickness(0, 10, 0, 0),
            Child = new DockPanel { Children = { new TextBlock { Text = Lng.T("Сомасы"), FontSize = 18, Foreground = R<Brush>("GreenInk"), VerticalAlignment = VerticalAlignment.Center } } },
        };
        DockPanel.SetDock(sum, Dock.Right);
        ((DockPanel)sumBox.Child).Children.Insert(0, sum);
        body.Children.Add(sumBox);
        void Upd() => sum.Text = Money.Fmt((long)Math.Round(Cur() * price));
        box.TextChanged += (_, _) => Upd();
        Upd();

        Window w = null!;
        var err = new TextBlock { Foreground = R<Brush>("Red"), Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(err);
        body.Children.Add(Ok(Lng.T("Себетке қосу"), () => { if (Cur() > 0) w.DialogResult = true; else err.Text = Lng.T("Мөлшерін енгізіңіз"); }));
        w = Shell(owner, name, body, 500);
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? Math.Round(Cur(), 3) : null;
    }

    // Растау: «Иә» батырмасы қызыл (danger) не жасыл
    public static bool Confirm(Window owner, string title, string text, string okText, bool danger = false)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = text, FontSize = 16, TextWrapping = TextWrapping.Wrap, Foreground = R<Brush>("Text2") });
        Window w = null!;
        var ok = Ok(okText, () => w.DialogResult = true, danger ? "RedBtn" : "WebBtn");
        body.Children.Add(ok);
        w = Shell(owner, title, body);
        return w.ShowDialog() == true;
    }

    // Тізімнен таңдау: әр жол — үлкен ақ батырма
    public static int Choose(Window owner, string title, List<string> items, string? okText = null)
    {
        okText ??= Lng.T("Ашу");
        if (items.Count == 0) { Toast(owner, Lng.T("Бос")); return -1; }
        int pick = -1;
        Window w = null!;
        var list = new StackPanel();
        for (int i = 0; i < items.Count; i++)
        {
            int n = i;
            var b = new Button { Style = R<Style>("MenuRow"), Content = items[i], Height = 52, FontSize = 16, Margin = new Thickness(0, 0, 0, 6) };
            b.Click += (_, _) => { pick = n; w.DialogResult = true; };
            list.Children.Add(b);
        }
        var sv = new ScrollViewer { Content = list, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        w = Shell(owner, title, sv, 460);
        return w.ShowDialog() == true ? pick : -1;
    }

    // Рұқсат: кассирде болмаса, рұқсаты бар қызметкердің (директор, менеджер) PIN-і сұралады (веб-кассадағы perm_post сияқты)
    public static bool Perm(Window owner, Staff who, string flag, string title)
    {
        if (Store.Can(who, flag)) return true;
        while (true)
        {
            var pin = Text(owner, title, Lng.T("Рұқсат жоқ. Директор не менеджер PIN-кодын енгізіңіз"), "", "int");
            if (pin == null) return false;
            var s = Store.StaffByPin(pin.Trim());
            if (s != null && Store.Can(s, flag)) return true;
            Toast(owner, s == null ? Lng.T("PIN дұрыс емес") : s.Name + Lng.T(": бұл әрекетке рұқсат жоқ"));
        }
    }

    // Әмбебап тауар (еркін баға): базада жоқ тауар, атауы міндетті емес, бағасы міндетті. Қалдыққа әсер етпейді
    public static (string Name, long Price)? FreeItem(Window owner, string? hint = null)
    {
        var name = new TextBox { Style = R<Style>("FormField"), Text = "" };
        var price = new TextBox { Style = R<Style>("FormField"), FontSize = 22, Text = "" };
        NumInput.Only(price, "int");
        System.Windows.Automation.AutomationProperties.SetAutomationId(name, "FreeName");
        System.Windows.Automation.AutomationProperties.SetAutomationId(price, "FreePrice");
        var body = new StackPanel();
        body.Children.Add(Label(hint ?? Lng.T("Тізімде жоқ тауар: бағасын жазыңыз")));
        body.Children.Add(Label(Lng.T("Атауы (міндетті емес)")));
        body.Children.Add(name);
        body.Children.Add(Label(Lng.T("Бағасы, ₸"), 12));
        body.Children.Add(price);
        body.Children.Add(Numpad.For(price));
        Window w = null!;
        body.Children.Add(Ok(Lng.T("Қосу"), () =>
        {
            if (!TryNum(price.Text, out var v) || v <= 0 || v > 100000000) { Toast(w, Lng.T("Бағасын жазыңыз")); price.Focus(); return; }
            w.DialogResult = true;
        }));
        w = Shell(owner, Lng.T("Еркін баға"), body);
        w.Loaded += (_, _) => price.Focus();
        if (w.ShowDialog() != true) return null;
        var n = System.Text.RegularExpressions.Regex.Replace(name.Text.Trim(), @"\s+", " ");
        if (n.Length > 80) n = n.Substring(0, 80);
        TryNum(price.Text, out var pv);
        return (n == "" ? Lng.T("Әмбебап тауар") : n, (long)Math.Round(pv));
    }

    // Жеңілдік: бір жол дайын батырма [Жоқ] [5%] [10%] [15%] [20%] [Басқа]. Дайынын басса — бірден қолданылады.
    // «Басқа»: % не ₸ және сан пернетақтасы. Нәтиже — жеңілдік сомасы (₸), null — бас тартты
    public static long? Discount(Window owner, long subtotal, long current)
    {
        Window w = null!;
        long? result = null;
        var body = new StackPanel();
        var info = new TextBlock { FontSize = 15, Margin = new Thickness(0, 0, 0, 14) };
        void Info(long d)
        {
            info.Inlines.Clear();
            info.Inlines.Add(new System.Windows.Documents.Run(Lng.T("Сома ") + Money.Fmt(subtotal)) { Foreground = R<Brush>("Muted") });
            if (d > 0) info.Inlines.Add(new System.Windows.Documents.Run("  −" + Money.Fmt(d)) { Foreground = R<Brush>("Red") });
            info.Inlines.Add(new System.Windows.Documents.Run("  →  " + Money.Fmt(subtotal - d)) { FontWeight = FontWeights.Bold });
        }
        Info(current);
        body.Children.Add(info);

        long Pct(int p) => (long)Math.Round(subtotal * p / 100.0);
        var chips = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6, Margin = new Thickness(0, 0, -8, 0) };
        var other = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (t, p) in new[] { (Lng.T("Жоқ"), 0), ("5%", 5), ("10%", 10), ("15%", 15), ("20%", 20), (Lng.T("Басқа"), -1) })
        {
            var rb = new RadioButton { Style = R<Style>("Seg"), Padding = new Thickness(2, 0, 2, 0), GroupName = "disc", Content = t,
                IsChecked = p >= 0 ? current == Pct(p) && (p > 0 || current == 0) : false };
            System.Windows.Automation.AutomationProperties.SetAutomationId(rb, "Disc" + (p < 0 ? "Other" : p.ToString()));
            var pv = p;
            // Бір басу — бірден қолданылады (Checked: жаңа таңдау, Click: бұрын таңдалғанын қайта басу)
            void Pick()
            {
                if (pv < 0) { other.Visibility = Visibility.Visible; return; }
                if (result != null) return;
                result = Pct(pv); w.DialogResult = true;
            }
            rb.Checked += (_, _) => Pick();
            rb.Click += (_, _) => Pick();
            chips.Children.Add(rb);
        }
        body.Children.Add(chips);

        // Басқа: % / ₸
        var kind = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -8, 0) };
        var rp = new RadioButton { Style = R<Style>("Seg"), GroupName = "dk", Content = "%", IsChecked = true };
        var rm = new RadioButton { Style = R<Style>("Seg"), GroupName = "dk", Content = "₸" };
        kind.Children.Add(rp); kind.Children.Add(rm);
        var box = new TextBox { Style = R<Style>("FormField"), FontSize = 22 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(box, "DiscBox");
        NumInput.Only(box, "int");
        long Calc() { var v = Money.Parse(box.Text); return rp.IsChecked == true ? Pct((int)Math.Min(100, v)) : Math.Min(v, subtotal); }
        box.TextChanged += (_, _) => Info(Calc());
        rp.Checked += (_, _) => Info(Calc()); rm.Checked += (_, _) => Info(Calc());
        other.Children.Add(kind);
        other.Children.Add(box);
        other.Children.Add(Numpad.For(box));
        other.Children.Add(Ok(Lng.T("Қолдану"), () => { result = Calc(); w.DialogResult = true; }));
        body.Children.Add(other);

        w = Shell(owner, Lng.T("Жеңілдік"), body, 480);
        other.IsVisibleChanged += (_, _) => { if (other.IsVisible) box.Focus(); };
        return w.ShowDialog() == true ? result : null;
    }

    // Төменгі бұрышта 3 секундтық хабар
    public static void Toast(Window owner, string text)
    {
        var t = new Window
        {
            Owner = owner, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, SizeToContent = SizeToContent.WidthAndHeight,
            Content = new Border
            {
                Background = R<Brush>("Ink"), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 12, 18, 12),
                Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 15, MaxWidth = 520, TextWrapping = TextWrapping.Wrap },
            },
        };
        t.Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            t.Left = wa.Left + (wa.Width - t.ActualWidth) / 2; t.Top = wa.Bottom - t.ActualHeight - 40;
        };
        t.Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => { timer.Stop(); t.Close(); };
        timer.Start();
    }
}
