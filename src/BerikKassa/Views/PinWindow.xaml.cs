using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Threading;
using BerikKassa.Core;
using BerikKassa.Data;
using BerikKassa.Sync;

namespace BerikKassa.Views;

// Кіру (веб-кассадағыдай): сол жақта жасыл панель (уақыт, дүкен, қадамдар),
// оң жақта 1) қызметкерді таңдау, 2) 4 таңбалы PIN (4-ші санда өзі кіреді)
public partial class PinWindow : Window
{
    public Staff? Who { get; private set; }
    Staff? picked;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(10) };

    // Аватар түстері (веб .ps_av0–5)
    static readonly string[] avColors = ["#0EA768", "#2F80ED", "#F2994A", "#9B51E0", "#14A3B8", "#DC2626"];
    static readonly string[] avLight = ["#E3F5EC", "#E5EFFD", "#FDF0E4", "#F2E9FB", "#E2F5F8", "#FCE8E9"];

    public PinWindow()
    {
        InitializeComponent();
#if DEBUG
        // Тексеру кезінде терезе пайдаланушының пернетақта фокусын алмасын
        if (Environment.GetEnvironmentVariable("BERIK_SIZE") != null) { WindowState = WindowState.Normal; Width = 1366; Height = 768; ShowActivated = false; ShowInTaskbar = false; Left = -5000; Top = 0; WindowStartupLocation = WindowStartupLocation.Manual; }
#endif
        // Тіл: глобус + ағымдағы тіл, басса 5 тілдің тізімі (таңдаса программа сол тілде қайта ашылады)
        var lp = new StackPanel { Orientation = Orientation.Horizontal };
        lp.Children.Add(new Viewbox { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new Path { Data = (Geometry)FindResource("IcGlobe"), Style = (Style)FindResource("Ic"), Stroke = (Brush)FindResource("Muted"), StrokeThickness = 2 } });
        lp.Children.Add(new TextBlock { Text = Lng.Langs.First(x => x.Key == Lng.Lang).Name, VerticalAlignment = VerticalAlignment.Center });
        var lb = new Button { Style = (Style)FindResource("Link"), Content = lp, FontSize = 14, Margin = new Thickness(0, 0, 28, 0), Foreground = (Brush)FindResource("Muted") };
        System.Windows.Automation.AutomationProperties.SetAutomationId(lb, "lang");
        System.Windows.Automation.AutomationProperties.SetName(lb, "Тіл / Language");
        lb.Click += (_, _) =>
        {
            var i = Ask.Choose(this, "Тіл / Язык / Language", Lng.Langs.Select(x => x.Name).ToList(), Lng.T("Таңдау"));
            if (i >= 0) Lng.Switch(Lng.Langs[i].Key);
        };
        LangBox.Children.Add(lb);

        string[] steps = [Lng.T("Атыңызды таңдаңыз"), Lng.T("4 таңбалы кодыңызды енгізіңіз"), Lng.T("Сатуды бастаңыз")];
        for (int i = 0; i < steps.Length; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, i == 0 ? 0 : 16, 0, 0) };
            row.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)),
                Child = new TextBlock { Text = (i + 1).ToString(), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            row.Children.Add(new TextBlock { Text = steps[i], Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) });
            Steps.Children.Add(row);
        }
        foreach (var k in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "C", "0", "⌫" })
        {
            var b = new Button { Style = (Style)FindResource("Key"), Content = k };
            if (k is "C" or "⌫")
            {
                // Тазалау мен өшіру: фонсыз, сұр иконка (веб сияқты)
                b.Background = Brushes.Transparent; b.BorderBrush = Brushes.Transparent;
                b.Content = new Viewbox { Width = k == "C" ? 18 : 26, Height = k == "C" ? 18 : 26, Child = new Path
                {
                    Data = Geometry.Parse(k == "C" ? "M6,6 L18,18 M18,6 L6,18" : "M8,5 H20 V19 H8 L2,12 Z M11,9 L16,15 M16,9 L11,15"),
                    Style = (Style)FindResource("Ic"), Stroke = (Brush)FindResource("Muted"), StrokeThickness = 2,
                } };
            }
            System.Windows.Automation.AutomationProperties.SetName(b, k);
            b.Click += (_, _) => Press(k);
            Pad.Children.Add(b);
        }
        ShowShop();
        Tick();
        clock.Tick += (_, _) => Tick();
        clock.Start();
        Loaded += (_, _) => Pin_Changed(this, new RoutedEventArgs());
        Closed += (_, _) => clock.Stop();
    }

    static readonly string[] months = [Lng.T("қаңтар"), Lng.T("ақпан"), Lng.T("наурыз"), Lng.T("сәуір"), Lng.T("мамыр"), Lng.T("маусым"), Lng.T("шілде"), Lng.T("тамыз"), Lng.T("қыркүйек"), Lng.T("қазан"), Lng.T("қараша"), Lng.T("желтоқсан")];
    static readonly string[] days = [Lng.T("жексенбі"), Lng.T("дүйсенбі"), Lng.T("сейсенбі"), Lng.T("сәрсенбі"), Lng.T("бейсенбі"), Lng.T("жұма"), Lng.T("сенбі")];
    void Tick()
    {
        var t = Db.Local;
        Clock.Text = t.ToString("HH:mm");
        if (Users != null && Users.Children.Count == 0) LoadUsers(); // алғашқы синхрондан кейін қызметкерлер пайда болады
        DateText.Text = $"{days[(int)t.DayOfWeek]}, {t.Day} {months[t.Month - 1]}";
    }

    void ShowShop()
    {
        Company.Text = Company2.Text = Db.Get("company_name", "Berik");
        LoadUsers();
    }

    static string Ini(string name)
    {
        var p = name.Split([' '], StringSplitOptions.RemoveEmptyEntries);
        return p.Length == 0 ? "?" : (p[0].Substring(0, 1) + (p.Length > 1 ? p[1].Substring(0, 1) : "")).ToUpperInvariant();
    }

    // 1-қадам: қызметкер карточкалары
    void LoadUsers()
    {
        Users.Children.Clear();
        var list = Store.CashStaff();
        NoUsers.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (s, role, _) in list)
        {
            int ci = (int)(s.Id % 6);
            var col = (Color)ColorConverter.ConvertFromString(avColors[ci]);
            var body = new StackPanel();
            body.Children.Add(new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(avLight[ci])),
                Child = new TextBlock { Text = Ini(s.Name), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(col), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            body.Children.Add(new TextBlock { Text = s.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 14, 0, 0) });
            body.Children.Add(new TextBlock { Text = role, FontSize = 13, Foreground = (Brush)FindResource("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            var b = new Button { Style = (Style)FindResource("UserCard"), Content = body };
            System.Windows.Automation.AutomationProperties.SetName(b, s.Name);
            var who = s; var r = role;
            b.Click += (_, _) => Pick(who, r, col);
            Users.Children.Add(b);
        }
    }

    // 2-қадам: таңдалған адамның PIN беті
    void Pick(Staff s, string role, Color col)
    {
        picked = s;
        Av.Background = new SolidColorBrush(col); AvText.Text = Ini(s.Name);
        WhoName.Text = s.Name; WhoRole.Text = role;
        Pin.Password = ""; Err.Text = "";
        StaffPage.Visibility = Visibility.Collapsed; PinPage.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(new Action(() => Pin.Focus()), DispatcherPriority.Input);
    }

    void Back_Click(object sender, RoutedEventArgs e)
    {
        picked = null; Pin.Password = "";
        PinPage.Visibility = Visibility.Collapsed; StaffPage.Visibility = Visibility.Visible;
    }

    // Нүктелер: бос — сұр шеңбер, толғаны — жасыл
    void Pin_Changed(object sender, RoutedEventArgs e)
    {
        Dots.Children.Clear();
        for (int i = 0; i < 4; i++)
        {
            bool on = i < Pin.Password.Length;
            Dots.Children.Add(new Ellipse
            {
                Width = 18, Height = 18, Margin = new Thickness(8, 0, 8, 0), StrokeThickness = 1.5,
                Stroke = on ? (Brush)FindResource("Green") : new SolidColorBrush(Color.FromRgb(0xB9, 0xBF, 0xB8)),
                Fill = on ? (Brush)FindResource("Green") : Brushes.Transparent,
            });
        }
        if (Pin.Password.Length > 0) Err.Text = "";
        // 4 сан толса бірден тексереміз (5-ші сан енгізілмейді)
        if (Pin.Password.Length == 4) Dispatcher.BeginInvoke(new Action(Check), DispatcherPriority.Input);
    }

    void Press(string k)
    {
        if (k == "C") Pin.Password = "";
        else if (k == "⌫") { if (Pin.Password.Length > 0) Pin.Password = Pin.Password.Substring(0, Pin.Password.Length - 1); }
        else if (Pin.Password.Length < 4) Pin.Password += k;
        Pin.Focus();
    }

    void Pin_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Check();
        else if (e.Key == Key.Escape) Back_Click(this, e);
        // Тек сандар
        else if (!(e.Key is >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9 or Key.Back or Key.Tab)) e.Handled = true;
    }

    void Check()
    {
        if (Pin.Password.Length < 4) return;
        // Код таңдалған адамдікі болуы керек
        var s = picked == null ? null : Store.StaffByPin(picked.Id, Pin.Password);
        if (s == null) { Pin.Password = ""; Err.Text = Lng.T("Код қате, қайта енгізіңіз"); Pin.Focus(); return; }
        // Оптом / Розница: кассирдің точкасы (екеу не көп болса — таңдатамыз)
        var pts = Points.For(s);
        if (pts.Count >= 2)
        {
            var i = Ask.Choose(this, Lng.T("Точканы таңдаңыз"), pts.Select(p => p.Name).ToList(), Lng.T("Таңдау"));
            if (i < 0) { Pin.Password = ""; Pin.Focus(); return; }
            Points.Use(pts[i]);
        }
        else Points.Use(pts.FirstOrDefault());
        Who = s;
        DialogResult = true;
    }

    // Кассаны басқа дүкенге (компания кодына) қайта қосу
    async void Switch_Click(object sender, RoutedEventArgs e)
    {
        // Сервер жауап бермесе (желі, MySQL өшік) ұзақ күтпейміз: 4 секундтан соң бірден ашамыз
        await Task.WhenAny(SyncService.Now(), Task.Delay(4000));
        if (SyncService.Pending > 0 && !Ask.Confirm(this, Lng.T("Дүкенді ауыстыру"),
                Lng.F("Серверге әлі жіберілмеген {0} жазба бар. Дүкенді ауыстырсаңыз, олар өшеді.", SyncService.Pending), Lng.T("Бәрібір ауыстыру"), danger: true)) return;

        await Task.WhenAny(SyncService.Pause(), Task.Delay(3000));
        try
        {
            if (new SetupWindow { Owner = this }.ShowDialog() == true) { Back_Click(this, e); ShowShop(); Err.Text = ""; }
        }
        finally { SyncService.Paused = false; }
        _ = SyncService.Now();
    }

    void Exit_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
