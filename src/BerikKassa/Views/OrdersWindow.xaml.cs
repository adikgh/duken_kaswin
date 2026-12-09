using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BerikKassa.Core;
using BerikKassa.Hw;
using BerikKassa.Sync;

namespace BerikKassa.Views;

// Тапсырыстар (чек, басу, бас тарту/қайтару) және қарыздар (клиент бойынша, өтеу).
// Статус жоқ: төленді — сатылды. Жалғыз әрекет — бас тарту/қайтару.
public partial class OrdersWindow : Window
{
    readonly Staff who;
    readonly bool debts;
    OrderView? cur;
    Orders.DebtClient? client;
    long serverDebt;
    Button? actRow;

    public OrdersWindow(Staff who, bool debts)
    {
        InitializeComponent();
        this.who = who; this.debts = debts;
        NumInput.Only(PayAmount, "int");
        DebtPadHost.Content = Numpad.For(PayAmount, 52);
        Title = debts ? Lng.T("Қарыздар") : Lng.T("Сатылымдар");
        Q.Tag = debts ? Lng.T("Клиент аты не телефоны") : Lng.T("Чек нөмірі не телефон");
        if (debts) Empty.Text = Lng.T("Сол жақтан клиентті таңдаңыз");
        Loaded += async (_, _) =>
        {
            LoadList(); Q.Focus();
            if (debts)
            {
                // Қарыздар серверден (барлық касса мен веб-касса бойынша)
                ListInfo.Text += Lng.T(" · серверден жаңартылуда…");
                var okd = await Orders.LoadDebts();
                LoadList();
                if (!okd) ListInfo.Text += Lng.T(" · желі жоқ: тек осы касса");
                return;
            }
            ListInfo.Text += Lng.T(" · серверден жаңартылуда…");
            var ok = await Orders.LoadServer();
            LoadList();
            if (!ok) ListInfo.Text += Lng.T(" · желі жоқ: тек осы касса");
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    T R<T>(string k) => (T)FindResource(k);
    static TextBlock T(string text, double size = 15, Brush? fg = null, bool bold = false) =>
        new() { Text = text, FontSize = size, Foreground = fg ?? Brushes.Black, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    Border Badge(string text, string fg, string bg) =>
        new() { Style = R<Style>("Badge"), Background = R<Brush>(bg), Child = T(text, 12, R<Brush>(fg), true) };

    Button Row(UIElement content, Action click)
    {
        var b = new Button { Style = R<Style>("RowCard"), Content = content };
        b.Click += (_, _) => { if (actRow != null) actRow.Tag = null; b.Tag = "act"; actRow = b; click(); };
        Rows.Children.Add(b);
        return b;
    }

    // ---------- Тізім ----------
    void Q_Changed(object s, TextChangedEventArgs e) => LoadList();

    void LoadList()
    {
        Rows.Children.Clear(); actRow = null;
        var q = Q.Text.Trim();
        if (debts) { LoadDebtors(q); return; }
        var list = Orders.Merged(q);
        ListInfo.Text = q == "" ? Lng.F("Бүгін: {0} чек · {1}", list.Count, Money.Fmt(list.Sum(r => r.Total))) : Lng.F("Табылды: {0}", list.Count);
        foreach (var r in list)
        {
            var g = new DockPanel();
            var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(new TextBlock { Text = Money.Fmt(r.Total), FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right });
            var badges = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
            if (r.Returned >= r.Total && r.Total > 0) badges.Children.Add(Badge(Lng.T("Бас тартылды"), "Red", "RedBg"));
            else if (r.Returned > 0) badges.Children.Add(Badge(Lng.T("Қайтару ") + Money.Fmt(r.Returned), "Red", "RedBg"));
            if (r.Debt > 0) badges.Children.Add(Badge(Lng.T("Қарыз"), "Amber", "AmberBg"));
            if (r.Queued) badges.Children.Add(Badge(Lng.T("Кезекте"), "Muted", "PillBg"));
            right.Children.Add(badges);
            DockPanel.SetDock(right, Dock.Right);
            g.Children.Add(right);
            var left = new StackPanel();
            left.Children.Add(T($"№ {r.Number}", 17, null, true));
            left.Children.Add(T($"{(q == "" ? r.Time : r.Date + " " + r.Time)} · {r.Pay}" + (string.IsNullOrEmpty(r.Name ?? r.Phone) ? "" : " · " + (r.Name ?? r.Phone)), 13, R<Brush>("Muted")));
            g.Children.Add(left);
            var uuid = r.Uuid;
            if (r.Remote) Row(g, () => _ = RemoteUuid(uuid));
            else Row(g, () => { var o = Orders.Get(uuid); if (o != null) Show(o); });
        }
        // Жергілікті табылмаса: серверден іздеу (веб-кассадағы не басқа күнгі чек)
        if (list.Count == 0 && q.Length > 0 && q.All(char.IsDigit) && q.Length <= 5)
        {
            var sp = new StackPanel();
            sp.Children.Add(T(Lng.T("Серверден іздеу: № ") + q, 16, R<Brush>("GreenInk"), true));
            sp.Children.Add(T(Lng.T("Бүгінгі күн · басқа күн үшін: ") + q + " 08.12", 13, R<Brush>("Muted")));
            Row(sp, () => _ = Remote(q, null));
        }
        else if (list.Count == 0 && q.Split(' ') is { Length: 2 } parts && parts[0].All(char.IsDigit) && parts[0].Length > 0)
        {
            string n = parts[0], d = parts[1];
            Row(T(Lng.T("Серверден іздеу: № ") + n + ", " + d, 16, R<Brush>("GreenInk"), true), () => _ = Remote(n, d));
        }
        if (list.Count == 0 && Rows.Children.Count == 0) ListInfo.Text = q == "" ? Lng.T("Бүгін сатылым әлі жоқ") : Lng.T("Табылмады");
    }

    void Q_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Rows.Children.Count > 0 && Rows.Children[0] is Button b) b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    async Task Remote(string number, string? ddmm)
    {
        var date = Db_Local().AddHours(-6);
        if (ddmm != null && DateTime.TryParseExact(ddmm + "." + date.Year, "dd.MM.yyyy", null, System.Globalization.DateTimeStyles.None, out var d)) date = d;
        ListInfo.Text = Lng.T("Серверден ізделуде…");
        try
        {
            var j = await Api.Call("order.php", new { api = 3, number = long.Parse(number), date = date.ToString("yyyy-MM-dd") });
            if (j["order"] == null && j["many"] is System.Text.Json.Nodes.JsonArray many)
            {
                var pick = Ask.Choose(this, Lng.T("Бірнеше чек табылды"), many.Select(m => $"№ {m!["number"]} · {m["ins_dt"]} · {Money.Fmt(Money.Parse(m["total"]?.ToString()))}").ToList());
                if (pick < 0) return;
                j = await Api.Call("order.php", new { api = 3, uuid = many[pick]!["uuid"]!.ToString() });
            }
            if (j["order"] == null) { ListInfo.Text = Lng.T("Серверде табылмады"); return; }
            ListInfo.Text = Lng.T("Серверден табылды");
            Show(Orders.FromServer(j));
        }
        catch (ApiError ex) { ListInfo.Text = ex.Human; }
        catch { ListInfo.Text = Lng.T("Желі жоқ: серверден іздеу мүмкін емес"); }
    }

    // Сервердегі заказ (веб-касса не басқа касса): толық чек пен қайтарулар order.php-ден
    async Task RemoteUuid(string uuid)
    {
        try
        {
            var j = await Api.Call("order.php", new { api = 3, uuid });
            if (j["order"] == null) { Ask.Toast(this, Lng.T("Серверде табылмады")); return; }
            Show(Orders.FromServer(j));
        }
        catch (ApiError ex) { Ask.Toast(this, ex.Human); }
        catch { Ask.Toast(this, Lng.T("Желі жоқ")); }
    }

    static DateTime Db_Local() => BerikKassa.Data.Db.Local;

    // ---------- Чек ----------
    void Show(OrderView o)
    {
        cur = o;
        Empty.Visibility = Visibility.Collapsed; Detail.Visibility = Visibility.Visible; DebtPanel.Visibility = Visibility.Collapsed;
        DTitle.Text = Lng.F("Чек № {0}", o.Number);
        DSub.Text = $"{o.Date}.{(o.Dt.Length >= 4 ? o.Dt.Substring(0, 4) : "")} · {o.Time} · {o.PayText}" +
            (string.IsNullOrEmpty(o.Phone) ? "" : " · " + (o.ClientName is { Length: > 0 } n ? n + " " : "") + o.Phone) + (o.Remote ? Lng.T(" · сервер") : "");
        Badges.Children.Clear();
        if (o.FullyReturned) Badges.Children.Add(Badge(Lng.T("Бас тартылды"), "Red", "RedBg"));
        else if (o.Lines.Any(l => l.Returned > 0)) Badges.Children.Add(Badge(Lng.T("Ішінара қайтарылды"), "Red", "RedBg"));
        else Badges.Children.Add(Badge(Lng.T("Сатылды"), "GreenInk", "GreenBg"));

        Lines.Children.Clear();
        int i = 0;
        foreach (var l in o.Lines)
        {
            i++;
            var g = new Grid { Margin = new Thickness(8, 4, 8, 4), MinHeight = 56, Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (l.Left > 0 && !o.FullyReturned)
            {
                var cb = new CheckBox { Tag = l, VerticalAlignment = VerticalAlignment.Center };
                cb.Checked += (_, _) => RetState(); cb.Unchecked += (_, _) => RetState();
                g.Children.Add(cb);
                // Жолдың кез келген жерін басса белгіленеді (сенсор)
                g.Cursor = System.Windows.Input.Cursors.Hand;
                g.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject d && IsIn(d, cb)) return; cb.IsChecked = cb.IsChecked != true; };
            }
            var name = new StackPanel();
            name.Children.Add(new TextBlock { Text = $"{i}. {l.Name}", FontSize = 16, TextWrapping = TextWrapping.Wrap, Opacity = l.Left <= 0 ? .5 : 1 });
            var sub = $"{Money.Fmt(l.Weight is double kg && kg > 0 ? (long)Math.Round(l.Sum / kg) : l.Price)} × {l.QtyText}";
            if (l.Returned > 0) sub += l.Weight != null ? Lng.T(" · қайтарылды") : Lng.F(" · қайтарылды {0:0.###}", l.Returned);
            name.Children.Add(T(sub, 13, l.Returned > 0 ? R<Brush>("Red") : R<Brush>("Muted")));
            Grid.SetColumn(name, 1); g.Children.Add(name);
            var sum = new TextBlock { Text = Money.Fmt(l.Sum), FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Opacity = l.Left <= 0 ? .5 : 1 };
            if (l.Left <= 0) sum.TextDecorations = TextDecorations.Strikethrough;
            Grid.SetColumn(sum, 2); g.Children.Add(sum);
            Lines.Children.Add(g);
            if (i < o.Lines.Count) Lines.Children.Add(new Border { Height = 1, Background = R<Brush>("Line"), Margin = new Thickness(8, 0, 8, 0) });
        }

        Sums.Children.Clear();
        void Sum(string k, long v, string? fg = null, bool big = false)
        {
            var d = new DockPanel { Margin = new Thickness(2, 2, 2, 2) };
            var val = T(Money.Fmt(v), big ? 24 : 15, fg != null ? R<Brush>(fg) : null, true);
            DockPanel.SetDock(val, Dock.Right); d.Children.Add(val);
            d.Children.Add(T(k, big ? 18 : 14, fg != null ? R<Brush>(fg) : R<Brush>("Text2")));
            Sums.Children.Add(d);
        }
        if (o.Discount > 0) Sum(Lng.T("Жеңілдік"), o.Discount);
        if (o.Debt > 0) Sum(Lng.T("Қарыз қалдығы"), o.DebtRest, "Amber");
        if (o.ReturnedSum > 0) Sum(Lng.T("Қайтарылды"), o.ReturnedSum, "Red");
        Sum(Lng.T("Барлығы"), o.Total, null, true);

        PrintBtn.IsEnabled = !o.Remote;
        RetBtn.IsEnabled = !o.FullyReturned;
        RetState();
    }

    static bool IsIn(DependencyObject d, DependencyObject parent)
    {
        for (var x = d; x != null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x == parent) return true;
        return false;
    }

    List<(OrderLine line, double qty)> Picked()
    {
        var picked = Lines.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<CheckBox>()).Where(c => c.IsChecked == true).Select(c => (OrderLine)c.Tag).ToList();
        return picked.Select(l => (l, l.Left)).ToList();
    }

