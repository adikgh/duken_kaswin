using BerikKassa.Data;
using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;
using BerikKassa.Sync;

namespace BerikKassa.Core;

// Тапсырыстар, чек, бас тарту/қайтару, қарыз өтеу. Сатылым статусы жоқ: төленді = сатылды; тек қайтару бар.
public class OrderLine
{
    public string? ItemUuid { get; set; }
    public long ProductId { get; set; }
    public string Name { get; set; } = "";
    public double Qty { get; set; }          // жол бірлігі (салмақты тауарда 1)
    public double? Weight { get; set; }
    public long Price { get; set; }
    public long Sum { get; set; }
    public double Returned { get; set; }
    public double Left => Math.Max(0, Qty - Returned);
    public long Unit => Qty > 0 ? (long)Math.Round(Sum / Qty) : Price;
    public string? UnitName { get; set; }
    public string QtyText => Weight is double w ? w.ToString("0.###") + " " + (UnitName ?? Lng.T("кг")) : Qty.ToString("0.###") + Lng.T(" шт");
}

public class OrderView
{
    public string Uuid { get; set; } = "";
    public long Number { get; set; }
    public string Dt { get; set; } = "";
    public long Total { get; set; }
    public long Discount { get; set; }
    public long Cash { get; set; }   // қайтарымсыз
    public long Qr { get; set; }
    public long Card { get; set; }
    public long Bank { get; set; }   // аударым
    public long Debt { get; set; }
    public long DebtRest { get; set; }
    public long ReturnedSum { get; set; }
    public string? Phone { get; set; }
    public string? ClientName { get; set; }
    public bool Remote { get; set; } // серверден (order.php) алынған
    public long UserId { get; set; }
    public string? RCode { get; set; } // чек коды (14 цифр), экранда «07-0042»
    public string NumText => Core.RCode.Ok(RCode) ? Core.RCode.Short(RCode) : Number > 0 ? Number.ToString() : "—";
    public List<OrderLine> Lines { get; set; } = [];
    public record Ret(long Number, string Dt, long Total, string Items, bool Queued);
    public List<Ret> Returns { get; set; } = [];

    public bool FullyReturned => Lines.Count > 0 && Lines.All(l => l.Left <= 0);
    public string Time => Dt.Length >= 16 ? Dt.Substring(11, 5) : Dt;
    public string Date => Dt.Length >= 10 ? Dt.Substring(8, 2) + "." + Dt.Substring(5, 2) : "";
    public string PayText
    {
        get
        {
            var p = new List<string>();
            if (Cash > 0) p.Add(Lng.T("Қолма-қол"));
            if (Qr > 0) p.Add("Kaspi QR");
            if (Card > 0) p.Add(Lng.T("Карта"));
            if (Bank > 0) p.Add(Lng.T("Аударым"));
            if (Debt > 0) p.Add(Lng.T("Қарызға"));
            return p.Count == 0 ? "—" : string.Join(" + ", p);
        }
    }
    // Ақша қайтару әдісі: тек бір түрмен төленсе сол, әйтпесе қолма-қол
    public string MoneyMethod => Cash > 0 || new[] { Qr, Card, Bank }.Count(x => x > 0) != 1 ? "cash" : Qr > 0 ? "qr" : Card > 0 ? "transfer" : "bank";
}

public static class Orders
{
    public record Row(string Uuid, long Number, string Dt, long Total, long Debt, long Returned, string? Phone, string? Name, string Pay, bool Remote = false, bool Queued = false)
    {
        public string Time => Dt.Substring(11, 5);
        public string Date => Dt.Substring(8, 2) + "." + Dt.Substring(5, 2);
    }

    const string RetSum = "(SELECT ifnull(sum(total), 0) FROM sale_return r WHERE r.sale_uuid = s.uuid)";
    const string DebtRest = "max(0, s.debt_sum - (SELECT ifnull(sum(amount), 0) FROM debt_pay d WHERE d.sale_uuid = s.uuid) - (SELECT ifnull(sum(total - pay_cash), 0) FROM sale_return r WHERE r.sale_uuid = s.uuid AND r.method = 'debt'))";

