using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BerikKassa.Core;
using BerikKassa.Data;
using BerikKassa.Hw;
using BerikKassa.Sync;

namespace BerikKassa.Views;

public partial class MainWindow : Window
{
    readonly Staff who;
    readonly Cart cart = new();
    long catId, lastTilesCat = -1;
    bool locking;
    CustomerWindow? customer;

    public MainWindow(Staff who)
    {
        InitializeComponent();
        // Сенсорлы моноблок: толық экран (тапсырмалар жолағынсыз)
        if (Db.Get("fullscreen", "1") == "1" && Environment.GetEnvironmentVariable("BERIK_SHOT") == null)
        { WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; }
#if DEBUG
        // Тексеру: BERIK_SIZE=1366x768 — моноблок экранының өлшемімен ашу
        if (Environment.GetEnvironmentVariable("BERIK_SIZE") is { } sz && sz.Split('x') is { Length: 2 } wh)
        { WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Left = -5000; Top = 0; ShowActivated = false; ShowInTaskbar = false; Width = double.Parse(wh[0]); Height = double.Parse(wh[1]); }
#endif
        this.who = who;
        WhoText.Text = who.Name;
        Lines.ItemsSource = cart.Lines;
        // Бір әрекет бірнеше өзгеріс жібереді (сан, сома, жиыны): экранды бір-ақ рет жаңартамыз
        cart.PropertyChanged += (_, _) =>
        {
            if (dirty) return;
            dirty = true;
            Dispatcher.BeginInvoke(() => { dirty = false; Totals(); MarkTiles(); }, System.Windows.Threading.DispatcherPriority.Render);
        };
        SyncService.Changed += OnSync;
        UpdateStrip();
        // Терезе кез келген жолмен жабылса (Alt+F4, жаңарту), себеттегі тауар «Қалдырылған»-ға сақталады
        Closing += (_, _) => { if (cart.Count > 0) { Store.Park(cart, Lng.T("Чек"), who); cart.Clear(); } };
        Closed += (_, _) => { SyncService.Changed -= OnSync; customer?.Close(); if (!locking) Application.Current.Shutdown(); };
        Loaded += (_, _) => { LoadCats(); LoadTiles(); Totals(); OnSync(); ParkedState(); Search.Focus(); customer = CustomerWindow.Open(cart);
#if DEBUG
            var open = Environment.GetEnvironmentVariable("BERIK_OPEN");
            if (open == "debts") Dispatcher.BeginInvoke(() => Debts_Click(null!, null!));
            if (open == "orders") Dispatcher.BeginInvoke(() => Orders_Click(null!, null!));
            if (open == "shift") Dispatcher.BeginInvoke(() => Shift_Click(null, null));
            if (open == "labels") Dispatcher.BeginInvoke(() => new LabelWindow { Owner = this }.ShowDialog());
            if (open == "settings") Dispatcher.BeginInvoke(() => new SettingsWindow { Owner = this }.ShowDialog());
#endif
        };
    }