    void RetState()
    {
        if (cur == null) return;
        var p = Picked();
        RetText.Text = cur.FullyReturned ? Lng.T("Бас тартылған") : p.Count == 0 ? Lng.T("Бас тарту (толық чек)") : Lng.F("Таңдалғанды қайтару · {0}", Money.Fmt(p.Sum(x => (long)Math.Round(x.line.Unit * x.qty))));
    }

    void Print_Click(object s, RoutedEventArgs e)
    {
        if (cur == null || cur.Remote) return;
        if (Receipt.Printer == "") { Ask.Toast(this, Lng.T("Принтер таңдалмаған: Мәзір → Баптаулар")); return; }
        { var u = cur.Uuid; Receipt.Bg(() => Receipt.PrintSale(u, false), err => Dispatcher.BeginInvoke(() => Ask.Toast(this, err == null ? Lng.T("Чек басылды") : Lng.T("Чек басылмады: ") + err))); }
    }

    void Return_Click(object s, RoutedEventArgs e)
    {
        if (cur == null || cur.FullyReturned) return;
        var items = Picked();
        bool full = items.Count == 0;
        if (full) items = cur.Lines.Where(l => l.Left > 0).Select(l => (l, l.Left)).ToList();
        if (items.Count == 0) return;
        var sh = Store.OpenShift();
        if (sh == null) { Ask.Toast(this, Lng.T("Алдымен сменаны ашыңыз")); return; }
        long total = items.Sum(x => (long)Math.Round(x.line.Unit * x.qty));
        long debtOff = Math.Min(total, cur.DebtRest), money = total - debtOff;
        var how = cur.MoneyMethod switch { "qr" => Lng.T("Kaspi QR арқылы"), "transfer" => Lng.T("картаға"), "bank" => Lng.T("аударыммен"), _ => Lng.T("қолма-қол") };
        var text = (full ? Lng.T("Чек толық жойылады: ") : Lng.F("{0} тауар қайтарылады: ", items.Count)) + Money.Fmt(total) + ".";
        if (debtOff > 0) text += Lng.F("\nҚарыздан шегеріледі: {0}.", Money.Fmt(debtOff));
        if (money > 0) text += Lng.F("\nКлиентке қайтарылады ({0}): {1}.", how, Money.Fmt(money));
        if (!Ask.Confirm(this, full ? Lng.T("Бас тарту") : Lng.T("Қайтару"), text, full ? Lng.T("Иә, бас тарту") : Lng.T("Иә, қайтару"), danger: true)) return;
        Orders.Return(cur, items, full ? Lng.T("Бас тарту") : Lng.T("Қайтару"), who, sh.Uuid);
        if (money > 0 && cur.MoneyMethod == "cash") Receipt.DrawerBg();
        Ask.Toast(this, money > 0 ? Lng.F("Қайтарылды. Клиентке {0} беріңіз", Money.Fmt(money)) : Lng.T("Қайтарылды"));
        _ = SyncService.Now();
        var uuid = cur.Uuid; var remote = cur.Remote;
        LoadList();
        if (!remote && Orders.Get(uuid) is OrderView o) Show(o); else { Detail.Visibility = Visibility.Collapsed; Empty.Visibility = Visibility.Visible; }
    }