    // Бүгінгі (06:00-ден) не іздеу бойынша (№ не телефон); debts — ашық қарызы барлар
    public static List<Row> List(string? q, bool debts)
    {
        using var c = Db.Open();
        var day = Db.Local.AddHours(-6).ToString("yyyy-MM-dd") + " 06:00:00";
        q = q?.Trim();
        var where = debts ? $"{DebtRest} > 0" : string.IsNullOrEmpty(q) ? "s.dt >= $d" : "1";
        if (!string.IsNullOrEmpty(q))
            where += q!.All(char.IsDigit) && q.Length <= 5 ? " AND s.number = $n" : " AND (s.client_phone LIKE $q OR s.client_name LIKE $q)";
        return Db.Query(c, $"""
            SELECT s.uuid, s.number, s.dt, s.total, {(debts ? DebtRest : "s.debt_sum")}, {RetSum}, s.client_phone, s.client_name,
                   s.pay_cash - s.change_sum, s.pay_qr, s.pay_card, s.debt_sum, s.synced, s.pay_bank
            FROM sale s WHERE {where} ORDER BY s.dt DESC LIMIT 300
            """, r =>
        {
            var v = new OrderView { Cash = r.Long(8), Qr = r.Long(9), Card = r.Long(10), Debt = r.Long(11), Bank = r.Long(13) };
            return new Row(r.Str(0)!, r.Long(1), r.Str(2)!, r.Long(3), r.Long(4), r.Long(5), r.Str(6), r.Str(7), v.PayText, Queued: r.Long(12) == 0);
        }, ("$d", day), ("$n", long.TryParse(q, out var n) ? n : 0), ("$q", "%" + q + "%"));
    }

    // ---------- Тапсырыстар беті (веб-кассадағы кесте): күн бойынша не іздеу бойынша ----------
    public record SaleRow(string Uuid, long Number, string Dt, long UserId, string? Phone, string? Name, long Cash, long Qr, long Card, long Debt,
        double Qty, long Total, long Returned, bool Remote, bool Queued, string? RCode = null, long Bank = 0)
    {
        public string NumText => Core.RCode.Ok(RCode) ? Core.RCode.Short(RCode) : Number > 0 ? Number.ToString() : "—";
        public string Kind => Debt > 0 && Cash + Qr + Card + Bank == 0 ? "debt" : new[] { Cash, Qr, Card, Bank }.Count(x => x > 0) > 1 ? "mixed" : Qr > 0 ? "qr" : Card > 0 ? "transfer" : Bank > 0 ? "bank" : "cash";
        public string PayText
        {
            get
            {
                if (Kind == "debt") return Lng.T("Қарыз");
                var p = new List<string>();
                if (Kind == "mixed") { if (Cash > 0) p.Add(Lng.T("Қолма-қол ") + Money.Fmt(Cash)); if (Qr > 0) p.Add("Kaspi QR " + Money.Fmt(Qr)); if (Card > 0) p.Add(Lng.T("Карта ") + Money.Fmt(Card)); if (Bank > 0) p.Add(Lng.T("Аударым") + " " + Money.Fmt(Bank)); }
                else p.Add(Kind == "qr" ? "Kaspi QR" : Kind == "transfer" ? Lng.T("Карта") : Kind == "bank" ? Lng.T("Аударым") : Lng.T("Қолма-қол"));
                if (Debt > 0) p.Add(Lng.T("Қарыз ") + Money.Fmt(Debt));
                return string.Join(" · ", p);
            }
        }
        // Күйі: веб-кассадағыдай
        public int State => Returned <= 0 ? 0 : Returned >= Total ? 2 : 1;
    }

