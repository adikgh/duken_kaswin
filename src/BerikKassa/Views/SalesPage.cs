using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Controls.Primitives;
using Path = System.Windows.Shapes.Path;
using BerikKassa.Core;
using BerikKassa.Data;
using BerikKassa.Hw;
using BerikKassa.Sync;

namespace BerikKassa.Views;

// «Сатылымдар» беті: касса терезесінің ішінде (жоғарғы мәзір сол қалпында), веб-кассадағыдай. Жоғарыда сүзгі жолағы
// [‹ күн ›] [Қайтарулар] [Қарыз] [төлем белгілері] [Кассир] ...... [іздеу], астында кесте,
// жолды басса оң жақтан чек панелі шығады (басу, бас тарту/қайтару). Статус жоқ: төленді — сатылды.
public class SalesPage : UserControl
{
    readonly Staff who;
    readonly Window owner;
    readonly RangePicker dates = new() { Today = () => Db.Local.AddHours(-6).Date };
    bool fRet, fDebt;
    string fPm = "";
    long fCashier;
    List<Orders.SaleRow> rows = [];
    readonly Dictionary<long, string> cashiers;

    readonly StackPanel body = new();
    // Тақырып жолындағы қысқа жиынтық («33 чек · 298 191 ₸»): касса терезесі тақырыпқа қояды
    public readonly TextBlock Info = new() { FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
    TextBlock info => Info;
    readonly TextBox q = new();
    readonly WrapPanel bar = new() { Margin = new Thickness(0, 0, 0, 14) };
    Border? retTg, debtTg, cashBtn, resetBtn;
    readonly List<(Border b, string k)> seg = [];
    readonly TextBlock cashText = new() { FontSize = 15, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };

    // Оң жақ панель
    readonly Grid drawer = new() { Visibility = Visibility.Collapsed };
    Border? side; Rectangle? shade;
    readonly StackPanel dBody = new();
    readonly TextBlock dTitle = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly Button dPrint = new(), dRet = new();
    readonly TextBlock dRetText = new();
    readonly List<CheckBox> checks = [];
    OrderView? cur;
    Grid? curRow;

    static T R<T>(string k) => (T)Application.Current.FindResource(k);
    static SolidColorBrush B(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    static readonly Brush Muted = B("#767C78"), Ink = B("#1C1F1D"), Line = B("#E3E6E2"), Soft = B("#F6F7F5"), ActBg = B("#E3F5EC");

    public SalesPage(Window owner, Staff who)
    {
        this.who = who; this.owner = owner;

        using (var c = Db.Open())
            cashiers = Db.Query(c, "SELECT user_id, max(name) FROM staff WHERE user_id IS NOT NULL GROUP BY user_id", r => (r.Long(0), r.Str(1) ?? "")).ToDictionary(x => x.Item1, x => x.Item2);

        // ---- Сүзгі жолағы ----
        BuildBar();

        // ---- Кесте ----
        var table = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), BorderBrush = Line, BorderThickness = new Thickness(1), ClipToBounds = true };
        var tdock = new DockPanel();
        var th = RowGrid(); th.Background = Soft; th.MinHeight = 40;
        string[] hs = ["№", Lng.T("Күні"), Lng.T("Кассир"), Lng.T("Клиент"), Lng.T("Төлем"), Lng.T("Саны"), Lng.T("Сома"), Lng.T("Күйі"), ""];
        for (int i = 0; i < hs.Length; i++)
        {
            var t = new TextBlock { Text = hs[i], FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = Cell(i) };
            if (i is 5 or 6) t.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t, i); th.Children.Add(t);
        }
        DockPanel.SetDock(th, Dock.Top); tdock.Children.Add(th);
        tdock.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
        table.Child = tdock;

