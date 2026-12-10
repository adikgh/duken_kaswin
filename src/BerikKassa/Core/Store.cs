using BerikKassa.Data;
using Microsoft.Data.Sqlite;

namespace BerikKassa.Core;

// Жергілікті базамен жұмыс: тауар іздеу, сату, ауысым.
public static class Store
{
    // Қалдық = сервердегі қалдық − серверге әлі жетпеген жергілікті сатулар
    // Баға: көтерме точкада opt_price (бос болса бөлшек)
    // Режим 1 (әр точкаға бөлек баға): точканың бағасы, жоқ болса тауардың негізгі бағасы
    static string PriceExpr => Db.Get("price_mode") == "1"
        ? $"ifnull((SELECT bp.price FROM branch_price bp WHERE bp.product_id = p.id AND bp.branch_id = {Points.Current?.Id ?? (long.TryParse(Db.Get("branch_id"), out var b) ? b : 0)}), p.price)"
        : Points.PriceType == 1 ? "ifnull(p.opt_price, p.price)" : "p.price";
    static string ProductCols => "p.id, p.catalog_id, p.name, " + PriceExpr + ", p.unit, p.article, p.change_price, " +
        "ifnull(s.qty, 0) - ifnull((SELECT sum(i.qty) FROM sale_item i JOIN sale x ON x.uuid = i.sale_uuid WHERE x.synced = 0 AND i.product_id = p.id), 0), " +
        "(SELECT color FROM catalog WHERE id = p.catalog_id), p.unit_name, p.frac";
    static Product Map(SqliteDataReader r) => new()
    {
        Id = r.Long(0), CatalogId = r.Long(1), Name = r.Str(2) ?? "", Price = r.Long(3), Unit = r.Str(4),
        Article = r.Str(5), ChangePrice = r.Long(6) == 1, Stock = r.Dbl(7), Color = r.Str(8), UnitName = r.Str(9), FracRaw = r.IsDBNull(10) ? null : r.Long(10) == 1,
    };

    public static List<(long Id, string Name, string? Color)> Catalogs()
    {
        using var c = Db.Open();
        return Db.Query(c, "SELECT id, name, color FROM catalog WHERE id IN (SELECT DISTINCT catalog_id FROM product WHERE arh = 0) ORDER BY number, name",
            r => (r.Long(0), r.Str(1) ?? "", r.Str(2)));
    }

    // Бүгінгі сатылымдар (тапсырыстар) не қарызға сатылғандар: тізім мен чекті қайта басу үшін
    public record SaleRow(string Uuid, string Title);
    public static List<SaleRow> Sales(bool debtOnly)
    {
        using var c = Db.Open();
        var day = Db.Local.AddHours(-6).ToString("yyyy-MM-dd");
        var sql = debtOnly
            ? "SELECT uuid, number, dt, total, debt_sum, client_phone, client_name FROM sale WHERE debt_sum > 0 ORDER BY dt DESC LIMIT 200"
            : "SELECT uuid, number, dt, total, debt_sum, client_phone, client_name FROM sale WHERE dt >= $d ORDER BY dt DESC LIMIT 300";
        return Db.Query(c, sql, r =>
        {
            var t = $"№ {r.Long(1)}   {r.Str(2)?.Substring(debtOnly ? 5 : 11, debtOnly ? 11 : 5)}   {Money.Fmt(r.Long(3))}";
            if (r.Long(4) > 0) t += Lng.F("   қарыз {0}  {1} {2}", Money.Fmt(r.Long(4)), r.Str(6), r.Str(5));
            return new SaleRow(r.Str(0)!, t.TrimEnd());
        }, ("$d", day + " 06:00:00"));
    }

