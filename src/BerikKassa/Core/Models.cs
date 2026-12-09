using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BerikKassa.Core;

public class Product : Notify
{
    public long Id { get; set; }
    public long CatalogId { get; set; }
    public string Name { get; set; } = "";
    public long Price { get; set; }
    public string? Unit { get; set; }
    public string? Article { get; set; }
    public bool ChangePrice { get; set; }
    public double Stock { get; set; }
    public string? Color { get; set; }
    public string? UnitName { get; set; }   // серверден: дана, кг, г, л, мл, м ...
    public bool? FracRaw { get; set; }      // серверден: бөлшек санмен сатыла ма
    public bool IsWeight => Unit?.Trim().ToLowerInvariant() is "kg" or "кг"; // таразыдан оқылады
    // Бөлшек санмен сатылатын тауар (кг, литр, метр): қосқанда мөлшері сұралады
    public bool IsKg => FracRaw ?? IsWeight;
    public string U => !string.IsNullOrWhiteSpace(UnitName) ? UnitName!.Trim() : IsWeight ? "кг" : "дана";
    public bool IsAdd => Id is -1 or -2; // санаттың соңындағы плиткалар: «Тауар қосу» (-1), «Еркін баға» (-2)
    public bool IsFree => Id == -2;
    public bool Low => Stock <= 0;
    public string StockText => Stock.ToString("0.###") + " " + U;
    public string PriceText => Money.Fmt(Price) + (IsKg ? " / " + U : "");
    // Веб-кассадағыдай: «27000 ₸», салмақтыда «3000 ₸/кг»
    public string WebPrice => Price + " ₸" + (IsKg ? "/" + U : "");

    // Плитка түсі веб-кассадағыдай: санат түсінің 7% фоны, 22% жиегі (hover 12% / 45%)
    public System.Windows.Media.Brush Accent => Ui.Brush(Ui.CatColor(Color));
    public System.Windows.Media.Brush TileBg => Ui.Brush(Ui.Mix(Ui.CatColor(Color), .07));
    public System.Windows.Media.Brush TileLine => Ui.Brush(Ui.Mix(Ui.CatColor(Color), .22));
    public System.Windows.Media.Brush TileHoverBg => Ui.Brush(Ui.Mix(Ui.CatColor(Color), .12));
    public System.Windows.Media.Brush TileHoverLine => Ui.Brush(Ui.Mix(Ui.CatColor(Color), .45));

    // Себеттегі саны: плиткадағы жасыл белгі
    double inCart;
    public double InCart { get => inCart; set { if (inCart == value) return; inCart = value; On(); On(nameof(InCartText)); On(nameof(HasCart)); } }
    public bool HasCart => inCart > 0;
    public string InCartText => IsKg ? inCart.ToString("0.##") : inCart.ToString("0");
}

// Түстер: санат түсі (#666 әдепкі, веб-кассадағыдай) және ақпен араластыру (CSS color-mix)
public static class Ui
{
    public static System.Windows.Media.Color CatColor(string? c)
    {
        try { if (!string.IsNullOrWhiteSpace(c)) return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(c!.Trim()); } catch { }
        return System.Windows.Media.Color.FromRgb(0x66, 0x66, 0x66);
    }
    public static System.Windows.Media.Color Mix(System.Windows.Media.Color c, double k) => System.Windows.Media.Color.FromRgb(
        (byte)Math.Round(c.R * k + 255 * (1 - k)), (byte)Math.Round(c.G * k + 255 * (1 - k)), (byte)Math.Round(c.B * k + 255 * (1 - k)));
    public static System.Windows.Media.SolidColorBrush Brush(System.Windows.Media.Color c) { var b = new System.Windows.Media.SolidColorBrush(c); b.Freeze(); return b; }
}

public class Staff
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Name { get; set; } = "";
}

public abstract class Notify : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void On([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public class CartLine : Notify
{
    int no;
    public int No { get => no; set { no = value; On(); On(nameof(Title)); } }
    public string Title => $"{no}. {Name}";
    public string QtyLabel => "x " + (IsKg ? Qty.ToString("0.###") + " " + Unit : Qty.ToString("0") + " шт");
    public bool One => Qty <= 1;
    public long ProductId { get; set; }
    public string Name { get; set; } = "";
    public bool IsKg { get; set; }
    public string Unit { get; set; } = "кг";
    long price; double qty;
    public long Price { get => price; set { price = value; On(); On(nameof(Sum)); On(nameof(PriceText)); On(nameof(SumText)); } }
    // Даналы тауарда бүтін сан, салмақтыда кг (0.001 дәлдікпен)
    public double Qty { get => qty; set { qty = IsKg ? Math.Round(value, 3) : Math.Round(value); On(); On(nameof(QtyText)); On(nameof(QtyLabel)); On(nameof(One)); On(nameof(Sum)); On(nameof(SumText)); } }
    public long Sum => (long)Math.Round(Price * Qty);
    public string PriceText => Money.Fmt(Price);
    public string SumText => Money.Fmt(Sum);
    public string QtyText => IsKg ? Qty.ToString("0.###") + " " + Unit : Qty.ToString("0");
}

public class Cart : Notify
{
    public ObservableCollection<CartLine> Lines { get; } = [];
    long discount;
    public long Discount { get => discount; set { discount = Math.Max(0, Math.Min(value, Subtotal)); Changed(); } }
    public long Subtotal => Lines.Sum(l => l.Sum);
    public long Total => Math.Max(0, Subtotal - Discount);
    public string TotalText => Money.Fmt(Total);
    public int Count => Lines.Count;

    public Cart() { Lines.CollectionChanged += (_, e) =>
    {
        if (e.NewItems != null) foreach (CartLine l in e.NewItems) l.PropertyChanged += (_, _) => Changed();
        for (var i = 0; i < Lines.Count; i++) Lines[i].No = i + 1;
        Changed();
    }; }

    public void Changed() { if (discount > Subtotal) discount = Subtotal; On(nameof(Subtotal)); On(nameof(Total)); On(nameof(TotalText)); On(nameof(Count)); On(nameof(Discount)); }

    // Даналы тауар қайта сканерленсе, саны өседі; салмақты тауар әрқашан жаңа жол
    public CartLine Add(Product p, double qty = 1)
    {
        var line = p.IsKg || p.Id == 0 ? null : Lines.FirstOrDefault(l => l.ProductId == p.Id && l.Price == p.Price);
        if (line != null) { line.Qty += qty; return line; }
        line = new CartLine { ProductId = p.Id, Name = p.Name, IsKg = p.IsKg, Unit = p.IsKg ? p.U : "дана", Price = p.Price };
        line.Qty = qty;
        Lines.Add(line);
        return line;
    }

    public void Clear() { Lines.Clear(); discount = 0; Changed(); }
}

public class Payment
{
    public long Cash { get; set; }      // қолма-қол алынған (қайтарымды қоса)
    public long Qr { get; set; }        // Kaspi QR
    public long Card { get; set; }      // карта / POS терминал
    public long Debt { get; set; }      // қарызға
    public long Change { get; set; }    // қайтарым
    public string? ClientPhone { get; set; }
    public string? ClientName { get; set; }
}

public static class Money
{
    static readonly System.Globalization.NumberFormatInfo nf = new() { NumberGroupSeparator = " ", NumberDecimalDigits = 0 };
    public static string Fmt(long v) => v.ToString("#,0", nf) + " ₸";
    public static long Parse(string? s) => long.TryParse(new string((s ?? "").Where(char.IsDigit).ToArray()), out var n) ? n : 0;
}
