using Microsoft.Data.Sqlite;

namespace BerikKassa.Data;

// Кассаның жергілікті базасы (SQLite): интернет жоқта да сату тоқтамайды.
// Анықтамалықтар (тауар, штрихкод, баға, қалдық, кассирлер) серверден келеді,
// сатулар мен ауысымдар осында жазылып, synced = 0 болса серверге кезекпен кетеді.
public static class Db
{
    public static string Dir { get; } =
#if DEBUG
        Environment.GetEnvironmentVariable("BERIK_DATA") is { Length: > 0 } dd ? dd : // тест: бөлек деректер папкасы (нағыз kassa.db-ге тимейді)
#endif
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BerikKassa");
    static string ConnStr => new SqliteConnectionStringBuilder { DataSource = Path.Combine(Dir, "kassa.db"), Cache = SqliteCacheMode.Shared }.ToString();

    public static SqliteConnection Open()
    {
        // Қосылымдар пулда тұрады (Microsoft.Data.Sqlite), сондықтан ашу арзан; WAL режимі Init-те бір рет қойылады
        var c = new SqliteConnection(connStr ??= ConnStr);
        c.Open();
        using var p = c.CreateCommand();
        p.CommandText = "PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        p.ExecuteNonQuery();
        return c;
    }

    static string? connStr;

    public static void Init()
    {
        Directory.CreateDirectory(Dir);
        using var c = Open();
        Exec(c, "PRAGMA journal_mode=WAL");
        Exec(c, """
            CREATE TABLE IF NOT EXISTS setting (k TEXT PRIMARY KEY, v TEXT);
            CREATE TABLE IF NOT EXISTS catalog (id INTEGER PRIMARY KEY, parent_id INTEGER, name TEXT NOT NULL, number INTEGER, color TEXT);
            CREATE TABLE IF NOT EXISTS product (
                id INTEGER PRIMARY KEY, catalog_id INTEGER, name TEXT NOT NULL, name_ru TEXT, price INTEGER NOT NULL DEFAULT 0,
                cost_price REAL NOT NULL DEFAULT 0, unit TEXT, article TEXT, change_price INTEGER NOT NULL DEFAULT 0,
                img TEXT, number INTEGER, arh INTEGER NOT NULL DEFAULT 0, sale INTEGER NOT NULL DEFAULT 1);
            CREATE INDEX IF NOT EXISTS product_name ON product(name);
            CREATE TABLE IF NOT EXISTS barcode (barcode TEXT PRIMARY KEY, product_id INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS stock (product_id INTEGER PRIMARY KEY, qty REAL NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS staff (id INTEGER PRIMARY KEY, user_id INTEGER, name TEXT, pin TEXT, position_id INTEGER, archive INTEGER NOT NULL DEFAULT 0);

            CREATE TABLE IF NOT EXISTS shift (
                uuid TEXT PRIMARY KEY, user_id INTEGER, opened TEXT NOT NULL, closed TEXT,
                opening_cash INTEGER NOT NULL DEFAULT 0, cash_in INTEGER NOT NULL DEFAULT 0, cash_out INTEGER NOT NULL DEFAULT 0,
                cash_ret INTEGER NOT NULL DEFAULT 0, expected_cash INTEGER, counted_cash INTEGER, z_number INTEGER,
                server_id INTEGER, synced INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS shift_cash (
                id INTEGER PRIMARY KEY AUTOINCREMENT, shift_uuid TEXT NOT NULL, kind TEXT NOT NULL, amount INTEGER NOT NULL,
                note TEXT, user_id INTEGER, dt TEXT NOT NULL);

            CREATE TABLE IF NOT EXISTS sale (
                uuid TEXT PRIMARY KEY, number INTEGER, dt TEXT NOT NULL, user_id INTEGER, shift_uuid TEXT,
                total INTEGER NOT NULL, discount INTEGER NOT NULL DEFAULT 0,
                pay_cash INTEGER NOT NULL DEFAULT 0, pay_qr INTEGER NOT NULL DEFAULT 0, pay_card INTEGER NOT NULL DEFAULT 0,
                debt_sum INTEGER NOT NULL DEFAULT 0, change_sum INTEGER NOT NULL DEFAULT 0,
                client_phone TEXT, client_name TEXT, comment TEXT, status INTEGER NOT NULL DEFAULT 1,
                server_id INTEGER, synced INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS sale_dt ON sale(dt);
            CREATE TABLE IF NOT EXISTS sale_item (
                id INTEGER PRIMARY KEY AUTOINCREMENT, sale_uuid TEXT NOT NULL REFERENCES sale(uuid) ON DELETE CASCADE,
                product_id INTEGER, name TEXT, qty REAL NOT NULL, price INTEGER NOT NULL, weight REAL, sum INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS sale_return (
                uuid TEXT PRIMARY KEY, sale_uuid TEXT NOT NULL, dt TEXT NOT NULL, user_id INTEGER, shift_uuid TEXT,
                total INTEGER NOT NULL, pay_cash INTEGER NOT NULL DEFAULT 0, reason TEXT, synced INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS sale_return_item (
                id INTEGER PRIMARY KEY AUTOINCREMENT, return_uuid TEXT NOT NULL REFERENCES sale_return(uuid) ON DELETE CASCADE,
                product_id INTEGER, qty REAL NOT NULL, price INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS parked (
                id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT, dt TEXT NOT NULL, user_id INTEGER, json TEXT NOT NULL);
            """);
        // Жаңа бағандар (API 3): ескі базаға қосылады
        AddCol(c, "sale_item", "uuid", "TEXT");
        // Өлшем бірлігі (catalog.php: unit_name, frac): литр, метр т.б. бөлшек санмен сатылады
        AddCol(c, "product", "unit_name", "TEXT");
        AddCol(c, "product", "frac", "INTEGER");
        AddCol(c, "sale_item", "unit", "TEXT");
        AddCol(c, "product", "plu", "INTEGER"); // таразы жапсырмасының PLU-ы
        AddCol(c, "shift_cash", "uuid", "TEXT");
        AddCol(c, "shift_cash", "synced", "INTEGER NOT NULL DEFAULT 0");
        AddCol(c, "shift", "number", "INTEGER");
        AddCol(c, "staff", "perm", "TEXT");
        // Қайтару (бас тарту) және қарыз өтеу: push returns / debt_pays
        AddCol(c, "sale_return", "method", "TEXT");
        AddCol(c, "sale_return", "number", "INTEGER");
        AddCol(c, "sale", "rcode", "TEXT");
        // Оптом / Розница точкалары
        AddCol(c, "product", "opt_price", "INTEGER");
        AddCol(c, "staff", "points", "TEXT");
        AddCol(c, "sale", "branch_id", "INTEGER");
        AddCol(c, "shift", "branch_id", "INTEGER");
        AddCol(c, "sale", "pay_bank", "INTEGER NOT NULL DEFAULT 0"); // Аударым (Перевод)
        // Әр точкаға бөлек баға (API 037, price_mode = 1)
        Db.Exec(c, "CREATE TABLE IF NOT EXISTS branch_price (product_id INTEGER NOT NULL, branch_id INTEGER NOT NULL, price INTEGER NOT NULL, PRIMARY KEY (product_id, branch_id))");
        AddCol(c, "sale_return", "remote", "INTEGER NOT NULL DEFAULT 0");
        AddCol(c, "sale_return_item", "item_uuid", "TEXT");
        AddCol(c, "sale_return_item", "name", "TEXT");
        AddCol(c, "sale_return_item", "sum", "INTEGER NOT NULL DEFAULT 0");
        Exec(c, """
            CREATE TABLE IF NOT EXISTS debt_pay (
                uuid TEXT PRIMARY KEY, sale_uuid TEXT, client_phone TEXT, client_name TEXT, amount INTEGER NOT NULL, method TEXT NOT NULL,
                user_id INTEGER, shift_uuid TEXT, dt TEXT NOT NULL, synced INTEGER NOT NULL DEFAULT 0);
            """);
        // Жылдамдық: тауар тізімі мен қалдық есебі кестені толық оқымауы үшін
        Exec(c, """
            CREATE INDEX IF NOT EXISTS sale_item_product ON sale_item(product_id);
            CREATE INDEX IF NOT EXISTS sale_item_sale ON sale_item(sale_uuid);
            CREATE INDEX IF NOT EXISTS sale_synced ON sale(synced);
            CREATE INDEX IF NOT EXISTS sale_shift ON sale(shift_uuid);
            CREATE INDEX IF NOT EXISTS barcode_product ON barcode(product_id);
            CREATE INDEX IF NOT EXISTS product_catalog ON product(catalog_id);
            """);
        Exec(c, "UPDATE sale_item SET uuid = lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)),2) || '-a' || substr(hex(randomblob(2)),2) || '-' || hex(randomblob(6))) WHERE uuid IS NULL");
        Exec(c, "UPDATE shift_cash SET uuid = lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)),2) || '-a' || substr(hex(randomblob(2)),2) || '-' || hex(randomblob(6))) WHERE uuid IS NULL");
        Reload();
    }

