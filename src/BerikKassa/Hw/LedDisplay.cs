using System.IO.Ports;
using System.Text;
using BerikKassa.Data;

namespace BerikKassa.Hw;

// Моноблоктың артындағы сатып алушы LED-табло (8 сан, COM-порт).
// Жалпы хаттама: ESC @ (тазалау), ESC s n (шам: 1 баға, 2 жиыны, 3 берді, 4 қайтарым), ESC Q A <сан> CR (көрсету).
public static class LedDisplay
{
    public const char Price = '1', Total = '2', Cash = '3', Change = '4';
    public static string Port => Db.Get("led_port");
    static SerialPort? sp;
    static readonly object gate = new();

    public static void Show(char lamp, long amount)
    {
        var port = Port;
        if (port == "") return;
        var baud = int.TryParse(Db.Get("led_baud", "2400"), out var b) ? b : 2400;
        Task.Run(() => { lock (gate) Send(port, baud, lamp, Math.Max(0, amount).ToString()); });
    }

    public static void Reset() { if (Port != "") Show('0', 0); }

    // Тексеру: әр порттың нөмірін сол портқа жібереміз (COM3 → «3333»), таблода шыққан сан — сол порт
    public static void ProbeAll(int baud)
    {
        Task.Run(() =>
        {
            foreach (var p in SerialPort.GetPortNames())
            {
                var n = new string(p.Where(char.IsDigit).ToArray());
                if (n == "" || p == Scale.Port) continue;
                lock (gate) { Close(); Send(p, baud, Total, string.Concat(Enumerable.Repeat(n, Math.Max(1, 4 / n.Length)))); Close(); }
            }
        });
    }

    static void Send(string port, int baud, char lamp, string digits)
    {
        try
        {
            if (sp == null || sp.PortName != port || sp.BaudRate != baud || !sp.IsOpen)
            {
                Close();
                sp = new SerialPort(port, baud, Parity.None, 8, StopBits.One) { WriteTimeout = 500 };
                sp.Open();
                sp.Write([0x1B, 0x40], 0, 2);
            }
            var cmd = new List<byte> { 0x1B, (byte)'s', (byte)lamp, 0x1B, (byte)'Q', (byte)'A' };
            cmd.AddRange(Encoding.ASCII.GetBytes(digits.Length > 8 ? digits.Substring(digits.Length - 8) : digits));
            cmd.Add(0x0D);
            sp.Write(cmd.ToArray(), 0, cmd.Count);
        }
        catch { Close(); } // табло жоқ не порт бос емес: сатуға кедергі жасамаймыз
    }

    static void Close() { try { sp?.Close(); } catch { } sp = null; }
}