    // from..to: жұмыс күндері (әрқайсысы 06:00-ден келесі 06:00-ге дейін); q бос емес болса — барлық күн бойынша № не телефон
    public static List<SaleRow> Day(DateTime from, DateTime to, string? q)
    {
        q = q?.Trim();
        var d1 = from.Date.AddHours(6).ToString("yyyy-MM-dd HH:mm:ss"); var d2 = to.Date.AddDays(1).AddHours(6).ToString("yyyy-MM-dd HH:mm:ss");
        var num = !string.IsNullOrEmpty(q) && q!.All(char.IsDigit) && q.Length <= 6;
        var digits = new string((q ?? "").Where(char.IsDigit).ToArray());
        // Чек коды: толық 14 цифр — барлық күн бойынша; қысқа «07-0042» — таңдалған күндер ішінде
        var full = RCode.Ok(q);
        var shortRc = !full && System.Text.RegularExpressions.Regex.IsMatch(q ?? "", @"^\d{2}-\d{1,4}$") ? q!.Substring(0, 2) + q.Substring(3).PadLeft(4, '0') : null;
        var where = string.IsNullOrEmpty(q) ? "s.dt >= $d1 AND s.dt < $d2" : full ? "s.rcode = $rc" : shortRc != null ? "s.dt >= $d1 AND s.dt < $d2 AND substr(s.rcode, 8, 6) = $rs"
            : num ? "s.number = $n" : "(s.client_phone LIKE $q OR s.client_name LIKE $qq)";
        using var c = Db.Open();
        var local = Db.Query(c, $"""
            SELECT s.uuid, s.number, s.dt, ifnull(s.user_id, 0), s.client_phone, s.client_name, s.pay_cash - s.change_sum, s.pay_qr, s.pay_card, s.debt_sum,
                   (SELECT ifnull(sum(CASE WHEN i.weight IS NULL THEN i.qty ELSE 1 END), 0) FROM sale_item i WHERE i.sale_uuid = s.uuid), s.total, {RetSum}, s.synced, s.rcode, s.pay_bank
            FROM sale s WHERE {where} ORDER BY s.dt DESC LIMIT 2000
            """, r => new SaleRow(r.Str(0)!, r.Long(1), r.Str(2)!, r.Long(3), r.Str(4), r.Str(5), r.Long(6), r.Long(7), r.Long(8), r.Long(9), r.Dbl(10), r.Long(11), r.Long(12), false, r.Long(13) == 0, r.Str(14), r.Long(15)),
            ("$rc", q), ("$rs", shortRc), ("$d1", d1), ("$d2", d2), ("$n", long.TryParse(q, out var n) ? n : 0), ("$q", "%" + (digits == "" ? q : digits) + "%"), ("$qq", "%" + q + "%"));
        // Сервер берген нөмір (точкалар/кассалар ортақ нөмірлеуі) — жергіліктіден басым
        var sn = ServerSales.GroupBy(r => r.Uuid).ToDictionary(g => g.Key, g => g.First());
        local = local.Select(r => !sn.TryGetValue(r.Uuid, out var x) ? r : r with { Number = x.Number > 0 ? x.Number : r.Number, RCode = RCode.Ok(x.RCode) ? x.RCode : r.RCode }).ToList();
        var have = new HashSet<string>(local.Select(r => r.Uuid));
        bool InDays(SaleRow r) => string.CompareOrdinal(r.Dt, d1) >= 0 && string.CompareOrdinal(r.Dt, d2) < 0;
        var srv = ServerSales.Where(r => !have.Contains(r.Uuid) && (string.IsNullOrEmpty(q) ? InDays(r)
            : full ? r.RCode == q : shortRc != null ? InDays(r) && RCode.Ok(r.RCode) && r.RCode!.Substring(7, 6) == shortRc
            : num ? r.Number.ToString() == q : digits != "" && (r.Phone ?? "").Contains(digits)));
        return local.Concat(srv).OrderByDescending(r => r.Dt).ToList();
    }

    public static List<SaleRow> ServerSales { get; private set; } = [];

