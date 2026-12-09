using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BerikKassa.Core;
using BerikKassa.Data;
using BerikKassa.Hw;
using Label = BerikKassa.Hw.Label;

namespace BerikKassa.Views;

// Жапсырма (этикетка) басу: сол жақта тауар таңдау (іздеу, сканер, санат), оң жақта басылатын тізім, өлшем, алдын ала көрініс.
// Принтер мен басу тәсілі осы беттің өзінде («Принтер» батырмасы), бөлек мәзір жоқ.
public class LabelWindow : Window
{
    readonly List<LabelItem> chosen = [];
    readonly StackPanel found = new(), picked = new();
    readonly WrapPanel cats = new();
    readonly TextBox search = new();
    readonly Image prev = new() { Stretch = Stretch.Uniform, MaxHeight = 150, MaxWidth = 300 };
    readonly TextBlock hint = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    readonly Button go;
    long cat;
    string size = Label.SizeKey;
    LabelItem? last;
    readonly List<RadioButton> sizeRadios = [];
    IEnumerable<RadioButton> FindRadios() => sizeRadios;
    readonly TextBlock prText = new() { FontSize = 14 };

    static T R<T>(string k) => (T)Application.Current.FindResource(k);
    static UIElement Ic(string key, double sz = 18) => new Viewbox { Width = sz, Height = sz, Child = new System.Windows.Shapes.Path { Data = R<Geometry>(key), Style = R<Style>("Ic"), StrokeThickness = 2.2 } };

