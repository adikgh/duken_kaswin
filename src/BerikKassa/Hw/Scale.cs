using System.Globalization;
using System.IO.Ports;
using System.Text.RegularExpressions;
using BerikKassa.Data;

namespace BerikKassa.Hw;

// Таразы COM-порт арқылы (CAS, Масса-К, Штрих т.б. көбі салмақты мәтінмен жібереді: "ST,GS,  0.250kg").
// Тұрақты (ST) салмақты оқимыз; кей таразыларға сұрау керек, ол үшін scale_req баптауы (мысалы "W" не ENQ = 05).
public static class Scale
{
    public static string Port => Db.Get("scale_port");
    public static bool Enabled => Port != "";
    static readonly Regex num = new(@"(-?\d+[.,]\d+)", RegexOptions.Compiled);

    public static async Task<double?> Read(int timeoutMs = 2500)
    {
        if (!Enabled) return null;
        return await Task.Run(() =>
        {
            using var sp = new SerialPort(Port, int.TryParse(Db.Get("scale_baud", "9600"), out var b) ? b : 9600, Parity.None, 8, StopBits.One)
            { ReadTimeout = 400, NewLine = "\n" };
            sp.Open();
            var req = Db.Get("scale_req");
            var until = DateTime.Now.AddMilliseconds(timeoutMs);
            while (DateTime.Now < until)
            {
                if (req == "05") sp.Write([0x05], 0, 1); else if (req != "") sp.Write(req);
                try
                {
                    var line = sp.ReadLine();
                    if (line.Contains("US")) continue; // тұрақсыз
                    var m = num.Match(line);
                    if (m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var kg))
                        return line.IndexOf(" g", StringComparison.OrdinalIgnoreCase) > 0 && !line.ToLower().Contains("kg") ? kg / 1000 : (double?)kg;
                }
                catch (TimeoutException) { }
            }
            return (double?)null;
        });
    }

    public static string[] Ports() => SerialPort.GetPortNames();
}
