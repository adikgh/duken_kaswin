using System.Text.Json.Nodes;
using BerikKassa.Data;

namespace BerikKassa.Core;

// Оптом / Розница точкалары (API: catalog/staff `points`). Тізім бос болса — касса бұрынғыдай (точка жоқ, бөлшек баға).
// Кассир PIN-нен кейін өз точкасына кіреді (екеу болса таңдайды); баға түрін кассир өзгерте алмайды.
public record SalePoint(long Id, string Name, int PriceType);

public static class Points
{
    public static SalePoint? Current { get; private set; }
    public static int PriceType => Current?.PriceType ?? 0;

    public static List<SalePoint> All()
    {
        try
        {
            if (JsonNode.Parse(Db.Get("points", "[]")) is not JsonArray a) return [];
            return a.Where(x => x != null).Select(x => new SalePoint(
                long.TryParse(x!["id"]?.ToString(), out var id) ? id : 0,
                x["name"]?.ToString() ?? "",
                x["price_type"]?.ToString() == "1" ? 1 : 0)).Where(p => p.Id > 0).ToList();
        }
        catch { return []; }
    }

    // Кассир кіре алатын точкалар (staff.points бос болса — барлығы)
    public static List<SalePoint> For(Staff s)
    {
        var all = All();
        if (all.Count == 0) return [];
        using var c = Db.Open();
        var raw = Db.Scalar(c, "SELECT points FROM staff WHERE id = $id", ("$id", s.Id)) as string ?? "";
        var ids = raw.Split(',').Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).ToHashSet();
        var mine = ids.Count == 0 ? all : all.Where(p => ids.Contains(p.Id)).ToList();
        return mine.Count == 0 ? all : mine;
    }

    public static void Use(SalePoint? p) => Current = p;
}