    public static List<Product> Products(long catalogId = 0, string? q = null, int limit = 200)
    {
        using var c = Db.Open();
        var where = "p.arh = 0 AND p.sale = 1";
        if (catalogId > 0) where += " AND p.catalog_id = $cat";
        if (!string.IsNullOrWhiteSpace(q)) where += " AND (p.name LIKE $q OR p.name_ru LIKE $q OR p.article = $a OR p.id IN (SELECT product_id FROM barcode WHERE barcode LIKE $q))";
        return Db.Query(c, $"SELECT {ProductCols} FROM product p LEFT JOIN stock s ON s.product_id = p.id WHERE {where} ORDER BY p.number, p.name LIMIT {limit}",
            Map, ("$cat", catalogId), ("$q", "%" + q?.Trim() + "%"), ("$a", q?.Trim()));
    }

    public static Product? ProductById(long id)
    {
        using var c = Db.Open();
        return Db.Query(c, $"SELECT {ProductCols} FROM product p LEFT JOIN stock s ON s.product_id = p.id WHERE p.id = $id", Map, ("$id", id)).FirstOrDefault();
    }

    // Штрихкод: алдымен дәл сәйкестік, кейін таразы жапсырмасы (EAN-13: префикс + PLU + салмақ граммен не сома теңгемен + бақылау саны).
    // Ереже серверден келеді (setting weight_barcode); веб-кассадағы bc::parse_weight-пен бірдей
    public static (Product? p, double qty) ByBarcode(string code)
    {
        code = code.Trim();
        using var c = Db.Open();
        var p = Db.Query(c, $"SELECT {ProductCols} FROM barcode b JOIN product p ON p.id = b.product_id LEFT JOIN stock s ON s.product_id = p.id WHERE b.barcode = $b AND p.arh = 0",
            Map, ("$b", code)).FirstOrDefault();
        if (p != null) return (p, 1);
        if (code.Length != 13 || !code.All(char.IsDigit) || !Ean13Ok(code)) return (null, 0);
        var cfg = (Db.Get("weight_barcode") ?? "").Split('|');
        if (cfg.Length == 5)
        {
            if (cfg[0] != "1") return (null, 0);
            int pl = int.Parse(cfg[2]), vl = int.Parse(cfg[4]);
            foreach (var pre in cfg[1].Split(',').Where(x => x != ""))
            {
                if (!code.StartsWith(pre) || pre.Length + pl + vl > 12) continue;
                long plu = long.Parse(code.Substring(pre.Length, pl)), v = long.Parse(code.Substring(pre.Length + pl, vl));
                if (plu <= 0 || v <= 0) return (null, 0);
                p = Db.Query(c, $"SELECT {ProductCols} FROM product p LEFT JOIN stock s ON s.product_id = p.id WHERE p.arh = 0 AND p.plu = $a LIMIT 1", Map, ("$a", plu)).FirstOrDefault();
                if (p == null) return (null, 0);
                return (p, cfg[3] == "price" ? (p.Price > 0 ? Math.Round((double)v / p.Price, 3) : 0) : v / 1000.0);
            }
            return (null, 0);
        }
        // Ескі сервер (ереже жоқ): 2X PPPPP WWWWW C, PLU = артикул не тауар id-і
        if (code[0] == '2')
        {
            p = Db.Query(c, $"SELECT {ProductCols} FROM product p LEFT JOIN stock s ON s.product_id = p.id WHERE p.arh = 0 AND p.unit IN ('kg', 'кг', 'Кг', 'KG') AND (p.article = $a OR p.id = $a) LIMIT 1",
                Map, ("$a", code.Substring(2, 5).TrimStart('0'))).FirstOrDefault();
            if (p != null) return (p, int.Parse(code.Substring(7, 5)) / 1000.0);
        }
        return (null, 0);
    }

    static bool Ean13Ok(string d)
    {
        var s = 0;
        for (var i = 0; i < 12; i++) s += (d[i] - '0') * (i % 2 == 1 ? 3 : 1);
        return (10 - s % 10) % 10 == d[12] - '0';
    }