    // ---------- Сервердегі заказдар (state.php): осы точканың барлық кассасы және веб-касса ----------
    // Сервер уақыты кассадан өзгеше белдеуде болуы мүмкін: айырманы сағатқа дөңгелектеп, көрсеткенде қосамыз.
    public static List<Row> ServerRows { get; private set; } = [];
    public static DateTime? ServerAt { get; private set; }
    public static TimeSpan ServerShift { get; private set; }

    public static async Task<bool> LoadServer()
    {
        try
        {
            var j = await Sync.Api.Call("state.php", new { api = 3 });
            if (!DateTime.TryParse(j["time"]?.ToString(), out var srvNow)) srvNow = Db.Local;
            var shift = ServerShift = TimeSpan.FromHours(Math.Round((Db.Local - srvNow).TotalHours));
            long N(System.Text.Json.Nodes.JsonNode? n) => Money.Parse(n?.ToString());
            var list = new List<Row>(); var sales = new List<SaleRow>();
            foreach (var x in j["orders"]?.AsArray() ?? [])
            {
                var o = x!["order"]!;
                if (!DateTime.TryParse(o["ins_dt"]?.ToString(), out var dt)) continue;
                var v = new OrderView { Cash = N(o["pay_cash"]), Qr = N(o["pay_qr"]), Card = N(o["pay_transfer"]), Bank = N(o["pay_bank"]), Debt = N(o["debt_sum"]) };
                if (v.Cash + v.Qr + v.Card + v.Bank + v.Debt == 0)
                    switch (o["payment_method"]?.ToString()) { case "qr": v.Qr = N(o["total"]); break; case "transfer": v.Card = N(o["total"]); break; case "bank": v.Bank = N(o["total"]); break; case "debt": v.Debt = N(o["total"]); break; default: v.Cash = N(o["total"]); break; }
                list.Add(new Row(x["uuid"]?.ToString() ?? "", N(o["number"]), (dt + shift).ToString("yyyy-MM-dd HH:mm:ss"), N(o["total"]), v.Debt, 0,
                    o["phone"]?.ToString(), null, v.PayText, Remote: true));
                double qn = 0;
                foreach (var p in x["products"]?.AsArray() ?? [])
                    qn += double.TryParse(p?["weight"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w) && w > 0 ? 1
                        : double.TryParse(p?["quantity"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var q1) ? q1 : 1;
                sales.Add(new SaleRow(x["uuid"]?.ToString() ?? "", N(o["number"]), (dt + shift).ToString("yyyy-MM-dd HH:mm:ss"), N(o["user_id"]), o["phone"]?.ToString(), null,
                    v.Cash, v.Qr, v.Card, v.Debt, qn, N(o["total"]), 0, true, false, o["rcode"]?.ToString(), v.Bank));
            }
            ServerRows = list; ServerSales = sales; ServerAt = DateTime.Now;
            // Сервер берген нөмір жергілікті базаға да жазылады (чекті қайта басқанда сол нөмір шығады)
            using (var c = Db.Open())
                foreach (var r in sales.Where(r => r.Number > 0))
                {
                    Db.Exec(c, "UPDATE sale SET number = $n WHERE uuid = $u AND number != $n AND synced = 1", ("$n", r.Number), ("$u", r.Uuid));
                    if (RCode.Ok(r.RCode)) Db.Exec(c, "UPDATE sale SET rcode = $r WHERE uuid = $u AND ifnull(rcode, '') != $r AND synced = 1", ("$r", r.RCode), ("$u", r.Uuid));
                }
            // Бүгінгі ең үлкен нөмір: жаңа чек нөмірі сервермен жалғассын
            var day = Db.Local.AddHours(-6).Date.AddHours(6).ToString("yyyy-MM-dd HH:mm:ss");
            var max = list.Where(r => string.CompareOrdinal(r.Dt, day) >= 0).Select(r => r.Number).DefaultIfEmpty(0).Max();
            Db.Set("srv_num_day", day.Substring(0, 10)); Db.Set("srv_num_max", max.ToString());
            return true;
        }
        catch { return false; }
    }

    // Жергілікті + сервер: бір заказ екі жерде болса, жергіліктісі (серверге кеткен нөмірімен) қалады
    public static List<Row> Merged(string? q)
    {
        var local = List(q, false);
        var have = new HashSet<string>(local.Select(r => r.Uuid));
        q = q?.Trim();
        var day = Db.Local.AddHours(-6).Date.AddHours(6).ToString("yyyy-MM-dd HH:mm:ss");
        var srv = ServerRows.Where(r => !have.Contains(r.Uuid) && (string.IsNullOrEmpty(q)
            ? string.CompareOrdinal(r.Dt, day) >= 0
            : q!.All(char.IsDigit) && q.Length <= 5 ? r.Number.ToString() == q : (r.Phone ?? "").Contains(new string(q.Where(char.IsDigit).ToArray()))));
        return local.Concat(srv).OrderByDescending(r => r.Dt).ToList();
    }

    public static OrderView? Get(string uuid)
    {
        using var c = Db.Open();
        var o = Db.Query(c, $"""
            SELECT s.uuid, s.number, s.dt, s.total, s.discount, s.pay_cash - s.change_sum, s.pay_qr, s.pay_card, s.debt_sum, {DebtRest}, {RetSum}, s.client_phone, s.client_name, ifnull(s.user_id, 0), s.rcode, s.pay_bank
            FROM sale s WHERE s.uuid = $u
            """, r => new OrderView
        {
            Uuid = r.Str(0)!, Number = r.Long(1), Dt = r.Str(2)!, Total = r.Long(3), Discount = r.Long(4), Cash = r.Long(5), Qr = r.Long(6), Card = r.Long(7),
            Debt = r.Long(8), DebtRest = r.Long(9), ReturnedSum = r.Long(10), Phone = r.Str(11), ClientName = r.Str(12), UserId = r.Long(13), RCode = r.Str(14), Bank = r.Long(15),
        }, ("$u", uuid)).FirstOrDefault();
        if (o == null) return null;
        o.Lines = Db.Query(c, """
            SELECT i.uuid, i.product_id, i.name, CASE WHEN i.weight IS NULL THEN i.qty ELSE 1 END, i.weight, i.price, i.sum,
                   (SELECT ifnull(sum(ri.qty), 0) FROM sale_return_item ri JOIN sale_return r ON r.uuid = ri.return_uuid WHERE ri.item_uuid = i.uuid),
                   ifnull(i.unit, (SELECT unit_name FROM product WHERE id = i.product_id))
            FROM sale_item i WHERE i.sale_uuid = $u ORDER BY i.id
            """, r => new OrderLine
        {
            ItemUuid = r.Str(0), ProductId = r.Long(1), Name = r.Str(2) ?? "", Qty = r.Dbl(3), Weight = r.IsDBNull(4) ? null : r.GetDouble(4),
            Price = r.Long(5), Sum = r.Long(6), Returned = r.Dbl(7), UnitName = r.Str(8),
        }, ("$u", uuid));
        o.Returns = LocalReturns(c, uuid, false);
        return o;
    }

    // Серверден табылған заказ (order.php): веб-кассада не басқа күні сатылған
    public static OrderView FromServer(System.Text.Json.Nodes.JsonNode j)
    {
        var o = j["order"]!;
        long L(System.Text.Json.Nodes.JsonNode? n) => Money.Parse(n?.ToString());
        var v = new OrderView
        {
            Remote = true, Uuid = j["uuid"]!.ToString(), Number = L(o["number"]),
            Dt = DateTime.TryParse(o["ins_dt"]?.ToString(), out var sdt) ? (sdt + ServerShift).ToString("yyyy-MM-dd HH:mm:ss") : "", Total = L(o["total"]),
            Cash = L(o["pay_cash"]), Qr = L(o["pay_qr"]), Card = L(o["pay_transfer"]), Bank = L(o["pay_bank"]), Debt = L(o["debt_sum"]), DebtRest = L(j["debt_rest"]),
            Phone = o["phone"]?.ToString(), UserId = L(o["user_id"]), RCode = o["rcode"]?.ToString(),
        };
        foreach (var p in j["products"]?.AsArray() ?? [])
        {
            double q = double.TryParse(p!["quantity"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : 1;
            double? w = double.TryParse(p["weight"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) && y > 0 ? y : null;
            double ret = double.TryParse(p["returned"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z) ? z : 0;
            long unit = L(p["unit"]) is > 0 and var u ? u : L(p["price"]);
            v.Lines.Add(new OrderLine { ItemUuid = p["uuid"]?.ToString(), ProductId = L(p["product_id"]), Name = p["name"]?.ToString() ?? "", Qty = q, Weight = w, Price = L(p["price"]), Sum = (long)Math.Round(unit * q), Returned = ret });
        }
        v.ReturnedSum = (j["returns"]?.AsArray() ?? []).Sum(r => L(r!["total"]));
        var names = v.Lines.GroupBy(l => l.ItemUuid ?? "").ToDictionary(g => g.Key, g => g.First().Name);
        foreach (var r in j["returns"]?.AsArray() ?? [])
        {
            var items = string.Join(", ", (r!["items"]?.AsArray() ?? []).Select(i => (names.TryGetValue(i!["order_product_uuid"]?.ToString() ?? "", out var nm) ? nm : Lng.T("Тауар")) + " × " + i["qty"]));
            var rdt = DateTime.TryParse(r["ins_dt"]?.ToString(), out var rd) ? (rd + ServerShift).ToString("yyyy-MM-dd HH:mm:ss") : "";
            v.Returns.Add(new OrderView.Ret(L(r["number"]), rdt, L(r["total"]), items, false));
        }
        // Серверге әлі жетпеген жергілікті қайтарулар
        using var c = Db.Open();
        v.Returns.AddRange(LocalReturns(c, v.Uuid, true));
        v.ReturnedSum += v.Returns.Where(r => r.Queued).Sum(r => r.Total);
        foreach (var l in v.Lines)
            l.Returned += Convert.ToDouble(Db.Scalar(c, "SELECT ifnull(sum(ri.qty), 0) FROM sale_return_item ri JOIN sale_return r ON r.uuid = ri.return_uuid WHERE ri.item_uuid = $i AND r.synced = 0", ("$i", l.ItemUuid)) ?? 0);
        return v;
    }

    // Қайтару құжаттары (жолдарымен); onlyQueued — серверге әлі кетпегендері
    static List<OrderView.Ret> LocalReturns(SqliteConnection c, string saleUuid, bool onlyQueued) =>
        Db.Query(c, $"""
            SELECT ifnull(r.number, 0), r.dt, r.total, (SELECT group_concat(name || ' × ' || printf('%g', qty), ', ') FROM sale_return_item WHERE return_uuid = r.uuid), r.synced
            FROM sale_return r WHERE r.sale_uuid = $s {(onlyQueued ? "AND r.synced = 0" : "")} ORDER BY r.dt
            """, r => new OrderView.Ret(r.Long(0), r.Str(1) ?? "", r.Long(2), r.Str(3) ?? "", r.Long(4) == 0), ("$s", saleUuid));

    // Бас тарту / қайтару: жолдар мен саны. Қарыз бөлігі алдымен жабылады, қалғаны ақшамен қайтарылады.
    public static (long total, long money) Return(OrderView o, List<(OrderLine line, double qty)> items, string reason, Staff who, string? shiftUuid)
    {
        long total = items.Sum(x => (long)Math.Round(x.line.Unit * x.qty));
        long debtOff = Math.Min(total, o.DebtRest), money = total - debtOff;
        var method = debtOff > 0 ? "debt" : o.MoneyMethod;
        long cash = money > 0 && o.MoneyMethod == "cash" ? money : 0;
        using var c = Db.Open();
        using var tx = c.BeginTransaction();
        var uuid = Guid.NewGuid().ToString();
        Db.Exec(c, "INSERT INTO sale_return (uuid, sale_uuid, dt, user_id, shift_uuid, total, pay_cash, reason, method, remote) VALUES ($u, $s, $d, $w, $sh, $t, $c, $r, $m, $rem)",
            ("$u", uuid), ("$s", o.Uuid), ("$d", Db.Now()), ("$w", who.UserId), ("$sh", shiftUuid), ("$t", total), ("$c", cash), ("$r", reason), ("$m", method), ("$rem", o.Remote ? 1 : 0));
        foreach (var (l, q) in items)
            Db.Exec(c, "INSERT INTO sale_return_item (return_uuid, item_uuid, product_id, name, qty, price, sum) VALUES ($r, $i, $p, $n, $q, $pr, $s)",
                ("$r", uuid), ("$i", l.ItemUuid), ("$p", l.ProductId), ("$n", l.Name), ("$q", q), ("$pr", l.Unit), ("$s", (long)Math.Round(l.Unit * q)));
        if (cash > 0 && shiftUuid != null) Db.Exec(c, "UPDATE shift SET cash_ret = cash_ret + $a, synced = 0 WHERE uuid = $s", ("$a", cash), ("$s", shiftUuid));
        tx.Commit();
        return (total, money);
    }

    // ---------- Қарыздар ----------
    public static void PayDebt(string? saleUuid, string? phone, string? name, long amount, string method, Staff who, string? shiftUuid)
    {
        using var c = Db.Open();
        using var tx = c.BeginTransaction();
        Db.Exec(c, "INSERT INTO debt_pay (uuid, sale_uuid, client_phone, client_name, amount, method, user_id, shift_uuid, dt) VALUES ($u, $s, $p, $n, $a, $m, $w, $sh, $d)",
            ("$u", Guid.NewGuid().ToString()), ("$s", saleUuid), ("$p", phone), ("$n", name), ("$a", amount), ("$m", method), ("$w", who.UserId), ("$sh", shiftUuid), ("$d", Db.Now()));
        tx.Commit();
    }

    public record DebtClient(string Phone, string Name, long Rest, int Orders);

    // Сервердегі қарыздар (debts.php, компания бойынша). null — әлі алынбаған не желі жоқ
    static List<(DebtClient C, List<Row> O)>? serverDebts;
    public static bool DebtsOnline => serverDebts != null;
    static long L(JsonNode? n) => Money.Parse(n?.ToString());

    public static async Task<bool> LoadDebts()
    {
        try
        {
            var j = await Api.Call("debts.php", new { api = 3 });
            var list = new List<(DebtClient, List<Row>)>();
            foreach (var c in j["clients"] as JsonArray ?? [])
            {
                if (c == null) continue;
                var phone = c["phone"]?.ToString() ?? ""; var name = c["name"]?.ToString() ?? "";
                var rows = new List<Row>();
                foreach (var o in c["orders"] as JsonArray ?? [])
                {
                    if (o == null) continue;
                    var dt = DateTime.TryParse(o["ins_dt"]?.ToString(), out var d) ? (d + ServerShift).ToString("yyyy-MM-dd HH:mm:ss") : "0000-00-00 00:00:00";
                    rows.Add(new Row(o["uuid"]?.ToString() ?? "", L(o["number"]), dt, L(o["total"]), L(o["debt_rest"]), 0, phone, name, "debt", Remote: true));
                }
                list.Add((new DebtClient(phone, name, L(c["debt"]), rows.Count), rows));
            }
            serverDebts = list;
            Db.Set("debt_cnt", list.Count.ToString());
            return true;
        }
        catch { return false; }
    }

    // Қарыздар клиент бойынша. Онлайн: сервер тізімі − әлі жіберілмеген өтеулер + әлі жіберілмеген қарыз сатулары.
    // Офлайн: тек осы кассаның сатулары
    // Қарызы бар клиент жоқ болса, мәзірде «Қарыздар» көрсетілмейді (сервердегі соңғы тізім не осы кассаның қарыз сатулары)
    public static bool HasDebts() => false; // қарыз кассадан алынды
    // Компанияда «Қарызға» қосулы ма (catalog/staff company.debt). Әдепкі — өшірулі (иесінің шешімі, 2026-12-09): тек сервер debt=1 берсе қосылады
    // Иесінің шешімі (2026-12-09): қарыз кассаның барлық жерінен алынды («Қарызға» төлемі, «Қарыздар» мәзірі, сүзгі).
    // Ескі қарыз жазбалары базада қалады, чектерде көрсетіледі.
    public static bool DebtOn => false;

    public static List<DebtClient> Debtors()
    {
        if (serverDebts == null)
        {
            using var c = Db.Open();
            return Db.Query(c, $"""
                SELECT s.client_phone, max(ifnull(s.client_name, '')), sum({DebtRest}), count(*)
                FROM sale s WHERE s.debt_sum > 0 GROUP BY s.client_phone HAVING sum({DebtRest}) > 0 ORDER BY max(s.dt) DESC
                """, r => new DebtClient(r.Str(0) ?? "", r.Str(1) ?? "", r.Long(2), (int)r.Long(3)));
        }
        var phones = serverDebts.Select(x => x.C.Phone).Union(LocalQueued().Select(r => r.Phone ?? "")).Distinct();
        var res = new List<DebtClient>();
        foreach (var ph in phones)
        {
            var o = DebtOrders(ph);
            var name = serverDebts.FirstOrDefault(x => x.C.Phone == ph).C?.Name ?? o.FirstOrDefault(r => r.Name != "")?.Name ?? "";
            long rest = o.Sum(r => r.Debt);
            if (rest > 0) res.Add(new DebtClient(ph, name, rest, o.Count));
        }
        return res.OrderBy(d => d.Name == "" ? "я" + d.Phone : d.Name).ToList();
    }

    // Клиенттің ашық қарыз чектері (ескіден жаңаға)
    public static List<Row> DebtOrders(string phone)
    {
        if (serverDebts == null) return List(phone, true).OrderBy(r => r.Dt).ToList();
        using var c = Db.Open();
        var paid = Db.Query(c, "SELECT ifnull(sale_uuid, ''), sum(amount) FROM debt_pay WHERE synced = 0 AND client_phone = $p GROUP BY sale_uuid",
            r => (U: r.Str(0) ?? "", A: r.Long(1)), ("$p", phone)).ToDictionary(x => x.U, x => x.A);
        var rows = (serverDebts.FirstOrDefault(x => x.C.Phone == phone).O ?? [])
            .Select(r => r with { Debt = Math.Max(0, r.Debt - (paid.TryGetValue(r.Uuid, out var a) ? a : 0)) })
            .Concat(LocalQueued().Where(r => r.Phone == phone)).OrderBy(r => r.Dt).ToList();
        // Чекке байланбаған (тек телефонмен) өтеу ескі чектен бастап шегеріледі
        long free = paid.TryGetValue("", out var f) ? f : 0;
        for (int i = 0; i < rows.Count && free > 0; i++)
        {
            var part = Math.Min(free, rows[i].Debt);
            rows[i] = rows[i] with { Debt = rows[i].Debt - part }; free -= part;
        }
        return rows.Where(r => r.Debt > 0).ToList();
    }

    // Серверге әлі жетпеген қарыз сатулары (сервер тізімінде жоқ)
    static List<Row> LocalQueued()
    {
        using var c = Db.Open();
        return Db.Query(c, $"""
            SELECT s.uuid, s.number, s.dt, s.total, {DebtRest}, ifnull(s.client_phone, ''), ifnull(s.client_name, '')
            FROM sale s WHERE s.debt_sum > 0 AND s.synced = 0
            """, r => new Row(r.Str(0)!, r.Long(1), r.Str(2)!, r.Long(3), r.Long(4), 0, r.Str(5), r.Str(6), "debt", Queued: true));
    }
}