        var page = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar); page.Children.Add(table);

        BuildDrawer();
        Content = new Grid { Children = { page, drawer } };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (drawer.Visibility == Visibility.Visible) { HideDrawer(); e.Handled = true; }
        };
    }

    // Бетті ашқан сайын: бүгінгі күн, серверден жаңарту
    // Чек коды сканерленді: сол чекті тауып, панелін ашу
    public async void OpenCode(string code)
    {
        q.Text = code; Load();
        if (rows.Count == 1) { _ = Open(rows[0], (Grid)body.Children[0], null); return; }
        if (rows.Count > 0) return;
        // Ескі не басқа кассаның чегі: серверден код бойынша (бүкіл компания)
        info.Text = Lng.T("Серверден ізделуде…");
        try
        {
            var j = await Api.Call("order.php", new { api = 3, rcode = code });
            if (j["order"] == null) { info.Text = Lng.T("Чек табылмады: ") + RCode.Short(code); return; }
            info.Text = Lng.T("Серверден табылды");
            ShowDrawer(Orders.FromServer(j));
        }
        catch (ApiError ex) { info.Text = ex.Status == 404 ? Lng.T("Чек табылмады: ") + RCode.Short(code) : ex.Human; }
        catch { info.Text = Lng.T("Желі жоқ: серверден іздеу мүмкін емес"); }
    }

    public async void Refresh()
    {
        {
            HideDrawer(); Load(); q.Focus();
            if (await Orders.LoadServer()) Load(); else info.Text += Lng.T(" · желі жоқ: тек осы касса");
#if DEBUG
            if (Environment.GetEnvironmentVariable("BERIK_CAL") == "1") dates.Open();
            if (int.TryParse(Environment.GetEnvironmentVariable("BERIK_ROW"), out var ri) && ri < rows.Count) _ = Open(rows[ri], (Grid)body.Children[ri], null);
#endif
        }
    }

    // ---------- Сүзгі жолағы ----------
    void BuildBar()
    {
        // ‹ күн ›
        // Кезең: веб-кассадағы Berik күнтізбесі (жылдам батырмалар + ай торы)
        dates.Changed += Load;
        bar.Children.Add(Box(dates));

        retTg = Toggle("IcUndo", Lng.T("Қайтарулар"), () => { fRet = !fRet; Load(); });
        debtTg = Toggle("IcDebt", Lng.T("Қарыз"), () => { fDebt = !fDebt; Load(); });
        bar.Children.Add(retTg); // «Қарыз» сүзгісі алынды (қарыз кассада жоқ)

        // Төлем түрі: белгілер
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (k, ic, tip) in new[] { ("", "IcGrid", Lng.T("Барлығы")), ("cash", "IcCash", Lng.T("Қолма-қол")), ("qr", "IcQr", "Kaspi QR"), ("transfer", "IcCard", Lng.T("Карта")), ("bank", "IcBank", Lng.T("Аударым")), ("mixed", "IcLayers", Lng.T("Аралас")) })
        {
            var key = k;
            var b = Sq(ic, () => { fPm = key; Load(); }); b.ToolTip = tip;
            seg.Add((b, k)); sp.Children.Add(b);
        }
        bar.Children.Add(Box(sp));

        // Кассир: тізімнен таңдау
        var cs = new DockPanel { Width = 200, Margin = new Thickness(10, 0, 8, 0) };
        var arrow = new Path { Data = Geometry.Parse("M1,1.5 L6,6.5 L11,1.5"), Stroke = Muted, StrokeThickness = 1.6, Width = 12, Height = 8, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(arrow, Dock.Right); cs.Children.Add(arrow); cs.Children.Add(cashText);
        cashBtn = Box(cs); cashBtn.Cursor = Cursors.Hand; cashBtn.Height = 52;
        cashBtn.MouseLeftButtonUp += (_, _) =>
        {
            var ids = cashiers.OrderBy(x => x.Value).ToList();
            var pick = Ask.Choose(owner, Lng.T("Кассир"), new[] { Lng.T("Барлығы") }.Concat(ids.Select(x => x.Value)).ToList(), Lng.T("Таңдау"));
            if (pick < 0) return;
            fCashier = pick == 0 ? 0 : ids[pick - 1].Key; Load();
        };
        bar.Children.Add(cashBtn);

        resetBtn = Toggle("IcClose", Lng.T("Тазалау"), () => { dates.Set(Today, Today); fRet = fDebt = false; fPm = ""; fCashier = 0; q.Text = ""; Load(); });
        bar.Children.Add(resetBtn);

        q.Style = R<Style>("SearchField"); q.Tag = Lng.T("Чек, телефон"); q.Width = 280; q.Height = 52; q.Background = Brushes.White;
        q.TextChanged += (_, _) => Load();
        q.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Find(); };
        bar.Children.Add(q);
        // Іздеу оң жаққа тартылады
        bar.SizeChanged += (_, _) => PushSearch();
    }

    void PushSearch()
    {
        double used = bar.Children.OfType<FrameworkElement>().Where(x => x != q && x.Visibility == Visibility.Visible).Sum(x => x.ActualWidth + x.Margin.Left + x.Margin.Right);
        var gap = bar.ActualWidth - used - q.Width - 2;
        q.Margin = new Thickness(gap > 8 ? gap : 0, 0, 0, 8);
    }

    static DateTime Today => Db.Local.AddHours(-6).Date;

    static Border Box(UIElement child) => new()
    {
        Child = child, Height = 52, Padding = new Thickness(3), Margin = new Thickness(0, 0, 8, 8), Background = Brushes.White,
        BorderBrush = B("#E3E6E2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center,
    };

    static Viewbox Icon(string key, double size, Brush fg, double stroke = 1.8)
    {
        var g = Application.Current.TryFindResource(key) as Geometry ?? Extra(key);
        return new Viewbox { Width = size, Height = size, Child = new Path { Data = g, Style = R<Style>("Ic"), Stroke = fg, StrokeThickness = stroke }, VerticalAlignment = VerticalAlignment.Center };
    }

    // Тақырыпта жоқ белгілер
    static Geometry Extra(string key) => Geometry.Parse(key switch
    {
        "IcUndo" => "M9,14 L4,9 L9,4 M4,9 H14.5 A5.5,5.5 0 0 1 14.5,20 H11",
        "IcGrid" => "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z",
        "IcLayers" => "M12,3 L21,8 L12,13 L3,8 Z M3,12.5 L12,17.5 L21,12.5 M3,17 L12,22 L21,17",
        _ => "M0,0",
    });

    static StackPanel IcText(string ic, string text, Brush? fg = null) => new()
    {
        Orientation = Orientation.Horizontal,
        Children = { Icon(ic, 18, fg ?? Ink), new TextBlock { Text = text, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } },
    };

    // Бөлек белгі-батырма (40×40 → сенсорда 44)
    Border Sq(string ic, Action click)
    {
        var b = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = Icon(ic, 19, B("#545A56")) };
        b.MouseEnter += (_, _) => { if (b.Tag == null) b.Background = B("#F1F3F0"); };
        b.MouseLeave += (_, _) => { if (b.Tag == null) b.Background = Brushes.Transparent; };
        b.MouseLeftButtonUp += (_, _) => click();
        return b;
    }

    Border Toggle(string ic, string text, Action click)
    {
        var b = new Border
        {
            Height = 52, Padding = new Thickness(16, 0, 18, 0), Margin = new Thickness(0, 0, 8, 8), Background = Brushes.White, BorderBrush = B("#E3E6E2"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
        };
        b.MouseLeftButtonUp += (_, _) => click();
        b.Tag = (ic, text);
        Paint(b, false, false);
        return b;
    }

    static void Paint(Border b, bool on, bool red)
    {
        var (ic, text) = ((string, string))b.Tag;
        var bg = on ? (red ? B("#DC2626") : B("#0EA768")) : Brushes.White;
        b.Background = bg; b.BorderBrush = on ? bg : B("#E3E6E2");
        var st = IcText(ic, text, on ? Brushes.White : Muted);
        ((TextBlock)st.Children[1]).Foreground = on ? Brushes.White : Ink;
        ((TextBlock)st.Children[1]).FontWeight = FontWeights.SemiBold;
        b.Child = st;
    }

    // ---------- Кесте ----------
    static Grid RowGrid()
    {
        var g = new Grid { MinHeight = 56 };
        foreach (var w in new[] { 100.0, 150, -1.1, -1.1, -2, 64, 110, 190, 96 })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(-w, GridUnitType.Star) : new GridLength(w) });
        return g;
    }
    static Thickness Cell(int i) => i == 7 ? new Thickness(24, 0, 12, 0) : new Thickness(16, 0, 12, 0);

    void Load()
    {
        var all = Orders.Day(dates.From, dates.To, q.Text);
        rows = all.Where(r => (!fRet || r.State > 0) && (!fDebt || r.Debt > 0) && (fPm == "" || r.Kind == fPm) && (fCashier == 0 || r.UserId == fCashier)).ToList();
        var searching = q.Text.Trim() != "";

        // Сүзгі күйі
        dates.Opacity = searching ? .5 : 1;
        Paint(retTg!, fRet, false); Paint(debtTg!, fDebt, true);
        foreach (var (b, k) in seg) { var on = k == fPm; b.Tag = on ? "on" : null; b.Background = on ? ActBg : Brushes.Transparent; ((Path)((Viewbox)b.Child).Child).Stroke = on ? B("#0C8F59") : B("#545A56"); }
        cashText.Text = fCashier == 0 ? Lng.T("Кассир: барлығы") : cashiers.TryGetValue(fCashier, out var cn) ? cn : Lng.T("Кассир");
        resetBtn!.Visibility = fRet || fDebt || fPm != "" || fCashier != 0 || searching || !dates.IsToday ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(PushSearch, System.Windows.Threading.DispatcherPriority.Loaded);

        info.Inlines.Clear();
        info.Inlines.Add(new System.Windows.Documents.Run((searching ? Lng.T("Табылды: ") : "") + rows.Count + Lng.T(" чек · ")) { Foreground = Muted });
        info.Inlines.Add(new System.Windows.Documents.Run(Money.Fmt(rows.Sum(r => r.Total - r.Returned))) { FontWeight = FontWeights.SemiBold });

        body.Children.Clear(); curRow = null;
        foreach (var r in rows) body.Children.Add(Row(r));
        if (rows.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(0, 60, 0, 60), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(new TextBlock { Text = searching ? Lng.T("Табылмады") : Lng.T("Бұл күні сатылым жоқ"), FontSize = 16, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center });
            if (searching && q.Text.Trim().All(char.IsDigit))
                empty.Children.Add(new TextBlock { Text = Lng.T("Enter — серверден іздеу (") + dates.To.ToString("dd.MM") + ")", FontSize = 14, Foreground = B("#08794B"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            body.Children.Add(empty);
        }
    }

    Grid Row(Orders.SaleRow r)
    {
        var g = RowGrid();
        g.Background = Brushes.White; g.Cursor = Cursors.Hand;
        var border = new Border { BorderBrush = B("#EEF0EE"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetColumnSpan(border, 9); g.Children.Add(border);
        var mark = new Border { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Background = B("#0EA768"), Visibility = Visibility.Collapsed };
        g.Children.Add(mark);

        void Add(int col, UIElement e) { Grid.SetColumn(e, col); g.Children.Add(e); }
        TextBlock T(string s, int i, Brush? fg = null, bool bold = false, double size = 14) =>
            new() { Text = s, FontSize = size, Foreground = fg ?? Ink, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, Margin = Cell(i), TextTrimming = TextTrimming.CharacterEllipsis };

        Add(0, T(r.NumText, 0, null, true));
        var dt = T("", 1); dt.Inlines.Add(new System.Windows.Documents.Run(Dmy(r.Dt) + " ") { Foreground = Muted }); dt.Inlines.Add(new System.Windows.Documents.Run(r.Dt.Length >= 16 ? r.Dt.Substring(11, 5) : "") { FontWeight = FontWeights.SemiBold });
        Add(1, dt);
        Add(2, T(cashiers.TryGetValue(r.UserId, out var cn) ? cn : "—", 2));
        var client = string.IsNullOrEmpty(r.Name) ? Phone(r.Phone ?? "") : r.Name!;
        Add(3, T(client == "" ? "—" : client, 3, client == "" ? Muted : null));
        var pm = T(r.PayText, 4); pm.TextWrapping = TextWrapping.Wrap; pm.TextTrimming = TextTrimming.None; pm.Margin = new Thickness(16, 8, 12, 8);
        Add(4, pm);
        var qty = T(r.Qty > 0 ? r.Qty.ToString("0.###") : "—", 5); qty.HorizontalAlignment = HorizontalAlignment.Right; Add(5, qty);
        var sum = T(Money.Fmt(r.Total), 6, null, true); sum.HorizontalAlignment = HorizontalAlignment.Right; Add(6, sum);

        var st = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = Cell(7) };
        st.Children.Add(r.State == 2 ? Badge(Lng.T("Қайтарылды"), "#FDECEA", "#B42318") : r.State == 1 ? Badge(Lng.T("Жартылай қайтарылды"), "#FFF1E6", "#C2410C") : Badge(Lng.T("Сатылды"), "#E7F6EE", "#0C7A4B"));
        if (r.Queued) { var qb = Badge(Lng.T("кезекте"), "#EEF0EE", "#545A56"); qb.Margin = new Thickness(6, 0, 0, 0); qb.ToolTip = Lng.T("Серверге әлі жіберілмеген"); st.Children.Add(qb); }
        Add(7, st);

        var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 12, 0) };
        var pr = Act("IcPrint", Lng.T("Чекті басу"), () => Print(r.Uuid, r.Remote));
        acts.Children.Add(pr);
        if (r.State < 2) acts.Children.Add(Act("IcUndo", Lng.T("Қайтару"), () => _ = Open(r, g, mark)));
        Add(8, acts);

        g.MouseEnter += (_, _) => { if (curRow != g) g.Background = B("#FAFBFA"); };
        g.MouseLeave += (_, _) => { if (curRow != g) g.Background = Brushes.White; };
        g.MouseLeftButtonUp += (s, e) => { if (!IsIn(e.OriginalSource as DependencyObject, acts)) _ = Open(r, g, mark); };
        return g;
    }

    Border Act(string ic, string tip, Action click)
    {
        var b = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip, Child = Icon(ic, 18, B("#545A56")) };
        b.MouseEnter += (_, _) => b.Background = B("#E6E8E4");
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    static Border Badge(string text, string bg, string fg) => new()
    {
        Background = B(bg), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = B(fg) },
    };

    static string Dmy(string dt) => dt.Length >= 10 ? dt.Substring(8, 2) + "." + dt.Substring(5, 2) + "." + dt.Substring(0, 4) : "";
    static string Phone(string p)
    {
        var d = new string(p.Where(char.IsDigit).ToArray());
        if (d.Length == 11 && (d[0] == '7' || d[0] == '8')) d = d.Substring(1);
        return d.Length == 10 ? $"8 ({d.Substring(0, 3)}) {d.Substring(3, 3)}-{d.Substring(6, 2)}-{d.Substring(8)}" : p;
    }
    static bool IsIn(DependencyObject? d, DependencyObject parent)
    {
        for (var x = d; x != null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x == parent) return true;
        return false;
    }

    // Нөмір бойынша серверден (веб-касса не басқа касса, таңдалған күн)
    async Task Find()
    {
        var s = q.Text.Trim();
        // Толық чек коды не қысқа «01-0069» (таңдалған соңғы күн бойынша) — серверден
        if (rows.Count == 0 && (RCode.Ok(s) || System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{2}-\d{1,4}$")))
        {
            if (RCode.Ok(s)) { OpenCode(s); return; }
            info.Text = Lng.T("Серверден ізделуде…");
            try
            {
                var j = await Api.Call("order.php", new { api = 3, rcode = s.Substring(0, 3) + s.Substring(3).PadLeft(4, '0'), date = dates.To.ToString("yyyy-MM-dd") });
                if (j["order"] == null) { info.Text = Lng.T("Серверде табылмады"); return; }
                info.Text = Lng.T("Серверден табылды"); ShowDrawer(Orders.FromServer(j));
            }
            catch (ApiError ex) { info.Text = ex.Status == 404 ? Lng.T("Серверде табылмады") : ex.Human; }
            catch { info.Text = Lng.T("Желі жоқ: серверден іздеу мүмкін емес"); }
            return;
        }
        if (rows.Count > 0 || s == "" || !s.All(char.IsDigit)) { if (rows.Count == 1) _ = Open(rows[0], (Grid)body.Children[0], null); return; }
        info.Text = Lng.T("Серверден ізделуде…");
        try
        {
            var j = await Api.Call("order.php", new { api = 3, number = long.Parse(s), date = dates.To.ToString("yyyy-MM-dd") });
            if (j["order"] == null && j["many"] is System.Text.Json.Nodes.JsonArray many)
            {
                var pick = Ask.Choose(owner, Lng.T("Бірнеше чек табылды"), many.Select(m => $"№ {m!["number"]} · {m["ins_dt"]} · {Money.Fmt(Money.Parse(m["total"]?.ToString()))}").ToList());
                if (pick < 0) return;
                j = await Api.Call("order.php", new { api = 3, uuid = many[pick]!["uuid"]!.ToString() });
            }
            if (j["order"] == null) { info.Text = Lng.T("Серверде табылмады"); return; }
            info.Text = Lng.T("Серверден табылды");
            ShowDrawer(Orders.FromServer(j));
        }
        catch (ApiError ex) { info.Text = ex.Human; }
        catch { info.Text = Lng.T("Желі жоқ: серверден іздеу мүмкін емес"); }
    }

    // ---------- Оң жақ панель (чек) ----------
    void BuildDrawer()
    {
        var dim = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x66, 0x1C, 0x1F, 0x1D)) };
        dim.MouseLeftButtonUp += (_, _) => HideDrawer();
        var close = new Button { Style = R<Style>("CloseBtn"), Command = null };
        close.Click += (_, _) => HideDrawer();
        var top = new DockPanel { Margin = new Thickness(32, 22, 24, 18) };
        DockPanel.SetDock(close, Dock.Right); top.Children.Add(close); top.Children.Add(dTitle);
        var topB = new Border { BorderBrush = B("#EEF0EE"), BorderThickness = new Thickness(0, 0, 0, 1), Child = top };

        dPrint.Style = R<Style>("GrayBtn"); dPrint.Height = 56; dPrint.Content = IcText("IcPrint", Lng.T("Чекті басу"));
        dPrint.Click += (_, _) => { if (cur != null) Print(cur.Uuid, cur.Remote); };
        dRet.Style = R<Style>("DangerBtn"); dRet.Height = 56; dRet.Content = dRetText;
        dRet.Click += (_, _) => Return();
        var btns = new Grid { Margin = new Thickness(32, 14, 32, 22) };
        btns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        btns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        btns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        Grid.SetColumn(dRet, 2); btns.Children.Add(dPrint); btns.Children.Add(dRet);
        var btnB = new Border { BorderBrush = B("#EEF0EE"), BorderThickness = new Thickness(0, 1, 0, 0), Child = btns };

        var panel = new DockPanel();
        DockPanel.SetDock(topB, Dock.Top); DockPanel.SetDock(btnB, Dock.Bottom);
        panel.Children.Add(topB); panel.Children.Add(btnB);
        panel.Children.Add(new ScrollViewer { Content = dBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(32, 16, 32, 16) });
        side = new Border { Width = 470, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.White, Child = panel };
        shade = dim;
        drawer.Children.Add(dim); drawer.Children.Add(side);
    }

    async Task Open(Orders.SaleRow r, Grid row, Border? mark)
    {
        if (curRow != null) { curRow.Background = Brushes.White; foreach (var m in curRow.Children.OfType<Border>().Where(b => b.Width == 3)) m.Visibility = Visibility.Collapsed; }
        curRow = row; row.Background = B("#F1F3F0");
        if (mark != null) mark.Visibility = Visibility.Visible;
        if (!r.Remote) { if (Orders.Get(r.Uuid) is OrderView o) { o.Number = r.Number; o.RCode ??= r.RCode; ShowDrawer(o); } return; }
        try
        {
            var j = await Api.Call("order.php", new { api = 3, uuid = r.Uuid });
            if (j["order"] == null) { Ask.Toast(owner, Lng.T("Серверде табылмады")); return; }
            ShowDrawer(Orders.FromServer(j));
        }
        catch (ApiError ex) { Ask.Toast(owner, ex.Human); }
        catch { Ask.Toast(owner, Lng.T("Желі жоқ")); }
    }

    void HideDrawer()
    {
        drawer.Visibility = Visibility.Collapsed; cur = null;
        if (curRow != null) { curRow.Background = Brushes.White; foreach (var m in curRow.Children.OfType<Border>().Where(b => b.Width == 3)) m.Visibility = Visibility.Collapsed; curRow = null; }
        q.Focus();
    }

    void ShowDrawer(OrderView o)
    {
        cur = o; checks.Clear(); dBody.Children.Clear();
        dTitle.Text = "№ " + o.NumText;
        var d = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        d.Children.Add(new TextBlock { Text = Dmy(o.Dt) + " " + o.Time, FontSize = 15, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        bool part = o.Lines.Any(l => l.Returned > 0) || o.ReturnedSum > 0;
        d.Children.Add(o.FullyReturned ? Badge(Lng.T("Қайтарылды"), "#FDECEA", "#B42318") : part ? Badge(Lng.T("Жартылай қайтарылды"), "#FFF1E6", "#C2410C") : Badge(Lng.T("Сатылды"), "#E7F6EE", "#0C7A4B"));
        if (o.Remote) { var sb = Badge(Lng.T("сервер"), "#EEF0EE", "#545A56"); sb.Margin = new Thickness(6, 0, 0, 0); d.Children.Add(sb); }
        dBody.Children.Add(d);

        // Кассир · Клиент · Төлем
        var cards = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 0, -4, 18) };
        var client = (o.ClientName is { Length: > 0 } cn ? cn + "\n" : "") + (string.IsNullOrEmpty(o.Phone) ? "—" : Phone(o.Phone!));
        foreach (var (k, v) in new[] { (Lng.T("Кассир"), cashiers.TryGetValue(o.UserId, out var nm) ? nm : "—"), (Lng.T("Клиент"), client), (Lng.T("Төлем"), PayName(o)) })
            cards.Children.Add(new Border
            {
                Background = Soft, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 12), Margin = new Thickness(4, 0, 4, 0),
                Child = new StackPanel { Children = { new TextBlock { Text = k, FontSize = 11, Foreground = Muted }, new TextBlock { Text = v, FontSize = 14, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap } } },
            });
        dBody.Children.Add(cards);

        // Чек жолдары
        dBody.Children.Add(new TextBlock { Text = Lng.T("Чек"), FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        dBody.Children.Add(new Border { Height = 1, Background = B("#E6E8E4") });
        foreach (var l in o.Lines)
        {
            var g = new Grid { MinHeight = 58, Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (l.Left > 0 && !o.FullyReturned)
            {
                var cb = new CheckBox { Tag = l, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                cb.Checked += (_, _) => RetState(); cb.Unchecked += (_, _) => RetState();
                checks.Add(cb); g.Children.Add(cb);
                g.MouseLeftButtonUp += (_, e) => { if (!IsIn(e.OriginalSource as DependencyObject, cb)) cb.IsChecked = cb.IsChecked != true; };
                g.Cursor = Cursors.Hand;
            }
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 10, 8) };
            left.Children.Add(new TextBlock { Text = l.Name, FontSize = 15, TextWrapping = TextWrapping.Wrap });
            var sub = new TextBlock { FontSize = 12, Foreground = Muted, Margin = new Thickness(0, 2, 0, 0) };
            sub.Inlines.Add(new System.Windows.Documents.Run((l.Weight is double w ? w.ToString("0.###") + " " + (l.UnitName ?? Lng.T("кг")) : l.Qty.ToString("0.###")) + " × " + Money.Fmt(l.Weight is double w2 && w2 > 0 ? (long)Math.Round(l.Sum / w2) : l.Unit)));
            if (l.Returned > 0) sub.Inlines.Add(new System.Windows.Documents.Run(Lng.T("  · қайтарылды ") + l.Returned.ToString("0.###")) { Foreground = B("#B42318") });
            left.Children.Add(sub);
            Grid.SetColumn(left, 1); g.Children.Add(left);
            var s = new TextBlock { Text = Money.Fmt(l.Sum), FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            if (l.Left <= 0) { s.Foreground = Muted; s.TextDecorations = TextDecorations.Strikethrough; }
            Grid.SetColumn(s, 2); g.Children.Add(s);
            dBody.Children.Add(g);
            dBody.Children.Add(new Border { Height = 1, Background = B("#EEF0EE") });
        }

        // Жиынтық
        var sums = new StackPanel();
        void SumRow(string k, long v, bool sub = false, string? color = null)
        {
            var dp = new DockPanel { Margin = new Thickness(0, sub ? 4 : 8, 0, sub ? 4 : 8) };
            var val = new TextBlock { Text = (v < 0 ? "−" : "") + Money.Fmt(Math.Abs(v)), FontSize = sub ? 13 : 15, Foreground = color != null ? B(color) : Ink };
            DockPanel.SetDock(val, Dock.Right); dp.Children.Add(val);
            dp.Children.Add(new TextBlock { Text = (sub ? "· " : "") + k, FontSize = sub ? 13 : 15, Foreground = sub ? Muted : B("#545A56"), Margin = new Thickness(sub ? 12 : 0, 0, 0, 0) });
            sums.Children.Add(dp);
        }
        SumRow(Lng.T("Сома"), o.Total + o.Discount);
        if (o.Discount > 0) SumRow(Lng.T("Жеңілдік"), -o.Discount, false, "#B42318");
        var paid = o.Cash + o.Qr + o.Card + o.Bank;
        SumRow(Lng.T("Төленді"), paid);
        var parts = new[] { o.Cash, o.Qr, o.Card, o.Bank, o.Debt }.Count(x => x > 0) > 1;
        if (o.Cash > 0 && parts) SumRow(Lng.T("Қолма-қол"), o.Cash, true);
        if (o.Qr > 0 && parts) SumRow("Kaspi QR", o.Qr, true);
        if (o.Card > 0 && parts) SumRow(Lng.T("Карта"), o.Card, true);
        if (o.Bank > 0 && parts) SumRow(Lng.T("Аударым"), o.Bank, true);
        if (o.Debt > 0) SumRow(Lng.T("Қарызға"), o.Debt, true);
        if (o.ReturnedSum > 0) SumRow(Lng.T("Қайтарылды"), -o.ReturnedSum);
        sums.Children.Add(new Border { Height = 1, Background = B("#E6E8E4"), Margin = new Thickness(0, 8, 0, 8) });
        var net = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
        var nv = new TextBlock { Text = Money.Fmt(o.Total - o.ReturnedSum), FontSize = 22, FontWeight = FontWeights.Bold };
        DockPanel.SetDock(nv, Dock.Right); net.Children.Add(nv);
        net.Children.Add(new TextBlock { Text = Lng.T("Таза"), FontSize = 17, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        sums.Children.Add(net);
        dBody.Children.Add(new Border { Background = B("#FAFBFA"), BorderBrush = B("#E3E6E2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 8, 16, 10), Margin = new Thickness(0, 16, 0, 12), Child = sums });

        if (o.Debt > 0)
        {
            var t = new TextBlock { FontSize = 14, Foreground = B("#B45309"), TextWrapping = TextWrapping.Wrap };
            t.Inlines.Add(new System.Windows.Documents.Run(Lng.T("Қарызға берілген сома: "))); t.Inlines.Add(new System.Windows.Documents.Run(Money.Fmt(o.Debt)) { FontWeight = FontWeights.Bold });
            if (o.DebtRest > 0 && o.DebtRest != o.Debt) { t.Inlines.Add(new System.Windows.Documents.Run(Lng.T(" · қалдығы "))); t.Inlines.Add(new System.Windows.Documents.Run(Money.Fmt(o.DebtRest)) { FontWeight = FontWeights.Bold }); }
            dBody.Children.Add(new Border { Background = B("#FFF4E5"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 16), Child = t });
        }

        if (o.Returns.Count > 0)
        {
            dBody.Children.Add(new TextBlock { Text = Lng.T("Қайтарулар"), FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 8) });
            foreach (var r in o.Returns)
            {
                var top = new DockPanel();
                var tv = new TextBlock { Text = "−" + Money.Fmt(r.Total), FontWeight = FontWeights.Bold, Foreground = B("#B42318") };
                DockPanel.SetDock(tv, Dock.Right); top.Children.Add(tv);
                var tl = new TextBlock();
                tl.Inlines.Add(new System.Windows.Documents.Run(r.Number > 0 ? "№" + r.Number : Lng.T("Кезекте")) { FontWeight = FontWeights.Bold });
                tl.Inlines.Add(new System.Windows.Documents.Run("  " + Dmy(r.Dt) + " " + (r.Dt.Length >= 16 ? r.Dt.Substring(11, 5) : "")) { Foreground = Muted });
                top.Children.Add(tl);
                dBody.Children.Add(new Border
                {
                    Background = B("#FDECEA"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8),
                    Child = new StackPanel { Children = { top, new TextBlock { Text = r.Items, FontSize = 13, Foreground = B("#545A56"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap } } },
                });
            }
        }

        dPrint.IsEnabled = !o.Remote;
        dRet.IsEnabled = !o.FullyReturned;
        RetState();
        var was = drawer.Visibility == Visibility.Visible;
        drawer.Visibility = Visibility.Visible;
        if (!was && side != null) Motion.SlideIn(side, shade);
    }

    static string PayName(OrderView o)
    {
        var n = new[] { o.Cash, o.Qr, o.Card, o.Bank }.Count(x => x > 0);
        if (n == 0 && o.Debt > 0) return Lng.T("Қарыз");
        var s = n > 1 ? Lng.T("Аралас") : o.Qr > 0 ? "Kaspi QR" : o.Card > 0 ? Lng.T("Карта") : o.Bank > 0 ? Lng.T("Аударым") : Lng.T("Қолма-қол");
        return o.Debt > 0 ? s + Lng.T(" + қарыз") : s;
    }

    List<(OrderLine line, double qty)> Picked() => checks.Where(c => c.IsChecked == true).Select(c => (OrderLine)c.Tag).Select(l => (l, l.Left)).ToList();

    void RetState()
    {
        if (cur == null) return;
        var p = Picked();
        dRetText.Text = cur.FullyReturned ? Lng.T("Қайтарылған") : p.Count == 0 ? Lng.T("Бас тарту (толық чек)") : Lng.F("Қайтару · {0}", Money.Fmt(p.Sum(x => (long)Math.Round(x.line.Unit * x.qty))));
    }

    void Print(string uuid, bool remote)
    {
        if (remote) { Ask.Toast(owner, Lng.T("Бұл чек басқа кассада не веб-кассада сатылған")); return; }
        if (Receipt.Printer == "") { Ask.Toast(owner, Lng.T("Принтер таңдалмаған: Мәзір → Баптаулар")); return; }
        Receipt.Bg(() => Receipt.PrintSale(uuid, false), err => Dispatcher.BeginInvoke(() => Ask.Toast(owner, err == null ? Lng.T("Чек басылды") : Lng.T("Чек басылмады: ") + err)));
    }

    void Return()
    {
        if (cur == null || cur.FullyReturned) return;
        var items = Picked();
        bool full = items.Count == 0;
        if (full) items = cur.Lines.Where(l => l.Left > 0).Select(l => (l, l.Left)).ToList();
        if (items.Count == 0) return;
        var sh = Store.OpenShift();
        if (sh == null) { Ask.Toast(owner, Lng.T("Алдымен сменаны ашыңыз")); return; }
        long total = items.Sum(x => (long)Math.Round(x.line.Unit * x.qty));
        long debtOff = Math.Min(total, cur.DebtRest), money = total - debtOff;
        var how = cur.MoneyMethod switch { "qr" => Lng.T("Kaspi QR арқылы"), "transfer" => Lng.T("картаға"), "bank" => Lng.T("аударыммен"), _ => Lng.T("қолма-қол") };
        var text = (full ? Lng.T("Чек толық жойылады: ") : Lng.F("{0} тауар қайтарылады: ", items.Count)) + Money.Fmt(total) + ".";
        if (debtOff > 0) text += Lng.F("\nҚарыздан шегеріледі: {0}.", Money.Fmt(debtOff));
        if (money > 0) text += Lng.F("\nКлиентке қайтарылады ({0}): {1}.", how, Money.Fmt(money));
        if (!Ask.Confirm(owner, full ? Lng.T("Бас тарту") : Lng.T("Қайтару"), text, full ? Lng.T("Иә, бас тарту") : Lng.T("Иә, қайтару"), danger: true)) return;
        Orders.Return(cur, items, full ? Lng.T("Бас тарту") : Lng.T("Қайтару"), who, sh.Uuid);
        if (money > 0 && cur.MoneyMethod == "cash") Receipt.DrawerBg();
        Ask.Toast(owner, money > 0 ? Lng.F("Қайтарылды. Клиентке {0} беріңіз", Money.Fmt(money)) : Lng.T("Қайтарылды"));
        _ = SyncService.Now();
        var uuid = cur.Uuid; var remote = cur.Remote; var num = cur.Number;
        Load();
        if (!remote && Orders.Get(uuid) is OrderView o) { o.Number = num; ShowDrawer(o); } else HideDrawer();
    }
}
