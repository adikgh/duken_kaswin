using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using BerikKassa.Data;

namespace BerikKassa.Sync;

// Сервердің api/sync/ нүктелері (pos.duken.c): login, pull, push, ping.
// Кіру тек құрылғы токенімен (X-Device-Token), cookie жоқ.
public static class Api
{
    public static readonly string Ver = typeof(Api).Assembly.GetName().Version!.ToString(3);
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public static string Server => Db.Get("server").TrimEnd('/');
    public static string Token => Db.Get("token");

    static HttpRequestMessage Req(string path, object? body)
    {
        var r = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, Server + "/api/sync/" + path);
        if (body != null) r.Content = JsonContent.Create(body);
        if (Token.Length == 64) r.Headers.Add("X-Device-Token", Token);
        r.Headers.Add("X-App-Ver", Ver);
        return r;
    }

    public static async Task<JsonNode> Call(string path, object? body = null, CancellationToken ct = default)
    {
        using var res = await http.SendAsync(Req(path, body), ct);
        var text = await res.Content.ReadAsStringAsync();
        JsonNode? j;
        try { j = JsonNode.Parse(text); } catch { throw new ApiError("bad_response", (int)res.StatusCode); }
        if (j == null) throw new ApiError("bad_response", (int)res.StatusCode);
        if (j["ok"]?.GetValue<bool>() != true) throw new ApiError(j["error"]?.ToString() ?? "error", (int)res.StatusCode, j);
        return j;
    }

    public static async Task<bool> Ping()
    {
        try { using var cts = new CancellationTokenSource(4000); await Call("ping.php", null, cts.Token); return true; }
        catch { return false; }
    }
}

public class ApiError(string code, int status, JsonNode? body = null) : Exception(code)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
    public JsonNode? Body { get; } = body;

    public string Human => Code switch
    {
        "bad_code" => Lng.T("Компания коды қате"),
        "too_many" => Lng.T("Тым көп әрекет, 10 минуттан кейін қайталаңыз"),
        "plan" => Lng.T("Тарифте офлайн касса жоқ немесе мерзімі өтті"),
        "bad_token" or "no_token" => Lng.T("Құрылғы байланысы үзілді, қайта қосыңыз"),
        _ => Lng.T("Сервер қатесі: ") + Code,
    };
}
