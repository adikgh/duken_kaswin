using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using BerikKassa.Core;
using BerikKassa.Hw;
using BerikKassa.Sync;

namespace BerikKassa.Views;

// Төлем (веб-кассадағыдай): төлем түрі → клиент берді → қайтарым → бір жасыл «Төлеу».
public partial class PayWindow : Window
{
    readonly long total;
    public Payment? Result { get; private set; }
    TextBox mixCash = null!, mixQr = null!, mixCard = null!, mixBank = null!;
    string mode = "cash";

    public PayWindow(long total)
    {
        InitializeComponent();
        this.total = total;
        NumInput.Only(Cash, "int"); NumInput.Only(Prepay, "int"); NumInput.Only(Phone, "phone");
        PadHost.Content = Numpad.For(Cash, 68);
        TotalText.Text = BigTotal.Text = Money.Fmt(total);
        // Веб сияқты: «Дәл» + тұрақты купюралар
        foreach (var n in new[] { total, 1000L, 2000L, 5000L, 10000L, 20000L })
        {
            var b = new Button { Content = n == total ? Lng.T("Дәл") : Money.Fmt(n).Replace(" ₸", "").Replace("₸", "").Trim(), Style = (Style)FindResource("GrayChip"), Tag = n };
            b.Click += (_, _) => { Cash.Text = ((long)b.Tag).ToString(); Cash.Focus(); Cash.CaretIndex = Cash.Text.Length; };
            Notes.Children.Add(b);
        }
        Order();
        BuildMix();
        Loaded += (_, _) => { Cover(); Cash.Focus(); };
        Tint();
        Update();
    }

