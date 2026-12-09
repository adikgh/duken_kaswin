using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BerikKassa.Core;
using BerikKassa.Data;
using BerikKassa.Hw;
using Label = BerikKassa.Hw.Label;

namespace BerikKassa.Views;

// Құрылғы баптаулары (Berik стилі): чек принтері, қағаз ені, таразы, Kaspi терминал, клиент экраны.
// Тізім орнына сегмент-батырмалар (Windows-тың сұр ComboBox-ы жоқ).
public class SettingsWindow : Window
{
    readonly StackPanel body = new();
    readonly List<(string k, Func<string> get)> saves = [];

    static double MaxH() => Math.Min(720, SystemParameters.WorkArea.Height / Look.Scale - 200);
    static T R<T>(string k) => (T)Application.Current.FindResource(k);

    // labels: тек жапсырма принтері (Жапсырма басу бетінен ашылады; бас Баптауларда бұл бөлім жоқ)
    public SettingsWindow(bool labels = false)
    {
        Style = R<Style>("Dlg"); WindowStartupLocation = WindowStartupLocation.CenterOwner; Title = labels ? Lng.T("Жапсырма принтері") : Lng.T("Баптаулар");
        var sv = new ScrollViewer { Content = body, MaxHeight = MaxH(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(0, 0, 6, 0) };
        var save = Ask.Ok(Lng.T("Сақтау"), () => { Save(); DialogResult = true; });
        Content = new DockPanel { Width = 620, Children = { save, sv } };
        DockPanel.SetDock(save, Dock.Bottom);
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { DialogResult = false; e.Handled = true; } };

        if (labels) { LabelSection(); return; }

        // Экран өлшемі және мәтін өлшемі (шрифт түрі әрқашан Nunito): басқан сәтте бүкіл бағдарламаға қолданылады
        var u = Section(Lng.T("Экран және мәтін өлшемі"), "IcGear");
        void Live(string k, string v) { Db.Set(k, v); Look.ApplyAll(); sv.MaxHeight = MaxH(); }
        var sc = Options(u, Lng.T("Жалпы өлшем: батырма, мәтін, терезе бірге үлкейеді"), "ui_scale", ["80", "90", "100", "110", "125", "150"], null,
            ["80%", "90%", "100%", "110%", "125%", "150%"], v => Live("ui_scale", v), 54, Look.DefScale);
        var fs = Options(u, Lng.T("Мәтін өлшемі: тек жазу үлкейеді, батырмалар орнында"), "ui_fontsize", ["85", "100", "115", "130", "145"], null,
            [Lng.T("Кіші"), Lng.T("Қалыпты"), Lng.T("Үлкен"), Lng.T("Өте үлкен"), Lng.T("Ең үлкен")], v => Live("ui_fontsize", v), 54, Look.DefFontSize);
        Action(u, Lng.T("Бастапқы қалпына келтіру"), () =>
        {
            foreach (var rb in sc.Children.OfType<RadioButton>()) rb.IsChecked = (string)rb.Tag == Look.DefScale;
            foreach (var rb in fs.Children.OfType<RadioButton>()) rb.IsChecked = (string)rb.Tag == Look.DefFontSize;
        });

        var p = Section(Lng.T("Чек принтері"), "IcPrint");
        Options(p, Lng.T("Принтер"), "printer", [""], RawPrinter.List(), [Lng.T("Жоқ")]);
        Options(p, Lng.T("Қағаз ені"), "paper", ["80", "58"], null, [Lng.T("80 мм"), Lng.T("58 мм")]);
        Options(p, Lng.T("Чек басу тәсілі: сурет кез келген принтерде қазақ әріптерін дұрыс шығарады"), "receipt_mode", ["img", "text"], null, [Lng.T("Сурет (ұсынылады)"), Lng.T("Мәтін (CP866)")]);
        Action(p, Lng.T("Тексеру чегі"), () =>
        {
            Save();
            if (Receipt.Printer == "") { Ask.Toast(this, Lng.T("Принтер таңдалмаған")); return; }
            var (pr, data) = (Receipt.Printer, new EscPos(Receipt.Cols).Center().Bold().Line("Berik Duken").Bold(false).Line(Lng.T("Принтер жұмыс істейді")).Line(Lng.T("Қазақша: әғқңөұүһі")).Cut().Bytes());
            Receipt.Bg(() => RawPrinter.Send(pr, data), err => Dispatcher.BeginInvoke(() => Ask.Toast(this, err ?? Lng.T("Жіберілді"))));
        });

        var s = Section(Lng.T("Таразы"), "IcScale");
        Options(s, Lng.T("COM-порт"), "scale_port", [""], Scale.Ports(), [Lng.T("Жоқ")]);
        Options(s, Lng.T("Жылдамдығы"), "scale_baud", ["9600", "4800", "19200", "2400"]);
        Field(s, Lng.T("Таразыға сұрау (көбіне бос; CAS үшін W, Штрих үшін 05)"), "scale_req");
        Action(s, Lng.T("Таразыны тексеру"), async () => { Save(); var kg = await Scale.Read(); Ask.Toast(this, kg is double v ? Lng.F("Салмақ: {0:0.000} кг", v) : Lng.T("Салмақ оқылмады")); });

        var d = Section(Lng.T("Сатып алушы таблосы (LED)"), "IcCard");
        Options(d, Lng.T("COM-порт"), "led_port", [""], Hw.LedDisplay.Port == "" ? Scale.Ports() : Scale.Ports().Append(Hw.LedDisplay.Port), [Lng.T("Жоқ")]);
        Options(d, Lng.T("Жылдамдығы"), "led_baud", ["2400", "9600", "4800", "19200"]);
        Action(d, Lng.T("Таблоны тексеру"), () => { Save(); Hw.LedDisplay.Show(Hw.LedDisplay.Total, 88888888); Ask.Toast(this, Hw.LedDisplay.Port == "" ? Lng.T("Порт таңдалмаған") : Lng.T("Таблода 88888888 шығуы керек")); });
        Action(d, Lng.T("Портты табу: әр портқа өз нөмірін жібереді"), () => { Save(); Hw.LedDisplay.ProbeAll(int.TryParse(Db.Get("led_baud", "2400"), out var bd) ? bd : 2400); Ask.Toast(this, Lng.T("Таблода шыққан сан — порт нөмірі (3333 = COM3)")); });

        var k = Section(Lng.T("Kaspi POS терминал"), "IcCard");
        Field(k, Lng.T("Терминал IP (жоқ болса бос)"), "kaspi_ip");

        var o = Section(Lng.T("Экран және қалдық"), "IcGear");
        Options(o, Lng.F("Клиент экраны (экран саны: {0})", System.Windows.Forms.Screen.AllScreens.Length), "customer_screen", ["0", "1"], null, [Lng.T("Жоқ"), Lng.T("Екінші экранда")]);
        Options(o, Lng.T("Толық экран (сенсорлы моноблок)"), "fullscreen", ["1", "0"], null, [Lng.T("Иә"), Lng.T("Жоқ")]);
        Options(o, Lng.T("Қалдық жетпесе ескерту"), "stock_warn", ["1", "0"], null, [Lng.T("Иә"), Lng.T("Жоқ")]);

        var ab = Section(Lng.T("Бағдарлама туралы"), "IcBox");
        ab.Children.Add(new TextBlock { Text = "Berik Duken " + Sync.Api.Ver, FontSize = 15, Margin = new Thickness(0, 8, 0, 0) });
    }