    // Кіру экранындағы қызметкерлер (веб сияқты: менеджер мен кассир; олар жоқ болса — бәрі)
    public static List<(Staff S, string Role, long Pos)> CashStaff()
    {
        using var c = Db.Open();
        var all = Db.Query(c, "SELECT id, user_id, name, ifnull(position_id, 0) FROM staff WHERE archive = 0 ORDER BY name",
            r => (new Staff { Id = r.Long(0), UserId = r.Long(1), Name = r.Str(2) ?? "" }, r.Long(3) switch { 4 => Lng.T("Менеджер"), 5 => Lng.T("Кассир"), _ => Lng.T("Қызметкер") }, r.Long(3)));
        var cash = all.Where(x => x.Item3 is 4 or 5).ToList();
        return cash.Count > 0 ? cash : all;
    }

    public static Staff? StaffByPin(long id, string pin)
    {
        var h = Sync.SyncService.PinHash(pin);
        using var c = Db.Open();
        return Db.Query(c, "SELECT id, user_id, name FROM staff WHERE id = $id AND pin = $h AND archive = 0", r => new Staff { Id = r.Long(0), UserId = r.Long(1), Name = r.Str(2) ?? "" }, ("$id", id), ("$h", h)).FirstOrDefault();
    }

    // Рұқсат (staff.perm, сервердің roles.php-інен): discount, price, delete, return, cash_out, z_report
    public static bool Can(Staff s, string flag)
    {
        using var c = Db.Open();
        var json = Db.Scalar(c, "SELECT perm FROM staff WHERE id = $id", ("$id", s.Id))?.ToString();
        if (string.IsNullOrEmpty(json)) return false;
        try { return System.Text.Json.Nodes.JsonNode.Parse(json!)?[flag]?.ToString() == "1"; } catch { return false; }
    }

    public static Staff? StaffByPin(string pin)
    {
        var h = Sync.SyncService.PinHash(pin);
        using var c = Db.Open();
        return Db.Query(c, "SELECT id, user_id, name FROM staff WHERE pin = $h AND archive = 0", r => new Staff { Id = r.Long(0), UserId = r.Long(1), Name = r.Str(2) ?? "" }, ("$h", h)).FirstOrDefault();
    }

    // ---------- Сату ----------
    public static (string uuid, long number) SaveSale(Cart cart, Payment pay, Staff who, string shiftUuid)
    {
        using var c = Db.Open();
        using var tx = c.BeginTransaction();
        var uuid = Guid.NewGuid().ToString();
        var dt = Db.Now();
        // Нөмір: күн сайын 06:00-ден бастап 1-ден (веб касса ережесі)
        var dayStart = Db.Local.AddHours(-6).Date.AddHours(6).ToString("yyyy-MM-dd HH:mm:ss");
        var br = Points.Current?.Id;
        var number = Convert.ToInt64(Db.Scalar(c, "SELECT ifnull(max(number), 0) + 1 FROM sale WHERE dt >= $d AND ifnull(branch_id, 0) = $b", ("$d", dayStart), ("$b", br ?? 0)));
        // Сервердегі бүгінгі нөмірден кем болмасын (веб-касса мен басқа кассалар да сатады)
        if (Db.Get("srv_num_day") == dayStart.Substring(0, 10) && long.TryParse(Db.Get("srv_num_max"), out var srvMax)) number = Math.Max(number, srvMax + 1);
        Db.Exec(c, """
            INSERT INTO sale (uuid, number, dt, user_id, shift_uuid, total, discount, pay_cash, pay_qr, pay_card, debt_sum, change_sum, client_phone, client_name, rcode, branch_id, pay_bank)
            VALUES ($u, $n, $dt, $who, $sh, $t, $disc, $cash, $qr, $card, $debt, $chg, $ph, $cn, $rc, $br, $bank)
            """, ("$br", br), ("$bank", pay.Bank),
            ("$rc", RCode.Next(c, Db.Local)), ("$u", uuid), ("$n", number), ("$dt", dt), ("$who", who.UserId), ("$sh", shiftUuid), ("$t", cart.Total), ("$disc", cart.Discount),
            ("$cash", pay.Cash), ("$qr", pay.Qr), ("$card", pay.Card), ("$debt", pay.Debt), ("$chg", pay.Change),
            ("$ph", pay.ClientPhone), ("$cn", pay.ClientName));
        foreach (var l in cart.Lines)
        {
            Db.Exec(c, "INSERT INTO sale_item (sale_uuid, uuid, product_id, name, qty, price, weight, sum, unit) VALUES ($u, $iu, $p, $n, $q, $pr, $w, $s, $un)",
                ("$u", uuid), ("$iu", Guid.NewGuid().ToString()), ("$p", l.ProductId), ("$n", l.Name), ("$q", l.Qty), ("$pr", l.Price), ("$w", l.IsKg ? l.Qty : null), ("$s", l.Sum), ("$un", l.IsKg ? l.Unit : null));
        }
        Db.Exec(c, "UPDATE shift SET synced = 0 WHERE uuid = $s", ("$s", shiftUuid)); // ауысым жиынтығы серверде жаңарсын
        tx.Commit();
        return (uuid, number);
    }

