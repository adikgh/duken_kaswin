using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace BerikKassa.Views;

// Кезең таңдау: веб-кассадағы Berik күнтізбесімен (bdate.js) бірдей.
// [‹] [📅 Бүгін · 8 желтоқсан ˅] [›]. Басса: сол жақта жылдам батырмалар (Бүгін, Кеше, 7 күн, 30 күн, Осы ай, Өткен ай),
// оң жақта ай торы — екі басумен кезең, «Қолдану». «Бүгін» — жұмыс күні (06:00-де басталады).
public class RangePicker : StackPanel
{
    public DateTime From { get; private set; }
    public DateTime To { get; private set; }
    public event Action? Changed;
    public Func<DateTime> Today = () => DateTime.Now.AddHours(-6).Date;

    static readonly string[] MN = [Lng.T("қаңтар"), Lng.T("ақпан"), Lng.T("наурыз"), Lng.T("сәуір"), Lng.T("мамыр"), Lng.T("маусым"), Lng.T("шілде"), Lng.T("тамыз"), Lng.T("қыркүйек"), Lng.T("қазан"), Lng.T("қараша"), Lng.T("желтоқсан")];
    static readonly string[] MN1 = [Lng.T("Қаңтар"), Lng.T("Ақпан"), Lng.T("Наурыз"), Lng.T("Сәуір"), Lng.T("Мамыр"), Lng.T("Маусым"), Lng.T("Шілде"), Lng.T("Тамыз"), Lng.T("Қыркүйек"), Lng.T("Қазан"), Lng.T("Қараша"), Lng.T("Желтоқсан")];
    static readonly string[] WD = [Lng.T("Дс"), Lng.T("Сс"), Lng.T("Ср"), Lng.T("Бс"), Lng.T("Жм"), Lng.T("Сб"), Lng.T("Жс")];
    static SolidColorBrush B(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    static readonly Brush Green = B("#0EA768"), Ink = B("#1C1F1D"), Muted = B("#767C78"), Line = B("#E3E6E2"), Pill = B("#F1F3F0"), Soft = B("#E3F5EC");

    readonly Border btn = new();
    readonly TextBlock txt = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    readonly Path chev = new() { Data = Geometry.Parse("M1,1.5 L6,6.5 L11,1.5"), Stroke = Muted, StrokeThickness = 1.6, Width = 12, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    readonly Border prev, next;
    readonly Popup pop = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 8, PopupAnimation = PopupAnimation.Fade };
    readonly Grid month = new();
    readonly TextBlock head = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock hint = new() { FontSize = 13, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly StackPanel pre = new() { Width = 160 };
    readonly Border ok;
    DateTime vm;              // көрсетіліп тұрған ай
    DateTime? a, b;           // таңдалып жатқан кезең

    public RangePicker()
    {
        Orientation = Orientation.Horizontal;
        From = To = Today();
        prev = Nav("M15,6 L9,12 L15,18", () => Shift(-1));
        next = Nav("M9,6 L15,12 L9,18", () => Shift(1));

        // Негізгі батырма: жасыл күнтізбе белгісі + мәтін + төмен жебе
        var cal = new Path { Data = Geometry.Parse("M4,6 H20 V20 H4 Z M4,10 H20 M8,3 V7 M16,3 V7"), Stroke = Green, StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 24, Height = 24, Stretch = Stretch.Uniform };
        btn.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Viewbox { Width = 18, Height = 18, Child = cal }, txt, chev } };
        btn.Padding = new Thickness(12, 0, 12, 0); btn.Height = 44; btn.CornerRadius = new CornerRadius(9); btn.Background = Brushes.Transparent; btn.Cursor = Cursors.Hand;
        btn.MouseEnter += (_, _) => btn.Background = Pill; btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
        btn.MouseLeftButtonUp += (_, _) => Open();
        Children.Add(prev); Children.Add(btn); Children.Add(next);

        // Қалқымалы күнтізбе
        var navL = Nav("M15,6 L9,12 L15,18", () => { vm = vm.AddMonths(-1); Draw(); });
        var navR = Nav("M9,6 L15,12 L9,18", () => { vm = vm.AddMonths(1); Draw(); });
        var hd = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(navL, Dock.Left); DockPanel.SetDock(navR, Dock.Right);
        hd.Children.Add(navL); hd.Children.Add(navR); hd.Children.Add(head);
        for (int i = 0; i < 7; i++) month.ColumnDefinitions.Add(new ColumnDefinition());

        var no = Btn(Lng.T("Бас тарту"), Pill, Ink, () => pop.IsOpen = false);
        ok = Btn(Lng.T("Қолдану"), Green, Brushes.White, Apply);
        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(ok, Dock.Right); DockPanel.SetDock(no, Dock.Right);
        no.Margin = new Thickness(8, 0, 8, 0);
        foot.Children.Add(ok); foot.Children.Add(no); foot.Children.Add(hint);
        var footB = new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 10, 0, 0), Child = foot };

        var m = new DockPanel { Width = 330 };
        DockPanel.SetDock(hd, Dock.Top); DockPanel.SetDock(footB, Dock.Bottom);
        m.Children.Add(hd); m.Children.Add(footB); m.Children.Add(month);
        var preB = new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(0, 0, 14, 0), Margin = new Thickness(0, 0, 14, 0), Child = pre };
        var card = new Border
        {
            Background = Brushes.White, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(16), Margin = new Thickness(0, 0, 24, 24),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(16, 24, 40), Opacity = .16, BlurRadius = 40, ShadowDepth = 14, Direction = 270 },
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { preB, m } },
        };
        pop.Child = card; pop.PlacementTarget = btn;
        System.Windows.Documents.TextElement.SetFontFamily(card, (FontFamily)Application.Current.FindResource("Font"));
        Text();
    }

    // Сыртқы өзгерту (мысалы «Тазалау»)
    public void Set(DateTime from, DateTime to) { From = from.Date; To = to.Date; Text(); }
    public bool IsToday => From == Today() && To == Today();

    void Shift(int dir)
    {
        var n = (To - From).Days + 1;
        if (dir > 0 && To >= Today()) return;
        From = From.AddDays(dir * n); To = To.AddDays(dir * n);
        if (To > Today()) { To = Today(); }
        Text(); Changed?.Invoke();
    }

    void Text()
    {
        txt.Text = Nice(From, To);
        next.Opacity = To < Today() ? 1 : .35;
    }

    string Nice(DateTime x, DateTime y)
    {
        string N(DateTime d, bool yr = false) => d.Day + " " + MN[d.Month - 1] + (yr || d.Year != DateTime.Now.Year ? " " + d.Year : "");
        var t = Today();
        if (x == y) return (x == t ? Lng.T("Бүгін · ") : x == t.AddDays(-1) ? Lng.T("Кеше · ") : "") + N(x);
        if (x.Year == y.Year && x.Month == y.Month) return x.Day + " – " + N(y);
        return N(x, x.Year != y.Year) + " – " + N(y);
    }

    public void Open()
    {
        a = From; b = To; vm = new DateTime(To.Year, To.Month, 1);
        Draw(); pop.IsOpen = true;
#if DEBUG
        // Тексеру: қалқымалы күнтізбенің суреті (Popup терезе емес, BERIK_SHOT оны түсірмейді)
        if (Environment.GetEnvironmentVariable("BERIK_SHOT") is { } dir)
            Dispatcher.BeginInvoke(() =>
            {
                var el = (FrameworkElement)pop.Child;
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(el);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using var f = System.IO.File.Create(System.IO.Path.Combine(dir, "calendar.png")); enc.Save(f);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
#endif
    }

    void Apply()
    {
        if (a == null) return;
        var lo = a.Value; var hi = b ?? a.Value;
        if (hi < lo) (lo, hi) = (hi, lo);
        From = lo; To = hi; pop.IsOpen = false; Text(); Changed?.Invoke();
    }

    void Draw()
    {
        var t = Today();
        // Жылдам батырмалар
        pre.Children.Clear();
        var m0 = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
        foreach (var (name, x, y) in new[] { (Lng.T("Бүгін"), t, t), (Lng.T("Кеше"), t.AddDays(-1), t.AddDays(-1)), (Lng.T("Соңғы 7 күн"), t.AddDays(-6), t), (Lng.T("Соңғы 30 күн"), t.AddDays(-29), t), (Lng.T("Осы ай"), m0, t), (Lng.T("Өткен ай"), m0.AddMonths(-1), m0.AddDays(-1)) })
        {
            var on = a == x && (b ?? a) == y;
            var p = new Border { MinHeight = 42, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(10), Background = on ? Soft : Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 4),
                Child = new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = on ? Green : Ink, VerticalAlignment = VerticalAlignment.Center } };
            if (!on) { p.MouseEnter += (_, _) => p.Background = Pill; p.MouseLeave += (_, _) => p.Background = Brushes.Transparent; }
            var (fx, fy) = (x, y);
            p.MouseLeftButtonUp += (_, _) => { a = fx; b = fy; From = fx; To = fy; pop.IsOpen = false; Text(); Changed?.Invoke(); };
            pre.Children.Add(p);
        }

        // Ай торы
        head.Text = MN1[vm.Month - 1] + " " + vm.Year;
        month.Children.Clear(); month.RowDefinitions.Clear();
        month.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        for (int i = 0; i < 7; i++)
        {
            var w = new TextBlock { Text = WD[i], FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = i > 4 ? B("#DC2626") : Muted, Opacity = i > 4 ? .8 : 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(w, i); month.Children.Add(w);
        }
        DateTime? lo = a, hi = b ?? a;
        if (lo != null && hi != null && hi < lo) (lo, hi) = (hi, lo);
        var st = vm.AddDays(-(((int)vm.DayOfWeek + 6) % 7));
        for (int i = 0; i < 42; i++)
        {
            var d = st.AddDays(i);
            if (i == 35 && d.Month != vm.Month) break;
            if (i % 7 == 0) month.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
            bool off = d > t, sel = d == lo || d == hi, inr = lo != null && d >= lo && d <= hi;
            var cell = new Border { Margin = new Thickness(0, 2, 0, 2), CornerRadius = new CornerRadius(sel ? 8 : inr ? 0 : 8), Cursor = off ? Cursors.Arrow : Cursors.Hand,
                Background = sel ? Green : inr ? Soft : Brushes.Transparent };
            var tb = new TextBlock { Text = d.Day.ToString(), FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = sel ? Brushes.White : off ? B("#C9CDCA") : d.Month != vm.Month ? B("#A5ABA7") : d == t ? Green : Ink };
            cell.Child = tb;
            if (d == t && !sel) { cell.BorderBrush = Green; cell.BorderThickness = new Thickness(2); }
            if (!off)
            {
                var dd = d;
                if (!sel && !inr) { cell.MouseEnter += (_, _) => cell.Background = Pill; cell.MouseLeave += (_, _) => cell.Background = Brushes.Transparent; }
                // Бірінші басу — бастапқы күн, екіншісі — соңғы күн
                cell.MouseLeftButtonUp += (_, _) => { if (a == null || b != null) { a = dd; b = null; } else b = dd; Draw(); };
            }
            Grid.SetRow(cell, month.RowDefinitions.Count - 1); Grid.SetColumn(cell, i % 7);
            month.Children.Add(cell);
        }
        hint.Text = a != null && b == null ? Lng.T("Соңғы күнді басыңыз") : lo == null ? Lng.T("Күнді таңдаңыз") : Nice(lo.Value, hi!.Value);
        ok.Opacity = a == null ? .4 : 1;
    }

    static Border Nav(string geo, Action click)
    {
        var b = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            Child = new Viewbox { Width = 18, Height = 18, Child = new Path { Data = Geometry.Parse(geo), Stroke = Ink, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24 } } };
        b.MouseEnter += (_, _) => b.Background = Pill; b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, _) => click();
        return b;
    }

    static Border Btn(string text, Brush bg, Brush fg, Action click)
    {
        var b = new Border { Height = 38, Padding = new Thickness(16, 0, 16, 0), CornerRadius = new CornerRadius(8), Background = bg, Cursor = Cursors.Hand,
            Child = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center } };
        b.MouseLeftButtonUp += (_, _) => click();
        return b;
    }
}