    // Панель иесінің бүкіл аумағын жабады: сол жағы күңгірт, оң жағы ақ панель
    void Cover()
    {
        if (Owner == null || VisualTreeHelper.GetChildrenCount(Owner) == 0 || VisualTreeHelper.GetChild(Owner, 0) is not FrameworkElement root) return;
        var m = PresentationSource.FromVisual(Owner)!.CompositionTarget!.TransformFromDevice;
        var tl = m.Transform(root.PointToScreen(new Point(0, 0)));
        var br = m.Transform(root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight))); // LayoutTransform (масштаб) ескерілген
        // Тек оң жақ панель (мөлдір емес терезе): сол жағын Dim күңгірттейді
        Width = Math.Min(900 * Look.Scale, br.X - tl.X); Height = br.Y - tl.Y;
        Left = br.X - Width; Top = tl.Y;
    }

    void More_Click(object s, RoutedEventArgs e)
    {
        MoreBox.Visibility = Visibility.Visible; MoreBtn.Visibility = Visibility.Collapsed; ClientName.Focus();
    }

    // Төлем түрлері компания бойынша (company.pay_types): Аударым, Kaspi QR, Карта, Қолма-қол, Аралас (+ Қарызға, қосулы болса)
    void Order()
    {
        var map = new Dictionary<string, RadioButton> { ["bank"] = MBank, ["qr"] = MQr, ["transfer"] = MCard, ["cash"] = MCash, ["mixed"] = MMix, ["debt"] = MDebt };
        var keys = BerikKassa.Data.Db.Get("pay_types", "").Split(',').Select(x => x.Trim()).Where(map.ContainsKey).ToList();
        keys.Remove("debt"); // қарыз кассада жоқ
        if (keys.Count == 0) keys = ["qr", "transfer", "cash", "mixed"]; // ескі сервер: аударым жоқ
        // Админде өшірілген түр көрсетілмейді (сервер pay_off береді)
        Tiles.Children.Clear();
        foreach (var k in keys) Tiles.Children.Add(map[k]);
        Tiles.Columns = keys.Count;
        bankOn = keys.Contains("bank");
        on = keys.ToHashSet();
        // Әдепкі — қолма-қол; ол өшірулі болса — бірінші түр
        var first = keys.Contains("cash") ? MCash : map[keys[0]];
        if (first != MCash) Loaded += (_, _) => first.IsChecked = true;
    }
    bool bankOn;
    HashSet<string> on = [];

    // Төлем түрі иконкалары: белсендісі ақ, қалғаны өз түсінде (веб сияқты)
    void Tint()
    {
        foreach (var r in new[] { MBank, MCash, MQr, MCard, MMix, MDebt })
            if (r.Content is StackPanel sp && sp.Children[0] is Viewbox { Child: System.Windows.Shapes.Path p })
                p.Stroke = r.IsChecked == true ? Brushes.White : (Brush)new BrushConverter().ConvertFromString((string)r.Tag)!;
    }

    // Аралас: аударым, Kaspi QR, карта, қолма-қол жолдары, әрқайсысында «Қалғаны» батырмасы
    void BuildMix()
    {
        string[] names = [Lng.T("Аударым"), "Kaspi QR", Lng.T("Карта"), Lng.T("Қолма-қол")];
        var boxes = new TextBox[4];
        MixRows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        MixRows.ColumnDefinitions.Add(new ColumnDefinition());
        MixRows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < 4; i++)
        {
            var shown = on.Contains(new[] { "bank", "qr", "transfer", "cash" }[i]);
            MixRows.RowDefinitions.Add(new RowDefinition { Height = shown ? GridLength.Auto : new GridLength(0) });
            var l = new TextBlock { Text = names[i], FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
            var t = NumInput.Only(new TextBox { Style = (Style)FindResource("FormField"), Tag = "0", Margin = new Thickness(0, 0, 0, 8) }, "int");
            t.TextChanged += Amount_Changed;
            var b = new Button { Content = Lng.T("Қалғаны"), Style = (Style)FindResource("Chip"), Margin = new Thickness(8, 0, 0, 8) };
            var me = t;
            b.Click += (_, _) =>
            {
                long other = boxes.Where(x => x != me).Sum(V);
                me.Text = Math.Max(0, total - other).ToString();
                me.Focus(); me.CaretIndex = me.Text.Length;
            };
            Grid.SetRow(l, i); Grid.SetRow(t, i); Grid.SetColumn(t, 1); Grid.SetRow(b, i); Grid.SetColumn(b, 2);
            MixRows.Children.Add(l); MixRows.Children.Add(t); MixRows.Children.Add(b);
            boxes[i] = t;
        }
        (mixBank, mixQr, mixCard, mixCash) = (boxes[0], boxes[1], boxes[2], boxes[3]);
        if (!bankOn) mixBank.Visibility = Visibility.Collapsed;
        if (!on.Contains("qr")) mixQr.Visibility = Visibility.Collapsed;
        if (!on.Contains("transfer")) mixCard.Visibility = Visibility.Collapsed;
        if (!on.Contains("cash")) mixCash.Visibility = Visibility.Collapsed;
    }

    static long V(TextBox b) => Money.Parse(b.Text);

    void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (CashBox == null) return;
        Tint();
        mode = sender == MQr ? "qr" : sender == MCard ? "card" : sender == MBank ? "bank" : sender == MMix ? "mix" : sender == MDebt ? "debt" : "cash";
        CashBox.Visibility = mode == "cash" ? Visibility.Visible : Visibility.Collapsed;
        OneBox.Visibility = mode is "qr" or "card" or "bank" ? Visibility.Visible : Visibility.Collapsed;
        MixBox.Visibility = mode == "mix" ? Visibility.Visible : Visibility.Collapsed;
        DebtBox.Visibility = mode == "debt" ? Visibility.Visible : Visibility.Collapsed;
        PadHost.Visibility = mode is "qr" or "card" or "bank" ? Visibility.Collapsed : Visibility.Visible;
        PhoneLabel.Text = mode == "debt" ? Lng.T("Нөмір (міндетті):") : Lng.T("Нөмір:");
        if (mode == "debt") { MoreBox.Visibility = Visibility.Visible; MoreBtn.Visibility = Visibility.Collapsed; }
        if (mode == "qr") { OneTitle.Text = "Kaspi QR: " + Money.Fmt(total); OneHint.Text = Lng.T("Клиент QR арқылы төлегенін тексеріп, «Төлеу» басыңыз."); }
        if (mode == "bank") { OneTitle.Text = Lng.T("Аударым") + ": " + Money.Fmt(total); OneHint.Text = Lng.T("Клиенттің аударымы түскенін тексеріп, «Төлеу» басыңыз."); }
        if (mode == "card")
        {
            OneTitle.Text = Lng.T("Карта: ") + Money.Fmt(total);
            OneHint.Text = KaspiPos.Enabled ? Lng.T("Сома терминалға жіберіледі.") : Lng.T("Терминалда төленгенін тексеріп, «Төлеу» басыңыз.");
        }
        Dispatcher.BeginInvoke(new Action(() => (mode switch { "cash" => Cash, "mix" => new[] { mixBank, mixQr, mixCard, mixCash }.First(x => x.Visibility == Visibility.Visible), "debt" => Phone, _ => (Control)OkBtn }).Focus()),
            System.Windows.Threading.DispatcherPriority.Input);
        Update();
    }

    void Amount_Changed(object sender, TextChangedEventArgs e) => Update();

    // Есеп: (қолма-қол, qr, карта, қарыз, қайтарым, аударым) + қате мәтіні
    (long cash, long qr, long card, long debt, long change, long bank, string? err) Calc()
    {
        switch (mode)
        {
            case "qr": return (0, total, 0, 0, 0, 0, null);
            case "card": return (0, 0, total, 0, 0, 0, null);
            case "bank": return (0, 0, 0, 0, 0, total, null);
            case "mix":
            {
                long c = on.Contains("cash") ? V(mixCash) : 0, q = on.Contains("qr") ? V(mixQr) : 0, k = on.Contains("transfer") ? V(mixCard) : 0, b = bankOn ? V(mixBank) : 0, rest = total - c - q - k - b;
                if (q + k + b > total) return (c, q, k, 0, 0, b, Lng.T("Қолма-қолдан басқа бөліктер чектен аспауы керек"));
                if (rest > 0) return (c, q, k, 0, 0, b, Lng.T("Тағы ") + Money.Fmt(rest) + Lng.T(" керек"));
                return (c, q, k, 0, -rest, b, null);
            }
            case "debt":
            {
                long p = Math.Min(V(Prepay), total);
                return (p, 0, 0, total - p, 0, 0, Digits(Phone.Text).Length < 10 ? Lng.T("Клиент нөмірін енгізіңіз") : null);
            }
            default:
            {
                long c = Cash.Text.Trim() == "" ? total : V(Cash);
                if (c < total) return (c, 0, 0, 0, 0, 0, Lng.T("Тағы ") + Money.Fmt(total - c) + Lng.T(" керек"));
                return (c, 0, 0, 0, c - total, 0, null);
            }
        }
    }

    void Update()
    {
        if (StateLabel == null || mixCash == null) return;
        var r = Calc();
        Err.Text = ""; Err.Visibility = Visibility.Collapsed;
        Brush ink = (Brush)FindResource("Ink"), bg = (Brush)FindResource("PillBg");
        if (mode == "debt")
        {
            StateLabel.Text = Lng.T("Қарызға жазылады:"); StateValue.Text = Money.Fmt(r.debt);
            ink = (Brush)FindResource("Red"); bg = (Brush)FindResource("RedBg");
        }
        else if (r.err != null && mode is "cash" or "mix" && r.cash + r.qr + r.card + r.bank < total)
        {
            StateLabel.Text = Lng.T("Жетпейді:"); StateValue.Text = Money.Fmt(total - r.cash - r.qr - r.card - r.bank);
            ink = (Brush)FindResource("Red"); bg = (Brush)FindResource("RedBg");
        }
        else { StateLabel.Text = Lng.T("Сдача (қайтарым):"); StateValue.Text = Money.Fmt(r.change); }
        StateLabel.Foreground = StateValue.Foreground = ink; StateBox.Background = bg;
        StateBox.Visibility = mode is "qr" or "card" or "bank" ? Visibility.Collapsed : Visibility.Visible;

        if (mode == "mix")
        {
            long done = Math.Min(total, r.cash + r.qr + r.card + r.bank);
            MixDone.Text = Lng.T("Төленді: ") + Money.Fmt(done);
            MixLeft.Text = done >= total ? Lng.T("Толық") : Lng.T("Қалды: ") + Money.Fmt(total - done);
            MixBar.Width = total > 0 ? Math.Max(0, MixTrack.ActualWidth) * done / total : 0;
        }
        OkText.Text = mode == "debt" ? Lng.T("Қарызға жазу") : Lng.T("Төлеу");
    }

    static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());

    // Қарыз: нөмір толық болса, клиентті серверден іздейміз (атын, қарызын көрсету үшін)
    System.Threading.CancellationTokenSource? lookup;
    async void Phone_Changed(object sender, TextChangedEventArgs e)
    {
        Update();
        var d = Digits(Phone.Text);
        ClientInfo.Visibility = Visibility.Collapsed;
        lookup?.Cancel();
        if (d.Length < 10) return;
        var cts = lookup = new System.Threading.CancellationTokenSource();
        try
        {
            await Task.Delay(400, cts.Token);
            var j = await Api.Call("client.php", new { api = 3, phone = d.Substring(d.Length - 10) }, cts.Token);
            if (cts.IsCancellationRequested) return;
            var c = j["client"];
            if (c == null) { ClientInfo.Text = Lng.T("Жаңа клиент"); }
            else
            {
                var name = c["name"]?.ToString() ?? "";
                if (ClientName.Text.Trim() == "" && name != "") ClientName.Text = name;
                long debt = Money.Parse(c["debt"]?.ToString());
                ClientInfo.Text = (name == "" ? Lng.T("Клиент табылды") : name) + (debt > 0 ? Lng.T(" · қазіргі қарызы ") + Money.Fmt(debt) : "");
            }
            ClientInfo.Visibility = Visibility.Visible;
        }
        catch { /* желі жоқ: офлайн жазамыз */ }
    }

    async void Ok_Click(object? s, RoutedEventArgs? e)
    {
        var r = Calc();
        if (r.err != null) { Err.Text = r.err; Err.Visibility = Visibility.Visible; return; }

        // Карта: Kaspi POS терминалы бапталса, сома терминалға жіберіледі
        if (r.card > 0 && KaspiPos.Enabled)
        {
            OkBtn.IsEnabled = false; Err.Text = Lng.T("Терминалда төлемді күтуде…"); Err.Visibility = Visibility.Visible;
            var (ok, msg) = await KaspiPos.Pay(r.card);
            OkBtn.IsEnabled = true;
            if (!ok) { Err.Text = Lng.T("Терминал: ") + msg; return; }
        }

        var phone = Digits(Phone.Text);
        Result = new Payment
        {
            Cash = r.cash, Qr = r.qr, Card = r.card, Bank = r.bank, Debt = r.debt, Change = r.change,
            ClientPhone = phone.Length >= 10 ? phone.Substring(phone.Length - 10) : null,
            ClientName = ClientName.Text.Trim() != "" ? ClientName.Text.Trim() : null,
        };
        DialogResult = true;
    }

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        else if (e.Key == Key.Enter && OkBtn.IsEnabled) { Ok_Click(null, null); e.Handled = true; }
    }
}
