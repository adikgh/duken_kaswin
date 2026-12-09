using BerikKassa.Core;
using BerikKassa.Data;

namespace BerikKassa.Hw;

// Чек: принтер баптаудан (printer, paper = 58|80). Принтер таңдалмаса, басылмайды.
public static class Receipt
{
    public static string Printer => Db.Get("printer");
    public static int Cols => Db.Get("paper", "80") == "58" ? 32 : 48;

    static readonly object gate = new();
    // Фондық ағында басады; нәтижесін (null = сәтті, әйтпесе қате мәтіні) done арқылы қайтарады
    public static void Bg(Action work, Action<string?>? done = null) => Task.Run(() =>
    {
        try { lock (gate) work(); done?.Invoke(null); }
        catch (Exception e) { done?.Invoke(e.Message); }
    });
    public static void DrawerBg() { var p = Printer; if (p != "") Bg(() => RawPrinter.OpenDrawer(p)); }

    public static void PrintSale(string uuid, bool openDrawer)
    {
        if (string.IsNullOrEmpty(Printer)) return;
        using var c = Db.Open();
        var s = Db.Query(c, "SELECT number, dt, total, discount, pay_cash, pay_qr, pay_card, debt_sum, change_sum, client_phone, rcode, pay_bank FROM sale WHERE uuid = $u",
            r => (n: r.Long(0), dt: r.Str(1), total: r.Long(2), disc: r.Long(3), cash: r.Long(4), qr: r.Long(5), card: r.Long(6), debt: r.Long(7), chg: r.Long(8), ph: r.Str(9), rc: r.Str(10), bank: r.Long(11)),
            ("$u", uuid)).First();
        var items = Db.Query(c, "SELECT name, qty, price, weight, sum, unit FROM sale_item WHERE sale_uuid = $u ORDER BY id",
            r => (name: r.Str(0) ?? "", qty: r.Dbl(1), price: r.Long(2), kg: !r.IsDBNull(3), sum: r.Long(4), unit: r.Str(5) ?? "кг"), ("$u", uuid));

        var p = new EscPos(Cols);
        p.Center().Bold().Line(Db.Get("company_name", "Berik")).Bold(false);
        var br = Db.Get("branch_name"); if (br != "") p.Line(br);
        p.Line(Core.RCode.Ok(s.rc) ? Lng.F("Чек № {0}", Core.RCode.Short(s.rc)) : Lng.F("Чек № {0}", s.n)).Line(s.dt ?? "").Center(false).Sep();
        int i = 0;
        foreach (var it in items)
        {
            p.Line($"{++i}. {it.name}");
            var q = it.kg ? it.qty.ToString("0.###") + " " + it.unit : it.qty.ToString("0");
            p.Pair($"   {q} x {it.price:#,0}", $"{it.sum:#,0}");
        }
        p.Sep();
        if (s.disc > 0) p.Pair(Lng.T("Жеңілдік"), "-" + s.disc.ToString("#,0"));
        p.Bold().Big().Pair(Lng.T("ЖИЫНЫ"), s.total.ToString("#,0")).Big(false).Bold(false);
        if (s.cash > 0) p.Pair(Lng.T("Қолма-қол"), s.cash.ToString("#,0"));
        if (s.qr > 0) p.Pair("Kaspi QR", s.qr.ToString("#,0"));
        if (s.card > 0) p.Pair(Lng.T("Карта"), s.card.ToString("#,0"));
        if (s.bank > 0) p.Pair(Lng.T("Аударым"), s.bank.ToString("#,0"));
        if (s.debt > 0) p.Pair(Lng.T("Қарызға"), s.debt.ToString("#,0"));
        if (s.chg > 0) p.Pair(Lng.T("Қайтарым"), s.chg.ToString("#,0"));
        if (!string.IsNullOrEmpty(s.ph)) p.Pair(Lng.T("Клиент"), s.ph!);
        p.Sep().Center().Line("Рақмет! Спасибо за покупку!");
        // Чек коды штрихкодпен: сканерлесе кассада сол чек ашылады (қайта басу, қайтару)
        if (Core.RCode.Ok(s.rc)) p.Line().Code128(s.rc!);
        p.Center(false).Cut();
        if (openDrawer) p.Drawer();
        RawPrinter.Send(Printer, p.Bytes());
    }

    public static void PrintShift(Store.Report r, string title, long counted = -1)
    {
        if (string.IsNullOrEmpty(Printer)) return;
        var p = new EscPos(Cols);
        p.Center().Bold().Line(title).Bold(false).Line(Db.Get("company_name")).Line(Db.Now()).Center(false).Sep();
        p.Pair(Lng.T("Сатылым саны"), r.Orders.ToString());
        p.Pair(Lng.T("Түсім"), r.Total.ToString("#,0"));
        p.Pair(Lng.T("  қолма-қол"), r.Cash.ToString("#,0"));
        p.Pair("  Kaspi QR", r.Qr.ToString("#,0"));
        p.Pair(Lng.T("  карта"), r.Card.ToString("#,0"));
        p.Pair(Lng.T("  аударым"), r.Bank.ToString("#,0"));
        p.Pair(Lng.T("  қарызға"), r.Debt.ToString("#,0"));
        p.Pair(Lng.T("Жеңілдік"), r.Discount.ToString("#,0"));
        p.Sep();
        p.Pair(Lng.T("Ашылудағы ақша"), r.OpeningCash.ToString("#,0"));
        p.Pair(Lng.T("Енгізілді"), r.CashIn.ToString("#,0"));
        p.Pair(Lng.T("Алынды"), r.CashOut.ToString("#,0"));
        p.Pair(Lng.T("Қайтарылды"), r.CashRet.ToString("#,0"));
        p.Bold().Pair(Lng.T("Жәшікте болуы керек"), r.ExpectedCash.ToString("#,0")).Bold(false);
        if (counted >= 0) { p.Pair(Lng.T("Санағанда"), counted.ToString("#,0")); p.Pair(Lng.T("Айырма"), (counted - r.ExpectedCash).ToString("#,0")); }
        p.Cut();
        RawPrinter.Send(Printer, p.Bytes());
    }
}
