using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BerikKassa.Data;
using Microsoft.Data.Sqlite;

namespace BerikKassa.Sync;

// Фондағы синхрон: минут сайын жиналған сатулар мен ауысымдарды жібереді, 10 минут сайын анықтамаларды жаңартады.
// Интернет жоқ болса, ештеңе жоғалмайды: synced = 0 жазбалар келесі жолы кетеді.
public static class SyncService
{
    public static event Action? Changed;          // күй өзгерді (онлайн/офлайн, кезек)
    public static bool Online { get; private set; }
    public static int Pending { get; private set; }
    public static DateTime? LastSync { get; private set; }
    public static string? LastError { get; private set; }

    static readonly SemaphoreSlim gate = new(1, 1);
    static Timer? timer;
    static DateTime lastPull = DateTime.MinValue;

    public static void Start()
    {
        timer = new Timer(_ => _ = Tick(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
    }

    // Әрқашан фондық ағында: экран (UI) синхронды күтіп қатып қалмайды
    public static Task Now() => Task.Run(() => Tick(force: true));

    // Дүкенді ауыстырғанда синхронды тоқтатамыз: ескі сатылым жаңа токенмен кетпесін
    public static bool Paused { get; set; }
    public static async Task Pause() { Paused = true; await gate.WaitAsync(); gate.Release(); }

    static async Task Tick(bool force = false)
    {
        if (Paused || !await gate.WaitAsync(0)) return;
        try
        {
            CountPending();
            Online = await Api.Ping();
            if (!Online) { Changed?.Invoke(); return; }
            await Push();
            if (Db.Get("stock_since") != "") await PullStock(false); // қалдық жиі жаңарсын (жеңіл)
            if (force || DateTime.Now - lastPull > TimeSpan.FromMinutes(10)) { await Pull(); lastPull = DateTime.Now; }
            LastSync = DateTime.Now; LastError = null;
        }
        catch (ApiError e) { LastError = e.Human; Db.Reload(); }
        catch (Exception e) { LastError = e.Message; try { Db.Reload(); } catch { } }
        finally { CountPending(); gate.Release(); Changed?.Invoke(); }
    }

    static void CountPending()
    {
        using var c = Db.Open();
        Pending = Convert.ToInt32(Db.Scalar(c, "SELECT (SELECT count(*) FROM sale WHERE synced = 0) + (SELECT count(*) FROM shift_cash WHERE synced = 0) + (SELECT count(*) FROM sale_return WHERE synced = 0) + (SELECT count(*) FROM debt_pay WHERE synced = 0)"));
    }

    // ---------- Серверден (API 3): каталог (since бойынша), кассирлер, қалдық ----------
    public static async Task Pull()
    {
        await PullCatalog();
        await PullStaff();
        // Қалдық: since бойынша, бірақ күніне бір рет толық (stk::rebuild since-те көрінбейді)
        var full = Db.Get("stock_full_day") != DateTime.Now.ToString("yyyy-MM-dd");
        await PullStock(full);
        if (full) Db.Set("stock_full_day", DateTime.Now.ToString("yyyy-MM-dd"));
        await Core.Orders.LoadServer(); // сервердегі бүгінгі нөмір мен заказдар
    }

    // Программа ашылғанда және «Синхрондау қазір» басылғанда каталог толық тартылады (түстер, атаулар т.б.)
    static bool catalogFresh;
    public static void ForceFullCatalog() => catalogFresh = false;

    static async Task PullCatalog()
    {
        // Күніне бір рет толық каталог: қолмен түзетулер мен уақыт ауытқуын жабады
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        var since = catalogFresh && Db.Get("catalog_full_day") == day ? Db.Get("catalog_since") : "";
        if (Db.Get("opt_full") != "1") since = ""; // opt_price ескі базаға келуі үшін бір рет толық
        var j = await Api.Call("catalog.php", new JsonObject { ["since"] = since == "" ? null : since });
        using var c = Db.Open();
        using var tx = c.BeginTransaction();
        if (since == "") { Db.Exec(c, "DELETE FROM catalog"); Db.Exec(c, "DELETE FROM product"); }

        foreach (var r in Arr(j, "catalogs"))
        {
            if (Int(r, "arh") == 1) { Db.Exec(c, "DELETE FROM catalog WHERE id = $id", ("$id", Int(r, "id"))); continue; }
            Db.Exec(c, "INSERT OR REPLACE INTO catalog (id, parent_id, name, number, color) VALUES ($id, $p, $n, $num, $col)",
                ("$id", Int(r, "id")), ("$p", Int(r, "parent_id")), ("$n", Str(r, "name_kz") ?? Str(r, "name") ?? ""),
                ("$num", Int(r, "number")), ("$col", Str(r, "color")));
        }

        var ids = new List<long>();
        foreach (var r in Arr(j, "products"))
        {
            ids.Add(Int(r, "id"));
            SaveProduct(c, r);
        }

        // Штрихкод: толық болса бәрін ауыстырамыз, әйтпесе тек өзгерген тауарлардікін
        if (j["barcodes_full"]?.GetValue<bool>() == true) Db.Exec(c, "DELETE FROM barcode");
        else foreach (var id in ids) Db.Exec(c, "DELETE FROM barcode WHERE product_id = $p", ("$p", id));
        foreach (var r in Arr(j, "barcodes"))
            Db.Exec(c, "INSERT OR REPLACE INTO barcode (barcode, product_id) VALUES ($b, $p)", ("$b", Str(r, "barcode")), ("$p", Int(r, "product_id")));

        if (j["company"] is JsonObject co)
        {
            SetIn(c, "company_name", Str(co, "name"));
            CompanyPay(c, co);
            // Таразы жапсырмасының ережесі (веб-кассадағы bc::parse_weight-пен бірдей): on|префикстер|PLU ұзындығы|weight/price|мән ұзындығы
            var wb = co["weight_barcode"] as JsonObject;
            SetIn(c, "weight_barcode", wb == null ? "" : string.Join("|", wb["enabled"]?.GetValue<bool>() == true ? "1" : "0",
                string.Join(",", (wb["prefixes"] as JsonArray ?? []).Select(x => x?.ToString())), Int(wb, "plu_len"), Str(wb, "value"), Int(wb, "value_len")));
        }
        if (j["branch"] is JsonObject br)
        {
            SetIn(c, "branch_name", Str(br, "name"));
            if (Int(br, "kassa_no") is > 0 and var kk) SetIn(c, "kassa_no", kk.ToString());
            if (Db.Scalar(c, "SELECT v FROM setting WHERE k = 'paper'") == null && Int(br, "print_width") is 58 or 80) SetIn(c, "paper", Int(br, "print_width").ToString());
        }
        if (j["receipt"] is JsonNode rc) SetIn(c, "receipt_cfg", rc.ToJsonString());
        SetIn(c, "catalog_since", Str(j, "time"));
        if (j["points"] is JsonArray pts) SetIn(c, "points", pts.ToJsonString());
        // Әр точкаға бөлек баға: әр жауапта толық тізім, жергіліктіні толық ауыстырамыз
        if (j["price_mode"] != null)
        {
            SetIn(c, "price_mode", Int(j, "price_mode") == 1 ? "1" : "0");
            Db.Exec(c, "DELETE FROM branch_price");
            foreach (var r in Arr(j, "branch_prices"))
                Db.Exec(c, "INSERT OR REPLACE INTO branch_price (product_id, branch_id, price) VALUES ($p, $b, $v)", ("$p", Int(r, "product_id")), ("$b", Int(r, "branch_id")), ("$v", Int(r, "price")));
        }
        if (since == "") { SetIn(c, "catalog_full_day", day); SetIn(c, "opt_full", "1"); catalogFresh = true; }
        tx.Commit();
    }

    // Компанияның төлем түрлері мен «Қарызға» қосқышы (жоқ болса — ескі сервер: қарыз қосулы, cash/qr/transfer/mixed)
    static void CompanyPay(Microsoft.Data.Sqlite.SqliteConnection c, JsonObject co)
    {
        if (co["debt"] != null) SetIn(c, "debt_on", Int(co, "debt") == 0 ? "0" : "1");
        if (co["pay_types"] is JsonArray pt) SetIn(c, "pay_types", string.Join(",", pt.Select(x => x?.ToString())));
    }

    // Бір тауарды жергілікті базаға жазу (catalog.php не product_add.php пішімі)
    public static void SaveProduct(Microsoft.Data.Sqlite.SqliteConnection c, JsonNode r)
    {
        Db.Exec(c, """
                INSERT OR REPLACE INTO product (id, catalog_id, name, name_ru, price, cost_price, unit, article, change_price, img, number, arh, sale, unit_name, frac, plu, opt_price)
                VALUES ($id, $cat, $n, $nru, $price, $cost, $unit, $art, $cp, $img, $num, $arh, $sale, $un, $fr, $plu, $opt)
                """, ("$opt", r["opt_price"] == null ? null : Int(r, "opt_price")),
                ("$id", Int(r, "id")), ("$cat", Int(r, "catalog_id")), ("$n", Str(r, "name_kz") ?? Str(r, "name_ru") ?? ""),
                ("$nru", Str(r, "name_ru")), ("$price", Int(r, "price")), ("$cost", Dbl(r, "cost_price")),
                ("$unit", NormUnit(Str(r, "unit"))), ("$art", Str(r, "article")), ("$cp", Int(r, "change_price")), ("$img", Str(r, "img")),
                ("$num", Int(r, "number")), ("$arh", Int(r, "arh")), ("$sale", Int(r, "sale", 1)),
                ("$un", Str(r, "unit_name")), ("$fr", r["frac"] == null ? null : Int(r, "frac")), ("$plu", r["plu"] == null ? null : Int(r, "plu")));
    }

    // Сервер бірлікті "кг", "kg", "Кг" деп жібере береді: салмақты тауарды бір түрге келтіреміз
    static string? NormUnit(string? u) => u?.Trim().ToLowerInvariant() is "кг" or "kg" or "килограмм" ? "kg" : u;

    static async Task PullStaff()
    {
        var j = await Api.Call("staff.php", new JsonObject());
        using var c = Db.Open();
        using var tx = c.BeginTransaction();
        SetIn(c, "salt", Str(j, "salt"));
        if (j["points"] is JsonArray pts) SetIn(c, "points", pts.ToJsonString());
        if (j["company"] is JsonObject sco) CompanyPay(c, sco);
        Db.Exec(c, "DELETE FROM staff");
        foreach (var r in Arr(j, "staff"))
        {
            var name = ((Str(r, "name") ?? "") + " " + (Str(r, "surname") ?? "")).Trim();
            var sp = r["points"] is JsonArray spa ? string.Join(",", spa.Select(x => x?.ToString())) : null;
            Db.Exec(c, "INSERT INTO staff (id, user_id, name, pin, position_id, archive, perm, points) VALUES ($id, $u, $n, $pin, $pos, $a, $perm, $pts)", ("$pts", sp),
                ("$id", Int(r, "id")), ("$u", Int(r, "user_id")), ("$n", name == "" ? "Кассир" : name),
                ("$pin", Str(r, "pin_hash")), ("$pos", Int(r, "position_id")), ("$a", Int(r, "archive")), ("$perm", r["perm"]?.ToJsonString()));
        }
        tx.Commit();
    }

    static async Task PullStock(bool full)
    {
        // Точка (Оптом / Розница т.б.) өз складынан сатады: қалдық сол точканың склады бойынша. Точка ауысса — толық тартамыз
        var pt = Core.Points.Current?.Id.ToString() ?? "";
        if (Db.Get("stock_point") != pt) full = true;
        var since = full ? "" : Db.Get("stock_since");
        var req = new JsonObject { ["since"] = since == "" ? null : since };
        if (pt != "") req["branch_id"] = long.Parse(pt);
        var j = await Api.Call("stock.php", req);
        using var c = Db.Open();
        using var tx = c.BeginTransaction();
        if (since == "") Db.Exec(c, "DELETE FROM stock");
        foreach (var r in Arr(j, "stock"))
            Db.Exec(c, "INSERT OR REPLACE INTO stock (product_id, qty) VALUES ($p, $q)", ("$p", Int(r, "product_id")), ("$q", Dbl(r, "qty")));
        SetIn(c, "stock_since", Str(j, "time"));
        SetIn(c, "stock_point", pt);
        tx.Commit();
    }

    // ---------- Серверге (API 3): сатулар, ауысымдар, ақша қозғалысы ----------
    static async Task Push()
    {
        var orders = new JsonArray();
        var shifts = new JsonArray();
        var cash = new JsonArray();
        var rets = new JsonArray();
        var pays = new JsonArray();
        using (var c = Db.Open())
        {
            foreach (var r in Db.Query(c, "SELECT uuid, sale_uuid, shift_uuid, method, reason, user_id, dt FROM sale_return WHERE synced = 0 LIMIT 50", r => new JsonObject
            {
                ["uuid"] = r.Str(0), ["order_uuid"] = r.Str(1), ["shift_uuid"] = r.Str(2), ["method"] = r.Str(3) ?? "cash", ["reason"] = r.Str(4) ?? "",
                ["user_id"] = r.Long(5), ["ins_dt"] = r.Str(6),
            }))
            {
                var items = new JsonArray();
                foreach (var it in Db.Query(c, "SELECT item_uuid, product_id, qty, price FROM sale_return_item WHERE return_uuid = $u", q => new JsonObject
                    { ["order_product_uuid"] = q.Str(0), ["product_id"] = q.Long(1), ["qty"] = q.Dbl(2), ["price"] = q.Long(3) }, ("$u", (string?)r["uuid"])))
                    items.Add(it);
                r["items"] = items;
                rets.Add(r);
            }
            foreach (var d in Db.Query(c, "SELECT uuid, sale_uuid, client_phone, amount, method, user_id, shift_uuid, dt FROM debt_pay WHERE synced = 0 LIMIT 50", r => new JsonObject
            {
                ["uuid"] = r.Str(0), ["order_uuid"] = r.Str(1), ["client_phone"] = r.Str(2), ["amount"] = r.Long(3), ["method"] = r.Str(4),
                ["user_id"] = r.Long(5), ["shift_uuid"] = r.Str(6), ["ins_dt"] = r.Str(7),
            })) pays.Add(d);
            foreach (var s in Db.Query(c, "SELECT uuid FROM sale WHERE synced = 0 ORDER BY dt LIMIT 100", r => r.GetString(0)))
                orders.Add(SaleJson(c, s));
            foreach (var s in Db.Query(c, "SELECT uuid FROM shift WHERE synced = 0 LIMIT 20", r => r.GetString(0)))
                shifts.Add(ShiftJson(c, s));
            foreach (var m in Db.Query(c, "SELECT uuid, shift_uuid, kind, amount, note, user_id, dt FROM shift_cash WHERE synced = 0 LIMIT 100", r => new JsonObject
            {
                ["uuid"] = r.Str(0), ["shift_uuid"] = r.Str(1), ["type"] = r.Str(2), ["category"] = r.Str(4) ?? "", ["amount"] = r.Long(3),
                ["comment"] = r.Str(4) ?? "", ["user_id"] = r.Long(5), ["ins_dt"] = r.Str(6),
            })) cash.Add(m);
        }
        if (orders.Count == 0 && shifts.Count == 0 && cash.Count == 0 && rets.Count == 0 && pays.Count == 0) return;

        var j = await Api.Call("push.php", new JsonObject { ["api"] = 3, ["orders"] = orders, ["shifts"] = shifts, ["shift_cash"] = cash, ["returns"] = rets, ["debt_pays"] = pays });
        using var c2 = Db.Open();
        foreach (var kv in Map(j, "orders")) Db.Exec(c2, "UPDATE sale SET synced = 1, server_id = $id WHERE uuid = $u", ("$id", Num(kv.Value)), ("$u", kv.Key));
        foreach (var kv in Map(j, "nums")) Db.Exec(c2, "UPDATE sale SET number = $n WHERE uuid = $u", ("$n", Num(kv.Value)), ("$u", kv.Key));
        // Чек коды: сервер берген (тексерілген не жаңа) код жергілікті базада сол болады
        foreach (var kv in Map(j, "rcodes")) if (Core.RCode.Ok(kv.Value?.ToString())) Db.Exec(c2, "UPDATE sale SET rcode = $r WHERE uuid = $u", ("$r", kv.Value!.ToString()), ("$u", kv.Key));
        if (Int(j, "kassa_no") is > 0 and var kno) Db.Exec(c2, "INSERT OR REPLACE INTO setting (k, v) VALUES ('kassa_no', $v)", ("$v", kno.ToString()));
        foreach (var kv in Map(j, "shifts")) Db.Exec(c2, "UPDATE shift SET synced = 1, server_id = $id WHERE uuid = $u", ("$id", Num(kv.Value)), ("$u", kv.Key));
        foreach (var kv in Map(j, "shift_nums"))
            Db.Exec(c2, "UPDATE shift SET number = $n, z_number = ifnull($z, z_number) WHERE uuid = $u",
                ("$n", Num(kv.Value?["number"])), ("$z", kv.Value?["z_number"] is JsonNode z ? Num(z) : null), ("$u", kv.Key));
        foreach (var kv in Map(j, "shift_cash")) Db.Exec(c2, "UPDATE shift_cash SET synced = 1 WHERE uuid = $u", ("$u", kv.Key));
        foreach (var kv in Map(j, "returns")) Db.Exec(c2, "UPDATE sale_return SET synced = 1, number = $id WHERE uuid = $u", ("$id", Num(kv.Value)), ("$u", kv.Key));
        foreach (var kv in Map(j, "debt_pays")) Db.Exec(c2, "UPDATE debt_pay SET synced = 1 WHERE uuid = $u", ("$u", kv.Key));
        // Қайтармайтын қателер (return_over, debt_over т.б.): қайта-қайта жібермеу үшін белгілейміз
        foreach (var e in Arr(j, "errors"))
        {
            var code = Str(e, "error");
            if (code is null or "" or "wait_shift" or "wait_order") continue;
            if (Str(e, "type") == "return") Db.Exec(c2, "UPDATE sale_return SET synced = 2 WHERE uuid = $u", ("$u", Str(e, "uuid")));
            if (Str(e, "type") == "debt_pay") Db.Exec(c2, "UPDATE debt_pay SET synced = 2 WHERE uuid = $u", ("$u", Str(e, "uuid")));
            // Төлем түрі серверде өшірулі не қарыз алынған: сатылым жергілікті базада қалады, қайта жіберілмейді (synced = 2)
            if (code is "pay_off" or "debt_off" or "bad_pay_type" && Str(e, "type") is null or "order")
                Db.Exec(c2, "UPDATE sale SET synced = 2 WHERE uuid = $u AND synced = 0", ("$u", Str(e, "uuid")));
        }
        var errs = Arr(j, "errors").Select(e => Str(e, "error")).Where(e => e is not ("wait_shift" or "wait_order" or "num_lock")).ToList();
        if (errs.Count > 0) LastError = Lng.T("Сервер: ") + string.Join(", ", errs.Distinct().Select(e => e switch
        {
            "pay_off" => Lng.T("бұл төлем түрі админде өшірулі, чек серверге жіберілмеді"),
            "debt_off" => Lng.T("қарыз алынған, қарызы бар чек серверге жіберілмеді"),
            "bad_pay_type" => Lng.T("белгісіз төлем түрі"),
            _ => e,
        }));
    }

    static IEnumerable<KeyValuePair<string, JsonNode?>> Map(JsonNode j, string k) => j[k] is JsonObject o ? o.ToList() : [];
    static long Num(JsonNode? n) => long.TryParse(n?.ToString(), out var v) ? v : 0;

    static JsonObject SaleJson(SqliteConnection c, string uuid)
    {
        var o = Db.Query(c, """
            SELECT number, dt, user_id, total, discount, pay_cash - change_sum, pay_qr, pay_card, debt_sum, client_phone, client_name, comment, status, rcode, branch_id, pay_bank
            FROM sale WHERE uuid = $u
            """, r => new JsonObject
        {
            ["number"] = r.Long(0), ["ins_dt"] = r.Str(1), ["upd_dt"] = r.Str(1), ["user_id"] = r.Long(2),
            ["total"] = r.Long(3), ["promo_discount"] = r.Long(4),
            ["pay_cash"] = r.Long(5), ["pay_qr"] = r.Long(6), ["pay_transfer"] = r.Long(7), ["pay_bank"] = r.Long(15), ["debt_sum"] = r.Long(8),
            ["payment_method"] = Method(r.Long(5), r.Long(6), r.Long(7), r.Long(8), r.Long(15)),
            ["phone"] = r.Str(9), ["comment"] = r.Str(11),
            ["paid"] = 1, ["order_status"] = r.Long(12) == 1 ? 4 : 6, ["order_type"] = 1, ["source"] = "win",
            ["quantity"] = 0, ["rcode"] = r.Str(13), ["branch_id"] = r.IsDBNull(14) ? null : r.Long(14),
        }, ("$u", uuid)).First();
        if (o["branch_id"] == null) o.Remove("branch_id");

        var phone = (string?)o["phone"];
        var items = new JsonArray();
        long qty = 0;
        foreach (var it in Db.Query(c, "SELECT product_id, qty, price, weight, sum, uuid, name FROM sale_item WHERE sale_uuid = $u ORDER BY id",
            r => (pid: r.Long(0), qty: r.Dbl(1), price: r.Long(2), w: r.IsDBNull(3) ? (double?)null : r.GetDouble(3), sum: r.Long(4), uuid: r.Str(5), name: r.Str(6)), ("$u", uuid)))
        {
            // Салмақты тауар: quantity = 1, weight = кг, price = жол сомасы (веб касса форматы)
            var row = it.w is double w
                ? new JsonObject { ["product_id"] = it.pid, ["quantity"] = 1, ["price"] = it.sum, ["weight"] = w }
                : new JsonObject { ["product_id"] = it.pid, ["quantity"] = (long)it.qty, ["price"] = it.price };
            row["uuid"] = it.uuid;
            if (it.pid == 0) row["name"] = it.name; // әмбебап тауар
            qty += it.w is null ? (long)it.qty : 1;
            items.Add(row);
        }
        o["quantity"] = qty;
        var res = new JsonObject { ["uuid"] = uuid, ["order"] = o, ["products"] = items, ["log"] = new JsonArray() };
        if (!string.IsNullOrEmpty(phone)) res["client"] = new JsonObject { ["phone"] = phone, ["name"] = (string?)o["comment"] };
        return res;
    }

    // Төлем түрі (API_payments.md): bank = аударым, transfer = карта
    static string Method(long cash, long qr, long card, long debt, long bank = 0)
    {
        int n = (cash > 0 ? 1 : 0) + (qr > 0 ? 1 : 0) + (card > 0 ? 1 : 0) + (bank > 0 ? 1 : 0);
        if (debt > 0) return "debt";
        if (n > 1) return "mixed";
        return qr > 0 ? "qr" : card > 0 ? "transfer" : bank > 0 ? "bank" : "cash";
    }

    static JsonObject ShiftJson(SqliteConnection c, string uuid) => Db.Query(c, """
        SELECT user_id, opened, closed, opening_cash, cash_in, cash_out, cash_ret, expected_cash, counted_cash, z_number, branch_id FROM shift WHERE uuid = $u
        """, r =>
    {
        var s = new JsonObject
        {
            ["user_id"] = r.Long(0), ["ins_dt"] = r.Str(1), ["close_dt"] = r.Str(2), ["upd_dt"] = Db.Now(),
            ["status"] = r.IsDBNull(2) ? "open" : "closed",
            ["opening_cash"] = r.Long(3), ["cash_in"] = r.Long(4), ["cash_out"] = r.Long(5), ["cash_ret"] = r.Long(6),
        };
        if (!r.IsDBNull(10)) s["branch_id"] = r.Long(10);
        if (!r.IsDBNull(7)) s["expected_cash"] = r.Long(7);
        if (!r.IsDBNull(8)) { s["counted_cash"] = r.Long(8); s["diff"] = r.Long(8) - r.Long(7); }
        // Ауысым жиынтығы сатулардан
        var t = Db.Query(c, "SELECT count(*), sum(total), sum(pay_cash - change_sum), sum(pay_qr), sum(pay_card), sum(pay_bank) FROM sale WHERE shift_uuid = $u AND status = 1",
            q => (n: q.Long(0), tot: q.Long(1), cash: q.Long(2), qr: q.Long(3), card: q.Long(4), bank: q.Long(5)), ("$u", uuid)).First();
        s["orders_cnt"] = t.n; s["totol"] = t.tot; s["pay_cash"] = t.cash; s["pay_qr"] = t.qr; s["pay_transfer"] = t.card; s["pay_bank"] = t.bank;
        return new JsonObject { ["uuid"] = uuid, ["shift"] = s };
    }, ("$u", uuid)).First();

    // ---------- Құрылғыны байлау ----------
    public static async Task<JsonNode> Login(string server, string code, string deviceName, long branchId = 0)
    {
        var oldServer = Db.Get("server");
        Db.Set("server", server.Trim().TrimEnd('/'));
        var body = new JsonObject { ["company_code"] = code.Trim(), ["device_name"] = deviceName };
        if (branchId > 0) body["branch_id"] = branchId;
        JsonNode j;
        try { j = await Api.Call("login.php", body); }
        catch { Db.Set("server", oldServer); throw; }

        // Басқа дүкен не точка: ескі дүкеннің деректерін тазалаймыз (тауар, кассир, ауысым, сатылым)
        if (Db.Get("company_id") != j["company_id"]?.ToString() || Db.Get("branch_id") != j["branch_id"]?.ToString())
        {
            using var c = Db.Open();
            using var tx = c.BeginTransaction();
            foreach (var t in new[] { "catalog", "product", "barcode", "stock", "staff", "shift", "shift_cash", "sale", "sale_item", "sale_return", "sale_return_item", "debt_pay", "parked" })
                Db.Exec(c, "DELETE FROM " + t);
            Db.Exec(c, "DELETE FROM setting WHERE k IN ('company_name', 'branch_name', 'receipt_cfg', 'catalog_full_day', 'stock_full_day', 'kassa_no')");
            tx.Commit();
            Db.Reload();
        }
        Db.Set("token", (string?)j["token"]);
        Db.Set("company_id", j["company_id"]?.ToString());
        Db.Set("branch_id", j["branch_id"]?.ToString());
        Db.Set("device_id", j["device_id"]?.ToString());
        Db.Set("salt", j["salt"]?.ToString());
        if (long.TryParse(j["kassa_no"]?.ToString(), out var kno) && kno > 0) Db.Set("kassa_no", kno.ToString());
        Db.Set("catalog_since", ""); Db.Set("stock_since", "");
        return j;
    }

    public static string PinHash(string pin)
    {
        using var sha = SHA256.Create();
        var p = pin.Trim();
        if (p.Length < 4 && p.All(char.IsDigit)) p = p.PadLeft(4, '0');
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Db.Get("salt") + ":" + p))).Replace("-", "").ToLowerInvariant();
    }

    // ---------- JSON көмекшілері (сервер сандарды жол ретінде де жібереді) ----------
    static IEnumerable<JsonNode> Arr(JsonNode d, string k) => d[k] is JsonArray a ? a.OfType<JsonNode>() : [];
    static string? Str(JsonNode r, string k) => r[k] is JsonValue v ? v.ToString() : null;
    static long Int(JsonNode r, string k, long def = 0) => long.TryParse(Str(r, k), out var n) ? n : double.TryParse(Str(r, k), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var f) ? (long)Math.Round(f) : def;
    static double Dbl(JsonNode r, string k) => double.TryParse(Str(r, k), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : 0;
    static void SetIn(SqliteConnection c, string k, string? v)
    { Db.Exec(c, "INSERT INTO setting (k, v) VALUES ($k, $v) ON CONFLICT(k) DO UPDATE SET v = excluded.v", ("$k", k), ("$v", v)); Db.Cached(k, v); }
}