    // Жапсырма (этикетка) принтері
    void LabelSection()
    {
        var l = Section(Lng.T("Жапсырма принтері (этикетка)"), "IcPrint");
        Options(l, Lng.T("Принтер"), "label_printer", [""], RawPrinter.List(), [Lng.T("Жоқ")]);
        Options(l, Lng.T("Жапсырма өлшемі, мм"), "label_size", Label.Sizes.Select(z => z.Key).ToArray(), null, Label.Sizes.Select(z => z.W + "×" + z.H).ToArray());
        Options(l, Lng.T("Басу тәсілі: драйвер кез келген принтерге; TSPL — XPrinter, TSC, Gprinter жапсырма принтеріне тікелей"), "label_mode", ["drv", "tspl"], null, [Lng.T("Windows драйвері"), Lng.T("TSPL (тікелей)")]);
        Options(l, Lng.T("TSPL: жапсырмалар аралығы"), "label_gap", ["2", "3", "0"], null, [Lng.T("2 мм"), Lng.T("3 мм"), Lng.T("Үзіксіз лента")]);
        Options(l, Lng.T("TSPL: принтер айқындығы"), "label_dpi", ["203", "300"], null, ["203 dpi", "300 dpi"]);
        Options(l, Lng.T("Дүкен атауы"), "label_shop", ["1", "0"], null, [Lng.T("Иә"), Lng.T("Жоқ")]);
        Options(l, Lng.T("Артикул"), "label_art", ["0", "1"], null, [Lng.T("Жоқ"), Lng.T("Иә")]);
        Options(l, Lng.T("Күні"), "label_date", ["0", "1"], null, [Lng.T("Жоқ"), Lng.T("Иә")]);
        Action(l, Lng.T("Тексеру жапсырмасы"), () =>
        {
            Save();
            if (Label.Printer == "") { Ask.Toast(this, Lng.T("Жапсырма принтері таңдалмаған")); return; }
            var test = new List<LabelItem> { new() { Name = Lng.T("Тексеру: әғқңөұүһі"), Price = 1250, Code = "2000000000015", Article = "TEST-1" } };
            Receipt.Bg(() => Label.Print(test), err => Dispatcher.BeginInvoke(() => Ask.Toast(this, err ?? Lng.T("Жіберілді"))));
        });
    }