    public LabelWindow()
    {
        Style = R<Style>("Dlg"); WindowStartupLocation = WindowStartupLocation.CenterOwner; Title = Lng.T("Жапсырма басу");
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; } };
        double listH = Math.Max(220, Math.Min(430, SystemParameters.WorkArea.Height / Look.Scale - 420));

        // ----- сол жақ: тауар таңдау -----
        var left = new StackPanel { Width = 500 };
        search.Style = R<Style>("SearchField"); search.Tag = Lng.T("Атауы не штрихкод (сканерлеуге болады)");
        System.Windows.Automation.AutomationProperties.SetAutomationId(search, "LabelSearch");
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        timer.Tick += (_, _) => { timer.Stop(); LoadFound(); };
        search.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true; timer.Stop();
            // сканер: дәл штрихкод табылса бірден тізімге қосылады
            var (p, _) = Store.ByBarcode(search.Text);
            if (p != null) { Add(p); search.Clear(); } else LoadFound();
        };
        left.Children.Add(search);
        left.Children.Add(new ScrollViewer { Content = cats, MaxHeight = 116, Margin = new Thickness(0, 10, 0, 2), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
        left.Children.Add(new ScrollViewer { Content = found, Height = listH, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(0, 0, 6, 0) });

        // ----- оң жақ: басылатын тізім, өлшем, көрініс -----
        var right = new StackPanel { Width = 400, Margin = new Thickness(24, 0, 0, 0) };
        // Принтер: осы беттен таңдалады (веб-кассадағыдай бір мәзір)
        var pr = new Button { Style = R<Style>("DashBtn"), Height = 40, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12), Content = prText };
        System.Windows.Automation.AutomationProperties.SetAutomationId(pr, "LabelPrinter");
        pr.Click += (_, _) => { new SettingsWindow(labels: true) { Owner = this }.ShowDialog(); size = Db.Get("label_size", size); foreach (var rb in FindRadios()) rb.IsChecked = (string)rb.Tag == size; Preview(); };
        right.Children.Add(pr);
        right.Children.Add(Ask.Label(Lng.T("Басылатын жапсырмалар")));
        right.Children.Add(new ScrollViewer { Content = picked, Height = Math.Max(120, listH - 190), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(0, 0, 6, 0) });
        right.Children.Add(Ask.Label(Lng.T("Жапсырма өлшемі, мм"), 10));
        var sizes = new WrapPanel();
        foreach (var z in Label.Sizes)
        {
            var rb = new RadioButton { Style = R<Style>("Seg"), GroupName = "lbl_size", Height = 44, FontSize = 14, Padding = new Thickness(12, 0, 12, 0), Content = z.W + "×" + z.H, IsChecked = z.Key == size, Tag = z.Key };
            sizeRadios.Add(rb);
            System.Windows.Automation.AutomationProperties.SetAutomationId(rb, "size=" + z.Key);
            rb.Checked += (_, _) => { size = z.Key; Db.Set("label_size", size); Preview(); };
            sizes.Children.Add(rb);
        }
        right.Children.Add(sizes);
        right.Children.Add(new Border { Background = R<Brush>("Bg"), CornerRadius = new CornerRadius(12), Padding = new Thickness(14), Margin = new Thickness(0, 6, 0, 0), Height = 180,
            Child = new Border { Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderBrush = R<Brush>("Line"), BorderThickness = new Thickness(1), Child = prev } });
        RenderOptions.SetBitmapScalingMode(prev, BitmapScalingMode.HighQuality);
        right.Children.Add(hint);
        go = Ask.Ok(Lng.T("Басып шығару"), Print);
        go.IsDefault = false;
        System.Windows.Automation.AutomationProperties.SetAutomationId(go, "LabelPrint");
        right.Children.Add(go);

        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } };
        Loaded += (_, _) => { LoadCats(); LoadFound(); Draw(); search.Focus(); };
    }

    void LoadCats()
    {
        cats.Children.Clear();
        void Chip(long id, string name)
        {
            var b = new Button { Style = R<Style>("Chip"), Content = name, Height = 44, FontSize = 14, MinWidth = 0, Tag = id };
            b.Click += (_, _) => { cat = id; foreach (Button x in cats.Children) Mark(x); LoadFound(); };
            Mark(b);
            cats.Children.Add(b);
        }
        void Mark(Button b) { var on = (long)b.Tag == cat; b.Background = on ? R<Brush>("GreenBg") : Brushes.White; b.Foreground = R<Brush>(on ? "GreenInk" : "Ink"); }
        Chip(0, Lng.T("Барлығы"));
        foreach (var (id, name, _) in Store.Catalogs()) Chip(id, name);
    }

    void LoadFound()
    {
        found.Children.Clear();
        var q = search.Text.Trim();
        var list = Store.Products(q == "" ? cat : 0, q == "" ? null : q, 200);
        foreach (var p in list)
        {
            var row = new DockPanel();
            var pr = new TextBlock { Text = p.PriceText, FontWeight = FontWeights.SemiBold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(pr, Dock.Right); row.Children.Add(pr);
            row.Children.Add(new TextBlock { Text = p.Name, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = R<Style>("RowCard"), Content = row, MinHeight = 50, Focusable = false };
            b.Click += (_, _) => Add(p);
            found.Children.Add(b);
        }
        if (list.Count == 0) found.Children.Add(new TextBlock { Text = Lng.T("Тауар табылмады"), Foreground = R<Brush>("Muted"), FontSize = 15, Margin = new Thickness(4, 16, 0, 0) });
    }

    void Add(Product p)
    {
        var it = chosen.FirstOrDefault(x => x.ProductId == p.Id);
        if (it != null) it.Qty = Math.Min(500, it.Qty + 1);
        else chosen.Add(it = Label.From(p));
        last = it;
        Draw();
    }

    void Draw()
    {
        picked.Children.Clear();
        foreach (var it in chosen)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            Button Sq(string icon, Action a)
            {
                var b = new Button { Style = R<Style>("Sq"), Width = 46, Height = 46, Content = Ic(icon, 16), Margin = new Thickness(6, 0, 0, 0) };
                b.Click += (_, _) => { a(); last = it; Draw(); };
                DockPanel.SetDock(b, Dock.Right);
                return b;
            }
            row.Children.Add(Sq("IcPlus", () => it.Qty = Math.Min(500, it.Qty + 1)));
            var qty = new Button { Style = R<Style>("Link"), Content = it.Qty.ToString(), FontSize = 18, FontWeight = FontWeights.SemiBold, MinWidth = 40, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 2, 0) };
            qty.Click += (_, _) => { if (Ask.Number(this, it.Name, Lng.T("Жапсырма саны (500-ге дейін)"), it.Qty.ToString()) is double v) { it.Qty = (int)Math.Max(0, Math.Min(500, v)); if (it.Qty == 0) chosen.Remove(it); last = it; Draw(); } };
            DockPanel.SetDock(qty, Dock.Right); row.Children.Add(qty);
            row.Children.Add(Sq(it.Qty <= 1 ? "IcTrash" : "IcMinus", () => { if (--it.Qty <= 0) chosen.Remove(it); }));
            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            txt.Children.Add(new TextBlock { Text = it.Name, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(it.Code) ? Lng.T("штрихкоды жоқ") : it.Code, FontSize = 12, Foreground = R<Brush>(string.IsNullOrEmpty(it.Code) ? "Amber" : "Muted") });
            row.Children.Add(txt);
            picked.Children.Add(row);
        }
        if (chosen.Count == 0) picked.Children.Add(new TextBlock { Text = Lng.T("Сол жақтан тауарды басыңыз не штрихкодын сканерлеңіз. Әр басқан сайын бір жапсырма қосылады."), Foreground = R<Brush>("Muted"), FontSize = 14, TextWrapping = TextWrapping.Wrap });
        int n = chosen.Sum(x => x.Qty);
        go.Content = n > 0 ? Lng.F("Басып шығару ({0})", n) : Lng.T("Басып шығару");
        go.IsEnabled = n > 0;
        Preview();
    }

    void Preview()
    {
        var it = last != null && chosen.Contains(last) ? last : chosen.LastOrDefault();
        try { prev.Source = Label.Preview(size, it ?? new LabelItem { Name = Lng.T("Тауар атауы"), Price = 1250, Code = "2000000000015" }); } catch { prev.Source = null; }
        var noCode = chosen.Count(x => string.IsNullOrEmpty(x.Code));
        hint.Foreground = R<Brush>(Label.Printer == "" || noCode > 0 ? "Amber" : "Muted");
        prText.Text = Lng.T("Принтер: ") + (Label.Printer == "" ? Lng.T("таңдалмаған") : Label.Printer) + Lng.T("  ·  баптау");
        hint.Text = Label.Printer == "" ? Lng.T("Жапсырма принтері таңдалмаған: жоғарыдағы «Принтер» батырмасын басыңыз.")
            : noCode > 0 ? Lng.F("{0} тауардың штрихкоды жоқ: сызықсыз басылады. Штрихкодты админ панельде жасауға болады (Тауарлар → Штрихкоды жоқтарға жасау).", noCode)
            : Lng.T("Принтер: ") + Label.Printer;
    }

    void Print()
    {
        if (Label.Printer == "") { Ask.Toast(this, Lng.T("Жапсырма принтері таңдалмаған: «Принтер» батырмасын басыңыз")); return; }
        var list = chosen.Select(x => new LabelItem { ProductId = x.ProductId, Name = x.Name, Price = x.Price, Unit = x.Unit, Code = x.Code, Article = x.Article, Qty = x.Qty }).ToList();
        int n = list.Sum(x => x.Qty);
        go.IsEnabled = false;
        Receipt.Bg(() => Label.Print(list), err => Dispatcher.BeginInvoke(() =>
        {
            go.IsEnabled = chosen.Count > 0;
            Ask.Toast(this, err == null ? Lng.F("Принтерге жіберілді: {0} жапсырма", n) : Lng.T("Басылмады: ") + err);
        }));
    }
}