    // Баптаулар жадта тұрады: Get әр шақырған сайын базаны ашпайды (экран жиі сұрайды)
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> cache = new();
    public static void Reload()
    {
        using var c = Open();
        cache.Clear();
        foreach (var (k, v) in Query(c, "SELECT k, v FROM setting", r => (r.GetString(0), r.Str(1)))) cache[k] = v;
    }
    public static void Cached(string k, string? v) => cache[k] = v;

    static void AddCol(SqliteConnection c, string table, string col, string type)
    {
        var has = Query(c, $"PRAGMA table_info({table})", r => r.GetString(1)).Contains(col);
        if (!has) Exec(c, $"ALTER TABLE {table} ADD COLUMN {col} {type}");
    }

    public static int Exec(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Cmd(c, sql, args);
        return cmd.ExecuteNonQuery();
    }

    public static object? Scalar(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Cmd(c, sql, args);
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    public static List<T> Query<T>(SqliteConnection c, string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        using var cmd = Cmd(c, sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }

    static SqliteCommand Cmd(SqliteConnection c, string sql, (string, object?)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return cmd;
    }

    // Баптаулар (сервер адресі, құрылғы токені, принтер т.б.)
    public static string Get(string k, string def = "")
    {
        return cache.TryGetValue(k, out var v) && v != null ? v : def;
    }
    public static void Set(string k, string? v)
    {
        cache[k] = v;
        using var c = Open();
        Exec(c, "INSERT INTO setting (k, v) VALUES ($k, $v) ON CONFLICT(k) DO UPDATE SET v = excluded.v", ("$k", k), ("$v", v));
    }

    // Сервер уақыты +05:00 (Қазақстан); касса компьютерінің уақыт белдеуі қате болса да дұрыс жазылады
    public static DateTime Local => DateTime.UtcNow.AddHours(5);
    public static string Now() => Local.ToString("yyyy-MM-dd HH:mm:ss");
    public static string? Str(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    public static long Long(this SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : r.GetInt64(i);
    public static double Dbl(this SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : r.GetDouble(i);
}