    // ---------- Ауысым ----------
    public record ShiftInfo(string Uuid, string Opened, long OpeningCash, long CashIn, long CashOut, long CashRet, long ZNumber);

    public static ShiftInfo? OpenShift()
    {
        using var c = Db.Open();
        return Db.Query(c, "SELECT uuid, opened, opening_cash, cash_in, cash_out, cash_ret, ifnull(z_number, 0) FROM shift WHERE closed IS NULL AND ifnull(branch_id, $b) = $b ORDER BY opened DESC LIMIT 1",
            r => new ShiftInfo(r.GetString(0), r.GetString(1), r.Long(2), r.Long(3), r.Long(4), r.Long(5), r.Long(6)), ("$b", Points.Current?.Id ?? 0)).FirstOrDefault();
    }

    public static string StartShift(Staff who, long openingCash)
    {
        using var c = Db.Open();
        var uuid = Guid.NewGuid().ToString();
        Db.Exec(c, "INSERT INTO shift (uuid, user_id, opened, opening_cash, branch_id) VALUES ($u, $w, $d, $o, $b)", ("$u", uuid), ("$w", who.UserId), ("$d", Db.Now()), ("$o", openingCash), ("$b", Points.Current?.Id));
        return uuid;
    }

    public static void CashMove(string shiftUuid, Staff who, bool income, long amount, string note)
    {
        using var c = Db.Open();
        using var tx = c.BeginTransaction();
        Db.Exec(c, "INSERT INTO shift_cash (uuid, shift_uuid, kind, amount, note, user_id, dt) VALUES ($id, $s, $k, $a, $n, $w, $d)",
            ("$id", Guid.NewGuid().ToString()), ("$s", shiftUuid), ("$k", income ? "in" : "out"), ("$a", amount), ("$n", note), ("$w", who.UserId), ("$d", Db.Now()));
        Db.Exec(c, income ? "UPDATE shift SET cash_in = cash_in + $a, synced = 0 WHERE uuid = $s" : "UPDATE shift SET cash_out = cash_out + $a, synced = 0 WHERE uuid = $s",
            ("$a", amount), ("$s", shiftUuid));
        tx.Commit();
    }

    public record Report(long Orders, long Total, long Cash, long Qr, long Card, long Debt, long Discount, long OpeningCash, long CashIn, long CashOut, long CashRet)
    {
        public long Bank { get; init; }
        public long Returns { get; init; }
        public long ReturnsCnt { get; init; }
        public long DebtPaid { get; init; }
        public long DebtPaidCash { get; init; }
        // веб shift/calc.php ережесі: ашылу + қолма-қол сату − қолма-қол қайтару + енгізу − алу (+ қолма-қол қарыз өтеу)
        public long ExpectedCash => OpeningCash + Cash - CashRet + CashIn - CashOut + DebtPaidCash;
    }