    // ---------- Қарыздар ----------
    void LoadDebtors(string q)
    {
        var all = Orders.Debtors();
        var list = q == "" ? all : all.Where(d => d.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || d.Phone.Contains(Digits(q))).ToList();
        ListInfo.Text = Lng.F("Қарыздар: {0} клиент · {1}", list.Count, Money.Fmt(list.Sum(d => d.Rest)));
        foreach (var d in list) DebtRow(d);
        // Нөмір толық болса: серверден (барлық касса мен веб бойынша) іздейміз
        var ph = Digits(q);
        if (ph.Length >= 10 && list.Count == 0)
        {
            ph = ph.Substring(ph.Length - 10);
            Row(T(Lng.T("Серверден іздеу: ") + ph, 16, R<Brush>("GreenInk"), true), () => _ = RemoteClient(ph));
        }
        if (list.Count == 0 && Rows.Children.Count == 0) ListInfo.Text = q == "" ? Lng.T("Ашық қарыз жоқ") : Lng.T("Табылмады");
    }

    void DebtRow(Orders.DebtClient d)
    {
        var g = new DockPanel();
        var sum = T(Money.Fmt(d.Rest), 17, R<Brush>("Amber"), true);
        DockPanel.SetDock(sum, Dock.Right); g.Children.Add(sum);
        var left = new StackPanel();
        left.Children.Add(T(d.Name == "" ? Phone(d.Phone) : d.Name, 16, null, true));
        left.Children.Add(T((d.Name == "" ? "" : Phone(d.Phone) + " · ") + (d.Orders > 0 ? d.Orders + Lng.T(" чек") : Lng.T("сервер")), 13, R<Brush>("Muted")));
        g.Children.Add(left);
        Row(g, () => ShowClient(d, 0));
    }

