using System.Net.Http;
using System.Text.Json.Nodes;
using BerikKassa.Data;

namespace BerikKassa.Hw;

// Kaspi POS терминалы жергілікті желі (LAN) арқылы: касса соманы терминалға жібереді, клиент картасын тигізеді,
// касса нәтижені сұрап отырады. ЕСКЕРТУ: Kaspi интеграция құжатын серіктеске береді; бұл ағын (v2/payment → v2/status)
// нақты терминалда, Kaspi құжатымен тексерілуі керек. Терминал IP-і бапталмаса, карта төлемі тек белгіленеді.
public static class KaspiPos
{
    public static string Host => Db.Get("kaspi_ip");
    public static bool Enabled => Host != "";

    static readonly HttpClient http = new(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true })
    { Timeout = TimeSpan.FromSeconds(10) };

    static string Url(string path) => $"https://{Host}:{Db.Get("kaspi_port", "8080")}/v2/{path}";

    public static async Task<(bool ok, string msg)> Pay(long amount)
    {
        try
        {
            var start = JsonNode.Parse(await http.GetStringAsync(Url($"payment?amount={amount}")));
            var pid = start?["data"]?["processId"]?.ToString();
            if (string.IsNullOrEmpty(pid)) return (false, start?["message"]?.ToString() ?? Lng.T("терминал жауап бермеді"));

            var until = DateTime.Now.AddMinutes(2);
            while (DateTime.Now < until)
            {
                await Task.Delay(1500);
                var st = JsonNode.Parse(await http.GetStringAsync(Url($"status?processId={pid}")));
                var status = st?["data"]?["status"]?.ToString();
                if (status == "success") return (true, "OK");
                if (status is "fail" or "unknown") return (false, st?["data"]?["message"]?.ToString() ?? Lng.T("төлем өтпеді"));
            }
            return (false, Lng.T("уақыт бітті"));
        }
        catch (Exception e) { return (false, e.Message); }
    }
}