    public static Report ShiftReport(string shiftUuid)
    {
        using var c = Db.Open();
        var s = Db.Query(c, "SELECT opening_cash, cash_in, cash_out, cash_ret FROM shift WHERE uuid = $u", r => (r.Long(0), r.Long(1), r.Long(2), r.Long(3)), ("$u", shiftUuid)).First();
        return Db.Query(c, """
            SELECT count(*), ifnull(sum(total),0), ifnull(sum(pay_cash - change_sum),0), ifnull(sum(pay_qr),0), ifnull(sum(pay_card),0), ifnull(sum(debt_sum),0), ifnull(sum(discount),0)
            FROM sale WHERE shift_uuid = $u AND status = 1
            """, r => new Report(r.Long(0), r.Long(1), r.Long(2), r.Long(3), r.Long(4), r.Long(5), r.Long(6), s.Item1, s.Item2, s.Item3, s.Item4)
            {
                Bank = Convert.ToInt64(Db.Scalar(c, "SELECT ifnull(sum(pay_bank), 0) FROM sale WHERE shift_uuid = $u AND status = 1", ("$u", shiftUuid))),
                Returns = Convert.ToInt64(Db.Scalar(c, "SELECT ifnull(sum(total), 0) FROM sale_return WHERE shift_uuid = $u", ("$u", shiftUuid))),
                ReturnsCnt = Convert.ToInt64(Db.Scalar(c, "SELECT count(*) FROM sale_return WHERE shift_uuid = $u", ("$u", shiftUuid))),
                DebtPaid = Convert.ToInt64(Db.Scalar(c, "SELECT ifnull(sum(amount), 0) FROM debt_pay WHERE shift_uuid = $u", ("$u", shiftUuid))),
                DebtPaidCash = Convert.ToInt64(Db.Scalar(c, "SELECT ifnull(sum(amount), 0) FROM debt_pay WHERE shift_uuid = $u AND method = 'cash'", ("$u", shiftUuid))),
            }, ("$u", shiftUuid)).First();
    }

    public static long CloseShift(string shiftUuid, long counted)
    {
        var rep = ShiftReport(shiftUuid);
        using var c = Db.Open();
        var z = Convert.ToInt64(Db.Scalar(c, "SELECT ifnull(max(z_number), 0) + 1 FROM shift"));
        Db.Exec(c, "UPDATE shift SET closed = $d, expected_cash = $e, counted_cash = $k, z_number = $z, synced = 0 WHERE uuid = $u",
            ("$d", Db.Now()), ("$e", rep.ExpectedCash), ("$k", counted), ("$z", z), ("$u", shiftUuid));
        return z;
    }

    // ---------- Кейінге қалдырылған чектер ----------
    public static void Park(Cart cart, string name, Staff who)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(cart.Lines.Select(l => new ParkLine(l.ProductId, l.Name, l.IsKg, l.Price, l.Qty, l.Unit)).ToList());
        using var c = Db.Open();
        Db.Exec(c, "INSERT INTO parked (name, dt, user_id, json) VALUES ($n, $d, $u, $j)", ("$n", name), ("$d", Db.Now()), ("$u", who.UserId), ("$j", json));
    }
    public record ParkLine(long ProductId, string Name, bool IsKg, long Price, double Qty, string? Unit = null);
    public record Parked(long Id, string Name, string Dt, List<ParkLine> Lines)
    {
        public long Total => Lines.Sum(l => (long)Math.Round(l.Price * l.Qty));
        public string Title => $"{Name}  ·  {Dt.Substring(11, 5)}  ·  {Money.Fmt(Total)}";
    }
    public static List<Parked> ParkedList()
    {
        using var c = Db.Open();
        return Db.Query(c, "SELECT id, ifnull(name, ''), dt, json FROM parked ORDER BY id",
            r => new Parked(r.Long(0), r.GetString(1), r.GetString(2), System.Text.Json.JsonSerializer.Deserialize<List<ParkLine>>(r.GetString(3)) ?? []));
    }
    public static void Unpark(long id)
    {
        using var c = Db.Open();
        Db.Exec(c, "DELETE FROM parked WHERE id = $i", ("$i", id));
    }
}
