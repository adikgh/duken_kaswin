using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BerikKassa.Core;
using BerikKassa.Hw;
using BerikKassa.Sync;

namespace BerikKassa.Views;

// Ауысым (Berik стилі): ашу, X-есеп, ақша енгізу/алу, жабу (санау + Z-есеп).
public class ShiftWindow : Window
{
    readonly Staff who;
    readonly StackPanel body = new() { Width = 560 };

    public ShiftWindow(Staff who)
    {
        this.who = who;
        Style = R<Style>("Dlg"); WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = body;
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { DialogResult = false; e.Handled = true; } };
        Build();
    }

    static T R<T>(string k) => (T)Application.Current.FindResource(k);
    static TextBlock T(string t, double size = 15, string? fg = null, bool bold = false) =>
        new() { Text = t, FontSize = size, Foreground = fg == null ? R<Brush>("Ink") : R<Brush>(fg), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };

    static Button Btn(string text, string style, string? icon, RoutedEventHandler click)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (icon != null) sp.Children.Add(new Viewbox { Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0), Child = new System.Windows.Shapes.Path { Data = R<Geometry>(icon), Style = R<Style>("Ic") } });
        sp.Children.Add(new TextBlock { Text = text });
        var b = new Button { Content = sp, Style = R<Style>(style) };
        b.Click += click;
        return b;
    }

    // Статистика карточкасы: үстінде кішкене атау, астында үлкен сан
    static Border Stat(string label, string value, string? fg = null, string bg = "Bg") => new()
    {
        Background = R<Brush>(bg), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 10, 0),
        Child = new StackPanel { Children = { T(label, 13, "Muted"), T(value, 22, fg, true) } },
    };

    void Row(Panel to, string l, long v, string? fg = null, bool bold = false, double indent = 0)
    {
        var d = new DockPanel { Margin = new Thickness(indent, 4, 0, 4) };
        var r = T(Money.Fmt(v), bold ? 17 : 15, fg, true);
        DockPanel.SetDock(r, Dock.Right); d.Children.Add(r);
        d.Children.Add(T(l, bold ? 16 : 15, bold ? null : "Text2", bold));
        to.Children.Add(d);
    }

    static Border Box(UIElement child) => new()
    {
        Background = Brushes.White, BorderBrush = R<Brush>("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
        Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(0, 14, 0, 0), Child = child,
    };

    void Build()
    {
        body.Children.Clear();
        var sh = Store.OpenShift();
        if (sh == null)
        {
            Title = "Сменаны ашу";
            body.Children.Add(T("Смена жабық. Жәшіктегі бастапқы ақшаны жазып, сменаны ашыңыз.", 15, "Text2"));
            body.Children.Add(Ask.Label("Жәшіктегі бастапқы ақша", 16));
            var open = NumInput.Only(new TextBox { Style = R<Style>("BigField"), Tag = "0 ₸" }, "int");
            body.Children.Add(open);
            body.Children.Add(Numpad.For(open, 54));
            var notes = new UniformGrid { Columns = 4, Margin = new Thickness(0, 10, -8, 0) };
            foreach (var n in new long[] { 0, 5000, 10000, 20000 })
            {
                var c = new Button { Style = R<Style>("Chip"), Content = Money.Fmt(n), MinWidth = 0 };
                c.Click += (_, _) => { open.Text = n.ToString(); open.Focus(); open.CaretIndex = open.Text.Length; };
                notes.Children.Add(c);
            }
            body.Children.Add(notes);
            var ok = Btn("Сменаны ашу", "WebBtn", "IcCheck", (_, _) => { Store.StartShift(who, Money.Parse(open.Text)); _ = SyncService.Now(); DialogResult = true; });
            ok.Margin = new Thickness(0, 12, 0, 0); ok.IsDefault = true;
            body.Children.Add(ok);
            Loaded += (_, _) => open.Focus();
            return;
        }

        var r = Store.ShiftReport(sh.Uuid);
        Title = "Смена · " + sh.Opened.Substring(8, 2) + "." + sh.Opened.Substring(5, 2) + " " + sh.Opened.Substring(11, 5) + "-ден";

        var stats = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        stats.Children.Add(Stat("Түсім", Money.Fmt(r.Total - r.Returns), "GreenInk", "GreenBg"));
        stats.Children.Add(Stat("Чек саны", r.Orders.ToString()));
        stats.Children.Add(Stat("Жәшікте", Money.Fmt(r.ExpectedCash)));
        body.Children.Add(stats);

        var pay = new StackPanel();
        Row(pay, "Қолма-қол", r.Cash); Row(pay, "Kaspi QR", r.Qr); Row(pay, "Карта", r.Card);
        if (r.Debt > 0) Row(pay, "Қарызға", r.Debt, "Amber");
        if (r.Discount > 0) Row(pay, "Жеңілдік", r.Discount);
        if (r.Returns > 0) Row(pay, $"Қайтару ({r.ReturnsCnt})", r.Returns, "Red");
        if (r.DebtPaid > 0) Row(pay, "Қарыз өтелді", r.DebtPaid, "GreenInk");
        body.Children.Add(Box(pay));

        var cash = new StackPanel();
        Row(cash, "Ашылғанда", r.OpeningCash);
        Row(cash, "+ Қолма-қол сату", r.Cash);
        if (r.DebtPaidCash > 0) Row(cash, "+ Қарыз өтеу (қолма-қол)", r.DebtPaidCash);
        Row(cash, "+ Енгізілді", r.CashIn);
        Row(cash, "− Алынды", r.CashOut);
        Row(cash, "− Қайтарылды", r.CashRet);
        cash.Children.Add(new Border { Height = 1, Background = R<Brush>("Line"), Margin = new Thickness(0, 6, 0, 4) });
        Row(cash, "Жәшікте болуы керек", r.ExpectedCash, null, true);
        body.Children.Add(Box(cash));

        var g = new UniformGrid { Columns = 3, Margin = new Thickness(0, 14, -8, 0) };
        foreach (var b in new[]
        {
            Btn("Енгізу", "GrayBtn", "IcPlus", (_, _) => Move(sh.Uuid, true)),
            Btn("Алу", "GrayBtn", "IcMinus", (_, _) => Move(sh.Uuid, false)),
            Btn("X-есеп", "GrayBtn", "IcPrint", (_, _) => Print(() => Receipt.PrintShift(r, "X-ЕСЕП"))),
        }) { b.Margin = new Thickness(0, 0, 8, 0); g.Children.Add(b); }
        body.Children.Add(g);
        var z = Btn("Сменаны жабу (Z-есеп)", "WebBtn", "IcClock", (_, _) => Close(sh.Uuid, r));
        z.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(z);
    }

    // Ақша енгізу/алу: сома мен себеп бір терезеде
    void Move(string shift, bool income)
    {
        var p = new StackPanel();
        p.Children.Add(Ask.Label("Сомасы"));
        var sum = NumInput.Only(new TextBox { Style = R<Style>("BigField"), Tag = "0 ₸" }, "int");
        p.Children.Add(sum);
        p.Children.Add(Numpad.For(sum, 54));
        p.Children.Add(Ask.Label("Себебі", 14));
        var note = new TextBox { Style = R<Style>("FormField"), Tag = income ? "Ұсақ ақша, т.б." : "Инкассация, жалақы, т.б." };
        p.Children.Add(note);
        var reasons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var s in income ? new[] { "Ұсақ ақша", "Басқа" } : new[] { "Инкассация", "Жалақы", "Шығын" })
        {
            var c = new Button { Style = R<Style>("Chip"), Content = s, Height = 40 };
            c.Click += (_, _) => note.Text = s;
            reasons.Children.Add(c);
        }
        p.Children.Add(reasons);
        Window w = null!;
        var err = T("", 14, "Red");
        p.Children.Add(err);
        p.Children.Add(Ask.Ok(income ? "Енгізу" : "Алу", () => { if (Money.Parse(sum.Text) > 0) w.DialogResult = true; else err.Text = "Соманы енгізіңіз"; }));
        w = Ask.Shell(this, income ? "Ақша енгізу" : "Ақша алу", p, 440);
        w.Loaded += (_, _) => sum.Focus();
        if (w.ShowDialog() != true) return;
        Store.CashMove(shift, who, income, Money.Parse(sum.Text), note.Text.Trim());
        Receipt.DrawerBg();
        _ = SyncService.Now();
        Build();
    }

    // Жабу: жәшіктегі ақшаны санау, айырма бірден көрінеді
    void Close(string shift, Store.Report r)
    {
        var p = new StackPanel();
        p.Children.Add(Ask.Label($"Жәшіктегі ақшаны санап жазыңыз. Күтілетіні: {Money.Fmt(r.ExpectedCash)}"));
        var cnt = NumInput.Only(new TextBox { Style = R<Style>("BigField"), Tag = Money.Fmt(r.ExpectedCash), Text = r.ExpectedCash.ToString() }, "int");
        p.Children.Add(cnt);
        p.Children.Add(Numpad.For(cnt, 54));
        var dv = T("", 24, "GreenInk", true); var dl = T("Айырма", 17, "GreenInk");
        DockPanel.SetDock(dv, Dock.Right);
        var diffBox = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 12, 18, 12), Margin = new Thickness(0, 12, 0, 0), Child = new DockPanel { Children = { dv, dl } } };
        p.Children.Add(diffBox);
        void Upd()
        {
            var d = Money.Parse(cnt.Text) - r.ExpectedCash;
            var bad = d != 0;
            dv.Text = (d > 0 ? "+" : d < 0 ? "−" : "") + Money.Fmt(Math.Abs(d));
            dl.Text = bad ? (d > 0 ? "Артық" : "Кем") : "Айырма жоқ";
            dv.Foreground = dl.Foreground = R<Brush>(bad ? "Red" : "GreenInk");
            diffBox.Background = R<Brush>(bad ? "RedBg" : "GreenBg");
        }
        cnt.TextChanged += (_, _) => Upd(); Upd();
        Window w = null!;
        p.Children.Add(Ask.Ok("Жабу және Z-есеп", () => w.DialogResult = true));
        w = Ask.Shell(this, "Сменаны жабу", p, 460);
        w.Loaded += (_, _) => { cnt.Focus(); cnt.SelectAll(); };
        if (w.ShowDialog() != true) return;
        var counted = Money.Parse(cnt.Text);
        var z = Store.CloseShift(shift, counted);
        Print(() => Receipt.PrintShift(r, $"Z-ЕСЕП № {z}", counted));
        _ = SyncService.Now();
        DialogResult = true;
    }

    void Print(Action a)
    {
        if (Receipt.Printer == "") { Ask.Toast(this, "Принтер таңдалмаған: Мәзір → Баптаулар"); return; }
        Receipt.Bg(a, err => { if (err != null) Dispatcher.BeginInvoke(() => Ask.Toast(IsVisible ? this : Owner ?? Application.Current.MainWindow, "Басылмады: " + err)); });
    }
}