    // ---------- Жаңарту: төменгі ортадағы жолақ, бос кезде өзі орнату ----------
    DateTime lastInput = DateTime.Now;
    void UpdateStrip()
    {
        var bar = new ProgressBar { Width = 180, Height = 6, Margin = new Thickness(12, 0, 0, 0), Maximum = 1, Foreground = (Brush)FindResource("Green"), Background = (Brush)FindResource("SearchBg"), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        var txt = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var now = new Button { Style = (Style)FindResource("DashBtn"), Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(12, 0, 0, 0), Content = Lng.T("Қазір жаңарту") };
        System.Windows.Automation.AutomationProperties.SetAutomationId(now, "UpdNow");
        now.Click += (_, _) => { if (cart.Count == 0 || Ask.Confirm(this, Lng.T("Жаңарту"), Lng.T("Себеттегі тауарлар «Қалдырылған» тізіміне сақталады. Касса жабылып, жаңа нұсқа ашылады."), Lng.T("Жаңарту"))) ApplyUpdate(); };
        var strip = new Border
        {
            Background = Brushes.White, BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 8, 10, 8),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 64, 0, 0), Visibility = Visibility.Collapsed,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = .12, Color = Colors.Black },
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { txt, bar, now } },
        };
        Grid.SetRowSpan(strip, 3); Grid.SetColumnSpan(strip, 3); Panel.SetZIndex(strip, 50);
        ((Grid)Content).Children.Add(strip);
        void Show()
        {
            var s = Updater.State;
            strip.Visibility = s is Updater.St.Downloading or Updater.St.Ready or Updater.St.Failed || Updater.Error != null && s == Updater.St.Idle ? Visibility.Visible : Visibility.Collapsed;
            bar.Visibility = s == Updater.St.Downloading ? Visibility.Visible : Visibility.Collapsed;
            now.Visibility = s == Updater.St.Ready ? Visibility.Visible : Visibility.Collapsed;
            bar.Value = Updater.Progress;
            txt.Foreground = (Brush)FindResource(s == Updater.St.Failed || s == Updater.St.Idle ? "Red" : "Ink");
            txt.Text = s switch
            {
                Updater.St.Downloading => Lng.F("Жаңа нұсқа {0} жүктелуде · {1:P0}", Updater.Ver, Updater.Progress),
                Updater.St.Ready => Lng.F("Жаңа нұсқа {0} дайын · касса бос тұрғанда өзі жаңарады", Updater.Ver),
                _ => Updater.Error ?? "",
            };
        }
        Updater.Changed += Show; Closed += (_, _) => Updater.Changed -= Show;
        Show();
        // Бос кезде өзі орнату: себет бос, ашық терезе жоқ, Сатылымдар беті ашық емес, 2 минут ешкім баспаған
        PreviewMouseDown += (_, _) => lastInput = DateTime.Now;
        PreviewKeyDown += (_, _) => lastInput = DateTime.Now;
        PreviewTouchDown += (_, _) => lastInput = DateTime.Now;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        t.Tick += (_, _) =>
        {
            if (Updater.State == Updater.St.Ready && cart.Count == 0 && !salesOpen && OwnedWindows.Count == 0 
                && (DateTime.Now - lastInput).TotalSeconds > 120) ApplyUpdate();
        };
        t.Start(); Closed += (_, _) => t.Stop();
    }

    void ApplyUpdate()
    {
        if (cart.Count > 0) { Store.Park(cart, Lng.T("Чек"), who); cart.Clear(); }
        Updater.Apply();
    }

    // ---------- Тауарлар ----------
    // Веб-кассадағыдай: «Барлығы» жоқ, бірінші санат ашық тұрады; іздеу барлық санаттан іздейді
    void LoadCats()
    {
        Cats.Items.Clear();
        var list = Store.Catalogs();
        if (list.Count > 0 && !list.Any(x => x.Id == catId)) catId = list[0].Id;
        foreach (var (id, name, color) in list) Cats.Items.Add(CatBtn(id, name, color));
    }

    Button CatBtn(long id, string name, string? color)
    {
        var col = Ui.CatColor(color);
        var act = id == catId;
        // Веб-касса сияқты: белсенді емес — ашық фон (16%) + жиек (55%) + қара мәтін; белсенді — толық түс, ақ мәтін
        System.Windows.Media.Color A(double k) => System.Windows.Media.Color.FromArgb((byte)(255 * k), col.R, col.G, col.B);
        var b = new Button { Content = name, Style = (Style)FindResource("CatPill"),
            Background = act ? Ui.Brush(col) : Ui.Brush(A(.16)), BorderBrush = act ? Ui.Brush(col) : Ui.Brush(A(.55)),
            Foreground = act ? Brushes.White : new SolidColorBrush(System.Windows.Media.Color.FromRgb(29, 35, 32)) };
        if (act) b.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = col, Opacity = .45, BlurRadius = 8, ShadowDepth = 2, Direction = 270 };
        b.Click += (_, _) => { catId = id; Search.Text = ""; LoadCats(); LoadTiles(); Search.Focus(); };
        return b;
    }


    bool dirty;
    List<Product> tiles = [];
    int cols = 4, loadNo;

    // Тауарларды базадан фондық ағында оқимыз: үлкен каталогта да экран қатпайды
    async void LoadTiles()
    {
        var q = Search.Text.Trim();
        var (cat, text, no) = (q.Length >= 2 ? 0 : catId, q.Length >= 2 ? q : null, ++loadNo);
        List<Product> list;
        try { list = await Task.Run(() => Store.Products(cat, text, 600)); }
        catch { return; }
        if (no != loadNo) return; // одан кейін жаңа сұрау кетті
        // Санат ашық тұрса: соңында «+ Тауар қосу» (кез келген кассир, PIN жоқ)
        tiles = list;
        ShowTiles();
    }

    // Плиткаларды жолдарға бөлеміз (әр жолда cols дана): виртуалды тізімге керек
    void ShowTiles()
    {
        var rows = new List<Product[]>((tiles.Count + cols - 1) / cols);
        for (int i = 0; i < tiles.Count; i += cols) rows.Add(tiles.Skip(i).Take(cols).ToArray());
        Tiles.Tag = cols;
        if (!ReferenceEquals(Tiles.ItemsSource, null) && lastTilesCat != catId) Motion.Fade(Tiles, 130);
        lastTilesCat = catId;
        Tiles.ItemsSource = rows;
        NoTiles.Visibility = tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MarkTiles();
    }

    // Экран ені мен масштабқа қарай баған саны (веб-кассада 4)
    void Tiles_SizeChanged(object s, SizeChangedEventArgs e)
    {
        var n = Math.Max(2, Math.Min(4, (int)(Tiles.ActualWidth / 165)));
        if (n == cols) return;
        cols = n; ShowTiles();
    }

    // Плиткадағы жасыл сан: себетте осы тауардан қанша бар
    void MarkTiles()
    {
        var inCart = new Dictionary<long, double>();
        foreach (var l in cart.Lines) { inCart.TryGetValue(l.ProductId, out var v); inCart[l.ProductId] = v + (l.IsKg ? 1 : l.Qty); }
        foreach (var t in tiles) t.InCart = inCart.TryGetValue(t.Id, out var v) ? v : 0;
    }

    // Іздеу: теріп жатқанда әр әріпке базаны сұрамаймыз, 180 мс тыныштықтан кейін бір рет
    System.Windows.Threading.DispatcherTimer? searchTimer;
    void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Тек сандар (штрихкод): тізімді сүзбейміз, себетке тек Enter-мен түседі (сканер Enter-ді өзі жібереді)
        if (!(Search.Text.Length == 0 || (Search.Text.Length >= 2 && !Search.Text.All(char.IsDigit)))) return;
        if (Search.Text.Length == 0) { searchTimer?.Stop(); LoadTiles(); return; }
        if (searchTimer == null)
        {
            searchTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            searchTimer.Tick += (_, _) => { searchTimer.Stop(); LoadTiles(); };
        }
        searchTimer.Stop(); searchTimer.Start();
    }

    async void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        var q = Search.Text.Trim();
        if (q == "") return;
        Search.Text = "";
        await AddByCode(q);
    }

    // Штрихкод не атау бойынша тауарды тауып, бірден себетке қосады
    async Task AddByCode(string q)
    {
        // Чек коды (9…, 14 цифр, Luhn): Сатылымдар ашылып, сол чек көрсетіледі
        if (RCode.Ok(q)) { ShowSales(true); sales!.OpenCode(q); return; }
        var (p, qty) = Store.ByBarcode(q);
        if (p == null)
        {
            var found = Store.Products(0, q, 2);
            if (found.Count == 1) { p = found[0]; qty = 1; }
        }
        if (p == null)
        {
            LoadTiles();
            if (q.Length >= 8 && q.All(char.IsDigit))
            {
                // Тізімде жоқ штрихкод: жаңа тауар етіп қосу (штрихкоды толтырылған) не еркін бағамен сату
                var pick = Ask.Choose(this, Lng.T("Штрихкод табылмады: ") + q, [Lng.T("Жаңа тауар ретінде қосу"), Lng.T("Еркін бағамен сату")], Lng.T("Таңдау"));
                if (pick == 0) AddNew(q); else if (pick == 1) Free(q);
            }
            else Toast(Lng.T("Тауар табылмады: ") + q);
            return;
        }
        await AddProduct(p, qty, fromBarcode: true);
    }

    // ---------- Сканер: фокус қай жерде болса да тез терілген таңбалар + Enter = штрихкод ----------
    readonly System.Text.StringBuilder scan = new();
    DateTime scanLast;
    void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        var now = DateTime.Now;
        if ((now - scanLast).TotalMilliseconds > 80) scan.Clear(); // адам баяу тереді, сканер өте тез
        scanLast = now;
        scan.Append(e.Text);
    }

    bool TryScan()
    {
        var code = scan.ToString().Trim();
        var fast = (DateTime.Now - scanLast).TotalMilliseconds < 150;
        scan.Clear();
        if (code.Length < 4 || !fast || code.Contains(' ')) return false;
        // Іздеу өрісіне түсіп қалған кодты алып тастаймыз (қолмен жазылған мәтін қалады)
        if (Search.Text.EndsWith(code)) Search.Text = Search.Text.Substring(0, Search.Text.Length - code.Length);
        else Search.Text = Search.Text.Replace(code, "");
        _ = AddByCode(code);
        Search.Focus();
        return true;
    }


    // Еркін баға: бағаны өзгерту рұқсаты керек (жоқ болса директор PIN-і), қалдыққа әсер етпейді
    void Free(string? code)
    {
        if (Ask.Perm(this, who, "price", Lng.T("Еркін баға")) && Ask.FreeItem(this, code == null ? null : Lng.T("Штрихкод: ") + code) is { } f)
        {
            var line = cart.Add(new Product { Id = 0, Name = f.Name, Price = f.Price, Stock = double.MaxValue }, 1);
            LedDisplay.Show(LedDisplay.Price, f.Price);
            Lines.SelectedItem = line; Lines.ScrollIntoView(line);
        }
        Search.Focus();
    }

    void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not Product p) return;
        _ = AddProduct(p, 1);
    }

    void AddProd_Click(object s, RoutedEventArgs e) => AddNew(null);
    void Free_Click(object s, RoutedEventArgs e) => Free(null);

    // Жаңа тауар: форма → сервер → жергілікті база → себет
    void AddNew(string? barcode)
    {
        var p = NewProduct.Show(this, catId, barcode);
        if (p != null) { LoadCats(); LoadTiles(); _ = AddProduct(p, 1); }
        Search.Focus();
    }

    async Task AddProduct(Product p, double qty, bool fromBarcode = false)
    {
        // Таразы жапсырмасы даналы тауарға түссе де, жол салмақпен жазылады (веб-кассадағыдай)
        if (fromBarcode && !p.IsKg && qty != Math.Round(qty)) { p.FracRaw = true; p.UnitName ??= "кг"; }
        // Салмақты тауар: штрихкодта салмақ жоқ болса, таразыдан не қолмен
        if (p.IsKg && !(fromBarcode && qty != 1))
        {
            double? kg = Scale.Enabled && p.IsWeight ? await Scale.Read() : null;
            if (kg is not > 0)
            {
                var s = Ask.Weight(this, p.Name, p.Price, 0, p.U);
                if (s == null) { Search.Focus(); return; }
                kg = s.Value;
            }
            qty = kg!.Value;
        }
        if (p.Stock - qty < 0 && Db.Get("stock_warn", "1") == "1") Toast(Lng.F("Қалдық жеткіліксіз: {0} ({1:0.###})", p.Name, p.Stock));
        var line = cart.Add(p, qty);
        LedDisplay.Show(LedDisplay.Price, (long)Math.Round(p.Price * qty));
        Lines.SelectedItem = line;
        Lines.ScrollIntoView(line);
        Search.Focus();
    }

    // ---------- Чек жолдары ----------
    static CartLine L(object s) => (CartLine)((FrameworkElement)s).Tag;
    void Plus_Click(object s, RoutedEventArgs e) { var l = L(s); l.Qty += 1; Search.Focus(); }
    // Қадам 1 (дана да, кг/л/м да): 2,5 → 1,5 → 1, одан әрі − орнында өшіру батырмасы тұрады
    void Minus_Click(object s, RoutedEventArgs e) { var l = L(s); if (l.Qty - 1 >= 1) l.Qty -= 1; else if (l.Qty > 1) l.Qty = 1; else cart.Lines.Remove(l); Search.Focus(); }
    void LineDel_Click(object s, RoutedEventArgs e) { cart.Lines.Remove(L(s)); Search.Focus(); }
    void Qty_Click(object s, RoutedEventArgs e) => EditQty(L(s));

    void Price_Click(object s, RoutedEventArgs e)
    {
        var l = L(s);
        var v = Ask.Number(this, l.Name, Lng.T("Бағасы, ₸"), l.Price.ToString());
        if (v is > 0) l.Price = (long)v.Value;
        Search.Focus();
    }

    void EditQty(CartLine l)
    {
        var v = l.IsKg ? Ask.Weight(this, l.Name, l.Price, l.Qty, l.Unit) : Ask.Number(this, l.Name, Lng.T("Саны"), l.Qty.ToString("0.###"));
        if (v is > 0) l.Qty = v.Value;
        Search.Focus();
    }

    void Totals()
    {
        if (cart.Count == 0 && lastTotal > 0) LedDisplay.Reset();
        lastTotal = cart.Total;
        TotalText.Text = cart.TotalText;
        DiscText.Text = cart.Discount > 0 ? Lng.T("Жеңілдік −") + Money.Fmt(cart.Discount) : Lng.T("Жеңілдік");
        PayBtn.IsEnabled = cart.Count > 0;
        ClearBtn.Visibility = DiscBtn.Visibility = cart.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ParkBtn.Visibility = ClearBtn.Visibility;
        EmptyHint.Visibility = cart.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Discount_Click(object? s, RoutedEventArgs? e)
    {
        if (cart.Count == 0) return;
        if (Ask.Discount(this, cart.Subtotal, cart.Discount) is long d) cart.Discount = d;
        Search.Focus();
    }

    void Clear_Click(object s, RoutedEventArgs e)
    {
        if (cart.Count > 0 && Ask.Confirm(this, Lng.T("Себетті тазалау"), Lng.T("Себеттегі барлық тауар өшіріледі."), Lng.T("Тазалау"), danger: true)) cart.Clear();
        Search.Focus();
    }

    // ---------- Кейінге қалдыру ----------
    void Park_Click(object? s, RoutedEventArgs? e)
    {
        if (cart.Count == 0) return;
        var name = Ask.Text(this, Lng.T("Чекті қалдыру"), Lng.T("Аты (міндетті емес)"), "");
        if (name == null) { Search.Focus(); return; }
        Store.Park(cart, name == "" ? Lng.T("Чек") : name, who);
        cart.Clear(); ParkedState(); Search.Focus();
    }

    void ParkedState()
    {
        var n = Store.ParkedList().Count;
        ParkedBtn.Content = Lng.F("Қалдырылған: {0}", n);
        ParkedBtn.ToolTip = Lng.T("Кейінге қалдырылған чектер");
        ParkedBtn.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Parked_Click(object s, RoutedEventArgs e)
    {
        var list = Store.ParkedList();
        var pick = Ask.Choose(this, Lng.T("Қалдырылған чектер"), list.Select(p => p.Title).ToList());
        if (pick < 0) { Search.Focus(); return; }
        if (cart.Count > 0) Store.Park(cart, Lng.T("Чек"), who);
        cart.Clear();
        var p = list[pick];
        foreach (var l in p.Lines) cart.Add(new Product { Id = l.ProductId, Name = l.Name, Unit = l.IsKg && (l.Unit ?? "кг") == "кг" ? "kg" : null, FracRaw = l.IsKg, UnitName = l.IsKg ? l.Unit ?? "кг" : null, Price = l.Price }, l.Qty);
        Store.Unpark(p.Id);
        ParkedState(); Search.Focus();
    }

    // ---------- Төлем ----------
    void Pay_Click(object? s, RoutedEventArgs? e)
    {
        if (cart.Count == 0) return;
        var sh = Store.OpenShift();
        if (sh == null) { Toast(Lng.T("Алдымен сменаны ашыңыз")); Shift_Click(null, null); sh = Store.OpenShift(); if (sh == null) return; }
        var pay = new PayWindow(cart.Total) { Owner = this };
        customer?.ShowPay(cart.Total);
        LedDisplay.Show(LedDisplay.Total, cart.Total);
        if (pay.ShowDialog() != true || pay.Result == null) { customer?.ShowCart(); Search.Focus(); return; }
        var (uuid, number) = Store.SaveSale(cart, pay.Result, who, sh.Uuid);
        var drawer = pay.Result.Cash > 0;
        Receipt.Bg(() => Receipt.PrintSale(uuid, drawer), err => { if (err != null) Toast(Lng.T("Чек басылмады: ") + err); });
        customer?.ShowThanks(pay.Result.Change);
        if (pay.Result.Change > 0) LedDisplay.Show(LedDisplay.Change, pay.Result.Change); else LedDisplay.Reset();
        cart.Clear();
        Toast(Lng.F("Сатылды: чек № {0}", number) + (pay.Result.Change > 0 ? Lng.F(", қайтарым {0}", Money.Fmt(pay.Result.Change)) : ""));
        LoadTiles();
        _ = SyncService.Now();
        Search.Focus();
    }

    // ---------- Ауысым ----------
    static string ShiftTitle() { var sh = Store.OpenShift(); return sh == null ? Lng.T("Смена жабық: ашу") : Lng.T("Смена (") + sh.Opened.Substring(11, 5) + Lng.T("), X/Z-есеп, ақша"); }

    void Shift_Click(object? s, RoutedEventArgs? e)
    {
        new ShiftWindow(who) { Owner = this }.ShowDialog();
        OnSync(); Search.Focus();
    }

    // ---------- Жоғарғы батырмалар ----------
    void New_Click(object s, RoutedEventArgs e)
    {
        if (salesOpen) { ShowSales(false); return; } // Сатылымдардан кассаға қайту (себет сол қалпында)
        if (cart.Count > 0) { Store.Park(cart, Lng.T("Чек"), who); cart.Clear(); ParkedState(); Toast(Lng.T("Алдыңғы чек «Қалдырылған» тізіміне сақталды")); }
        Search.Text = ""; Search.Focus();
    }

    void Orders_Click(object s, RoutedEventArgs e) => SalesList(false);
    void Debts_Click(object s, RoutedEventArgs e) => SalesList(true);

    void SalesList(bool debts)
    {
        if (!debts) { ShowSales(true); return; }
        new OrdersWindow(who, debts) { Owner = this }.ShowDialog();
        LoadTiles(); OnSync(); Search.Focus();
    }

    // Сатылымдар — бөлек терезе емес, осы терезенің беті: жоғарғы мәзір сол қалпында қалады
    SalesPage? sales;
    bool salesOpen;
    void ShowSales(bool on)
    {
        salesOpen = on;
        if (on && sales == null) { sales = new SalesPage(this, who); PageHost.Content = sales; PageInfo.Content = sales.Info; }
        var v = on ? Visibility.Visible : Visibility.Collapsed;
        PageHost.Visibility = PageHead.Visibility = v;
        ProdCard.Visibility = CartCard.Visibility = SearchCard.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        NewTab.Style = (Style)FindResource(on ? "TopBtn" : "TopBtnAct");
        OrdersTab.Style = (Style)FindResource(on ? "TopBtnAct" : "TopBtn");
        if (on) { Motion.Fade(PageHost); Motion.Fade(PageHead); sales!.Refresh(); }
        else { Motion.Fade(ProdCard); Motion.Fade(CartCard); Motion.Fade(SearchCard); LoadTiles(); OnSync(); Search.Focus(); }
    }

    void LastReceipt_Click(object s, RoutedEventArgs e)
    {
        var last = Store.Sales(false).FirstOrDefault();
        if (last == null) Toast(Lng.T("Бүгін сатылым әлі жоқ")); else Reprint(last.Uuid);
        Search.Focus();
    }

    void Reprint(string uuid)
    {
        if (Receipt.Printer == "") { Toast(Lng.T("Принтер таңдалмаған: Мәзір → Баптаулар")); return; }
        Receipt.Bg(() => Receipt.PrintSale(uuid, false), err => Toast(err == null ? Lng.T("Чек басылды") : Lng.T("Чек басылмады: ") + err));
    }

    // ---------- Мәзір: ақ карточка, иконкалар, жасыл hover (Windows-тың сұр мәзірі емес) ----------
    void Menu_Click(object s, RoutedEventArgs e)
    {
        var list = new StackPanel { Margin = new Thickness(6) };
        // Мәзір — жеке шағын терезе (Popup емес): басу әрқашан түседі, басқа жерді басса жабылады
        var pop = new Window
        {
            Owner = this, Tag = "nodim", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, FontFamily = FontFamily,
            Content = new Border
            {
                Background = Brushes.White, CornerRadius = new CornerRadius(12), Margin = new Thickness(12), MinWidth = 318,
                BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1), Child = list,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = .10, Color = Colors.Black },
            },
        };
        bool closing = false;
        // Жабарда алдымен басты терезені белсенді етеміз: әйтпесе Windows белсенділікті басқа программаға береді де, касса жиырылып қалады
        // (Deactivated ішінде бірден жапса, Windows басты терезені артқа жібереді — сондықтан кейінге қалдырамыз)
        void CloseMenu()
        {
            if (closing) return;
            closing = true;
            var ours = Application.Current.Windows.OfType<Window>().Any(w => w != pop && w.IsActive) || pop.IsActive;
            if (ours) Activate();
            pop.Close();
            if (ours) Activate();
        }
        pop.Deactivated += (_, _) => Dispatcher.BeginInvoke(CloseMenu, System.Windows.Threading.DispatcherPriority.Input);
        // Мәзірден тыс жерді басу (басты терезе) — тек мәзір жабылады
        void OwnerDown(object? o, MouseButtonEventArgs a) { if (!closing) { CloseMenu(); a.Handled = true; } }
        PreviewMouseDown += OwnerDown;
        pop.Closed += (_, _) => PreviewMouseDown -= OwnerDown;
        pop.PreviewKeyDown += (_, k) => { if (k.Key == Key.Escape) CloseMenu(); };
        pop.Loaded += (_, _) =>
        {
            // MenuBtn-нің оң жақ шетіне тураланады (DPI ескеріледі)
            var m = PresentationSource.FromVisual(this)!.CompositionTarget!.TransformFromDevice;
            var br = m.Transform(MenuBtn.PointToScreen(new Point(MenuBtn.ActualWidth, MenuBtn.ActualHeight)));
            pop.Left = br.X - pop.ActualWidth + 12; pop.Top = br.Y - 4;
        };
        // Бас бөлім (веб .menu_ci): сұр дөңгелек аватар + аты + дүкен
        var head = new DockPanel { Margin = new Thickness(10, 8, 6, 10), LastChildFill = true };
        // Кассирді ауыстыру — бас жақта, аттың жанында (жасыл шағын батырма)
        var swRow = new StackPanel { Orientation = Orientation.Horizontal };
        swRow.Children.Add(new Viewbox { Width = 15, Height = 15, Margin = new Thickness(0, 0, 7, 0), Child = new System.Windows.Shapes.Path { Data = (Geometry)FindResource("IcSwap"), Style = (Style)FindResource("Ic"), Stroke = (Brush)FindResource("GreenInk") } });
        swRow.Children.Add(new TextBlock { Text = Lng.T("Ауыстыру"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("GreenInk"), VerticalAlignment = VerticalAlignment.Center });
        var sw = new Button { Content = new Border { Background = (Brush)FindResource("GreenBg"), CornerRadius = new CornerRadius(17), Height = 34, Padding = new Thickness(12, 0, 14, 0), Child = swRow },
            Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), ToolTip = Lng.T("Кассирді ауыстыру"),
            Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) } };
        System.Windows.Automation.AutomationProperties.SetAutomationId(sw, "SwitchCashier");
        sw.Click += (_, _) => { CloseMenu(); Dispatcher.BeginInvoke(() => { if (cart.Count > 0) { Store.Park(cart, Lng.T("Чек"), who); cart.Clear(); } Core.Splash.Show(); locking = true; Close(); App.Lock(); }); };
        DockPanel.SetDock(sw, Dock.Right);
        head.Children.Add(sw);
        head.Children.Add(new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = (Brush)FindResource("SearchBg"), Margin = new Thickness(0, 0, 12, 0),
            Child = new Viewbox { Width = 20, Height = 20, Child = new System.Windows.Shapes.Path { Data = (Geometry)FindResource("IcUser"), Style = (Style)FindResource("Ic"), Stroke = (Brush)FindResource("Muted") } } });
        var nm = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        nm.Children.Add(new TextBlock { Text = who.Name, FontWeight = FontWeights.SemiBold, FontSize = 15 });
        nm.Children.Add(new TextBlock { Text = Db.Get("company_name") + (Points.Current is { } pt ? " · " + pt.Name : Db.Get("branch_name") is { Length: > 0 } b ? " · " + b : ""), Foreground = (Brush)FindResource("Muted"), FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
        head.Children.Add(nm);
        list.Children.Add(head);
        // Күй: желі, жіберілмеген жазба, соңғы синхрон, нұсқа (бұрынғы бөлек терезенің орнына — осында)
        var st = new StackPanel { Margin = new Thickness(12, 0, 12, 10) };
        var on = SyncService.Online;
        st.Children.Add(new TextBlock { Text = "● " + (on ? Lng.T("Онлайн") : Lng.T("Офлайн")), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource(on ? "GreenInk" : "Red") });
        var muted = (Brush)FindResource("Muted");
        st.Children.Add(new TextBlock { Text = Lng.F("Серверге жіберілмеген: {0}", SyncService.Pending), FontSize = 12, Foreground = muted, Margin = new Thickness(0, 3, 0, 0) });
        if (SyncService.LastSync is DateTime ls) st.Children.Add(new TextBlock { Text = Lng.T("Соңғы синхрон ") + ls.ToString("dd.MM HH:mm"), FontSize = 12, Foreground = muted, Margin = new Thickness(0, 2, 0, 0) });
        st.Children.Add(new TextBlock { Text = Lng.T("Нұсқа ") + Sync.Api.Ver, FontSize = 12, Foreground = muted, Margin = new Thickness(0, 2, 0, 0) });
        list.Children.Add(st);
        list.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Line"), Margin = new Thickness(6, 0, 6, 6) });
        void Item(string icon, string text, Action a, bool red = false)
        {
            var ic = new System.Windows.Shapes.Path { Data = (Geometry)FindResource(icon), Style = (Style)FindResource("Ic") };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Viewbox { Width = 19, Height = 19, Margin = new Thickness(0, 0, 12, 0), Child = ic });
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            var btn = new Button { Style = (Style)FindResource("MenuRow"), Content = row };
            if (red) btn.Foreground = (Brush)FindResource("Red");
            btn.Click += (_, _) => { CloseMenu(); Dispatcher.BeginInvoke(a); };
            list.Children.Add(btn);
        }
        if (Core.Orders.HasDebts()) Item("IcDebt", Lng.T("Қарыздар"), () => Debts_Click(null!, null!));
        Item("IcClock", ShiftTitle(), () => Shift_Click(null, null));
        Item("IcSync", Lng.T("Синхрондау қазір"), async () => { Toast(Lng.T("Синхрондалуда…")); SyncService.ForceFullCatalog(); await SyncService.Now(); LoadCats(); LoadTiles(); });
        // «Ақша жәшігін ашу» әзірге жасырылған
        if (false) Item("IcBox", Lng.T("Ақша жәшігін ашу"), () => { var pr = Receipt.Printer; if (pr == "") Toast(Lng.T("Принтер таңдалмаған")); else Receipt.Bg(() => RawPrinter.OpenDrawer(pr), err => { if (err != null) Toast(err); }); });
        Item("IcPrint", Lng.T("Жапсырма басу"), () => { new LabelWindow { Owner = this }.ShowDialog(); Search.Focus(); });
        Item("IcGlobe", "Тіл / Язык: " + Lng.Langs.First(x => x.Key == Lng.Lang).Name, () =>
        {
            var i = Ask.Choose(this, "Тіл / Язык", Lng.Langs.Select(x => x.Name).ToList(), Lng.T("Таңдау"));
            if (i < 0 || Lng.Langs[i].Key == Lng.Lang) return;
            if (cart.Count > 0) { Store.Park(cart, Lng.T("Чек"), who); cart.Clear(); }
            Lng.Switch(Lng.Langs[i].Key);
        });
        Item("IcCheck", Lng.T("Жаңартуды тексеру"), async () =>
        {
            Toast(Lng.T("Тексерілуде…"));
            await Updater.Check();
            Toast(Updater.State switch
            {
                Updater.St.Downloading => Lng.F("Жаңа нұсқа {0} жүктелуде", Updater.Ver),
                Updater.St.Ready => Lng.F("Жаңа нұсқа {0} дайын", Updater.Ver),
                Updater.St.Failed => Updater.Error ?? Lng.T("Жаңарту жүктелмеді"),
                _ => Lng.T("Соңғы нұсқа орнатылған"),
            });
        });
        Item("IcExpand", Lng.T("Толық экран") + "  (F11)", ToggleFull);
        Item("IcGear", Lng.T("Баптаулар"), () => { new SettingsWindow { Owner = this }.ShowDialog(); customer?.Close(); customer = CustomerWindow.Open(cart); });
        list.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Line"), Margin = new Thickness(6, 6, 6, 6) });
        Item("IcLogout", Lng.T("Бағдарламаны жабу"), () => { if (cart.Count > 0) { Store.Park(cart, Lng.T("Чек"), who); cart.Clear(); } Application.Current.Shutdown(); }, red: true);
        pop.Show();
    }

    string catStamp = "";
    void OnSync() => Dispatcher.BeginInvoke(() =>
    {
        // Каталог жаңарса (түс, атау, баға): санаттар мен плиткалар қайта салынады
        var st = Db.Get("catalog_since");
        if (st != catStamp) { var first = catStamp == ""; catStamp = st; if (!first || IsLoaded) { LoadCats(); LoadTiles(); } }
        NetDot.Fill = (Brush)FindResource(SyncService.Online ? "Green" : "Red");
        var sh = Store.OpenShift();
        NetText.Text = (SyncService.Online ? Lng.T("Онлайн") : Lng.T("Офлайн")) + (SyncService.Pending > 0 ? Lng.F(" · кезекте {0}", SyncService.Pending) : "") + (sh == null ? Lng.T(" · смена жабық") : "");
        NetText.Foreground = (Brush)FindResource(sh == null ? "Red" : "Muted");
        NetText.ToolTip = SyncService.LastError ?? (SyncService.LastSync is DateTime d ? Lng.T("Соңғы синхрон ") + d.ToString("HH:mm") : null);
    });

    // ---------- Пернелер ----------
    // Толық экран ⇄ қалыпты терезе (F11 не мәзір), таңдау сақталады
    void ToggleFull()
    {
        var full = WindowStyle != WindowStyle.None;
        Db.Set("fullscreen", full ? "1" : "0");
        WindowState = WindowState.Normal;
        WindowStyle = full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = full ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowState = WindowState.Maximized;
    }

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11) { ToggleFull(); e.Handled = true; return; }
        if (salesOpen) { if (e.Key == Key.Escape) { ShowSales(false); e.Handled = true; } return; }
        if (e.Key == Key.Enter && TryScan()) { e.Handled = true; return; }
        switch (e.Key)
        {
            case Key.F2: Search.Focus(); Search.SelectAll(); break;
            case Key.F4: if (Lines.SelectedItem is CartLine l) EditQty(l); break;
            case Key.F8: Discount_Click(null, null); break;
            case Key.F9: Park_Click(null, null); break;
            case Key.F12: Pay_Click(null, null); break;
            case Key.Delete when Search.Text == "" && Lines.SelectedItem is CartLine d: cart.Lines.Remove(d); break;
            case Key.Add when Lines.SelectedItem is CartLine a: a.Qty += 1; break;
            case Key.Subtract when Lines.SelectedItem is CartLine m && m.Qty > 1: m.Qty -= 1; break;
            case Key.Up when cart.Count > 0: Lines.SelectedIndex = Math.Max(0, Lines.SelectedIndex - 1); break;
            case Key.Down when cart.Count > 0: Lines.SelectedIndex = Math.Min(cart.Count - 1, Lines.SelectedIndex + 1); break;
            default: return;
        }
        e.Handled = true;
    }

    long lastTotal;
    void Toast(string text) => NetText.Dispatcher.BeginInvoke(() => Ask.Toast(this, text));
}