    void Save() { foreach (var (k, get) in saves) Db.Set(k, get()); }

    StackPanel Section(string title, string icon)
    {
        var inner = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(new Viewbox { Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0), Child = new System.Windows.Shapes.Path { Data = R<Geometry>(icon), Style = R<Style>("Ic") } });
        head.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        inner.Children.Add(head);
        body.Children.Add(new Border
        {
            Background = Brushes.White, BorderBrush = R<Brush>("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 14, 18, 16), Margin = new Thickness(0, 0, 0, 12), Child = inner,
        });
        return inner;
    }

    WrapPanel Options(Panel to, string label, string key, string[] fixedValues, IEnumerable<string>? more = null, string[]? titles = null, Action<string>? changed = null, double h = 44, string? def = null)
    {
        to.Children.Add(Ask.Label(label, 10));
        var values = fixedValues.Concat(more ?? []).Distinct().ToList();
        var cur = Db.Get(key, def ?? values.FirstOrDefault() ?? "");
        if (!values.Contains(cur)) cur = def ?? values.FirstOrDefault() ?? "";
        var wrap = new WrapPanel();
        var group = "g_" + key;
        foreach (var (v, i) in values.Select((v, i) => (v, i)))
        {
            var rb = new RadioButton
            {
                Style = R<Style>("Seg"), GroupName = group, Height = h, FontSize = 14, Tag = v, IsChecked = v == cur, MaxWidth = 560,
                Content = new TextBlock { Text = titles != null && i < titles.Length ? titles[i] : v, TextTrimming = TextTrimming.CharacterEllipsis },
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(rb, key + "=" + v);
            if (changed != null) rb.Checked += (_, _) => changed(v);
            wrap.Children.Add(rb);
        }
        to.Children.Add(wrap);
        saves.Add((key, () => wrap.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? ""));
        return wrap;
    }

    void Field(Panel to, string label, string key)
    {
        to.Children.Add(Ask.Label(label, 10));
        var t = new TextBox { Style = R<Style>("FormField"), Text = Db.Get(key) };
        to.Children.Add(t);
        saves.Add((key, () => t.Text.Trim()));
    }

    static void Action(Panel to, string text, Action click)
    {
        var b = new Button { Content = text, Style = R<Style>("GrayBtn"), Height = 44, FontSize = 15, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => click();
        to.Children.Add(b);
    }
}