    async Task RemoteClient(string phone)
    {
        ListInfo.Text = Lng.T("Серверден ізделуде…");
        try
        {
            var j = await Api.Call("client.php", new { api = 3, phone });
            var c = j["client"];
            if (c == null) { ListInfo.Text = Lng.T("Клиент табылмады"); return; }
            long debt = Money.Parse(c["debt"]?.ToString());
            ListInfo.Text = debt > 0 ? Lng.T("Серверден табылды") : Lng.T("Клиенттің қарызы жоқ");
            if (debt > 0) ShowClient(new Orders.DebtClient(phone, c["name"]?.ToString() ?? "", 0, 0), debt);
        }
        catch (ApiError ex) { ListInfo.Text = ex.Human; }
        catch { ListInfo.Text = Lng.T("Желі жоқ"); }
    }

    static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());
    static string Phone(string p) => p.Length == 10 ? $"8 ({p.Substring(0, 3)}) {p.Substring(3, 3)}-{p.Substring(6, 2)}-{p.Substring(8)}" : p;

    List<Orders.Row> clientSales = [];
    long Rest => Math.Max(clientSales.Sum(r => r.Debt), serverDebt);

    void ShowClient(Orders.DebtClient d, long server)
    {
        client = d; serverDebt = server;
        clientSales = d.Phone == "" ? [] : Orders.DebtOrders(d.Phone);
        Empty.Visibility = Visibility.Collapsed; Detail.Visibility = Visibility.Collapsed; DebtPanel.Visibility = Visibility.Visible;
        DebtTitle.Text = d.Name == "" ? Phone(d.Phone) : d.Name;
        DebtSub.Text = (d.Name == "" ? "" : Phone(d.Phone) + " · ") + Lng.T("Қарыз: ") + Money.Fmt(Rest);
        DebtOrders.Children.Clear();
        foreach (var r in clientSales)
        {
            var g = new DockPanel { Margin = new Thickness(10, 8, 10, 8) };
            var v = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            v.Children.Add(T(Money.Fmt(r.Debt), 16, R<Brush>("Amber"), true));
            v.Children.Add(T(Lng.T("чек ") + Money.Fmt(r.Total), 12, R<Brush>("Muted")));
            DockPanel.SetDock(v, Dock.Right); g.Children.Add(v);
            var l = new StackPanel();
            l.Children.Add(T($"№ {r.Number}", 16, null, true));
            l.Children.Add(T(r.Date + " · " + r.Time, 13, R<Brush>("Muted")));
            g.Children.Add(l);
            DebtOrders.Children.Add(g);
        }
        if (clientSales.Count == 0) DebtOrders.Children.Add(new TextBlock { Text = Lng.T("Қарыз басқа кассада не веб-кассада жазылған"), Margin = new Thickness(12), Foreground = R<Brush>("Muted"), FontSize = 14 });
        PayAmount.Text = Rest.ToString(); DebtErr.Text = "";
        PayAmount.Focus(); PayAmount.SelectAll();
    }

    void AllDebt_Click(object s, RoutedEventArgs e) { PayAmount.Text = Rest.ToString(); PayAmount.Focus(); PayAmount.CaretIndex = PayAmount.Text.Length; }
    // Сома бос, нөл не қарыздан көп болса — «Қарызды өтеу» өшірулі
    void PayAmount_Changed(object s, TextChangedEventArgs e)
    {
        if (DebtErr == null || DebtPayBtn == null) return;
        long a = Money.Parse(PayAmount.Text);
        DebtErr.Text = a > Rest && client != null ? Lng.T("Қарыздан көп: ең көбі ") + Money.Fmt(Rest) : "";
        DebtPayBtn.IsEnabled = a > 0 && a <= Rest;
    }

    void DebtPay_Click(object s, RoutedEventArgs e)
    {
        if (client == null) return;
        long amount = Money.Parse(PayAmount.Text);
        if (amount <= 0) { DebtErr.Text = Lng.T("Соманы енгізіңіз"); return; }
        if (amount > Rest) { DebtErr.Text = Lng.T("Қарыздан көп: ең көбі ") + Money.Fmt(Rest); return; }
        var sh = Store.OpenShift();
        if (sh == null) { DebtErr.Text = Lng.T("Алдымен сменаны ашыңыз"); return; }
        var method = DQr.IsChecked == true ? "qr" : DCard.IsChecked == true ? "transfer" : DBank.IsChecked == true ? "bank" : "cash";
        // Ескі чектен бастап жабамыз; артығы (сервердегі қарыз) — тек телефонмен
        long left = amount;
        foreach (var r in clientSales.OrderBy(r => r.Dt))
        {
            if (left <= 0) break;
            var part = Math.Min(left, r.Debt);
            Orders.PayDebt(r.Uuid, client.Phone, client.Name, part, method, who, sh.Uuid);
            left -= part;
        }
        if (left > 0) Orders.PayDebt(null, client.Phone, client.Name, left, method, who, sh.Uuid);
        if (method == "cash") Receipt.DrawerBg();
        Ask.Toast(this, Lng.T("Қарыз өтелді: ") + Money.Fmt(amount));
        var c = client;
        _ = Task.Run(async () => { await SyncService.Now(); if (await Orders.LoadDebts()) Dispatcher.Invoke(LoadList); });
        LoadList();
        var still = Orders.Debtors().FirstOrDefault(d => d.Phone == c.Phone);
        if (still != null) ShowClient(still, Math.Max(0, serverDebt - amount));
        else { DebtPanel.Visibility = Visibility.Collapsed; Empty.Visibility = Visibility.Visible; Empty.Text = Lng.T("Қарыз толық өтелді"); }
    }
}
