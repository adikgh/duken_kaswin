using System.Runtime.InteropServices;
using System.Text;

namespace BerikKassa.Hw;

// Windows принтеріне шикі (RAW) байттар жіберу: ESC/POS чек принтерлері (58/80 мм) драйвер арқылы тікелей.
// Ақша жәшігі принтерге қосылады, оны да ESC/POS командасы ашады.
public static class RawPrinter
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    class DOCINFO { public string pDocName = "Berik чек"; public string? pOutputFile; public string pDataType = "RAW"; }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool OpenPrinter(string name, out IntPtr h, IntPtr d);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool ClosePrinter(IntPtr h);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern int StartDocPrinter(IntPtr h, int level, [In] DOCINFO di);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool EndDocPrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool StartPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool EndPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool WritePrinter(IntPtr h, byte[] buf, int n, out int written);

    public static void Send(string printer, byte[] data)
    {
        if (!OpenPrinter(printer, out var h, IntPtr.Zero)) throw new InvalidOperationException("Принтер табылмады: " + printer);
        try
        {
            if (StartDocPrinter(h, 1, new DOCINFO()) == 0) throw new InvalidOperationException("Принтер басуды бастамады");
            StartPagePrinter(h);
            WritePrinter(h, data, data.Length, out _);
            EndPagePrinter(h);
            EndDocPrinter(h);
        }
        finally { ClosePrinter(h); }
    }

    public static List<string> List()
    {
        var r = new List<string>();
        foreach (string p in System.Drawing.Printing.PrinterSettings.InstalledPrinters) r.Add(p);
        return r;
    }

    // Ақша жәшігі: ESC p m t1 t2 (2-пин, 50/500 мс импульс)
    public static void OpenDrawer(string printer) => Send(printer, [0x1B, 0x70, 0x00, 0x19, 0xFA]);
}

// ESC/POS чек құрастырушы. Кириллица CP866 кодымен; қазақ әріптері CP866-да жоқ, ұқсас орыс әріпіне ауыстырылады.
public class EscPos
{
    readonly List<byte> b = [];
    public int Cols { get; }
    static readonly Encoding enc = Encoding.GetEncoding(866);

    public EscPos(int cols) { Cols = cols; b.AddRange([0x1B, 0x40, 0x1B, 0x74, 17]); } // init, code page 17 = CP866

    static string Kz(string s) => new(s.Select(ch => ch switch
    {
        'Ә' => 'А', 'ә' => 'а', 'Ғ' => 'Г', 'ғ' => 'г', 'Қ' => 'К', 'қ' => 'к', 'Ң' => 'Н', 'ң' => 'н',
        'Ө' => 'О', 'ө' => 'о', 'Ұ' => 'У', 'ұ' => 'у', 'Ү' => 'У', 'ү' => 'у', 'Һ' => 'Х', 'һ' => 'х',
        'І' => 'I', 'і' => 'i', '₸' => 'т', _ => ch,
    }).ToArray());

    public EscPos Text(string s) { b.AddRange(enc.GetBytes(Kz(s))); return this; }
    public EscPos Line(string s = "") => Text(s + "\n");
    public EscPos Center(bool on = true) { b.AddRange([0x1B, 0x61, (byte)(on ? 1 : 0)]); return this; }
    public EscPos Bold(bool on = true) { b.AddRange([0x1B, 0x45, (byte)(on ? 1 : 0)]); return this; }
    public EscPos Big(bool on = true) { b.AddRange([0x1D, 0x21, (byte)(on ? 0x11 : 0x00)]); return this; }
    public EscPos Sep() => Line(new string('-', Cols));
    public EscPos Pair(string left, string right)
    {
        right = " " + right;
        if (left.Length + right.Length > Cols) { Line(left); return Line(right.PadLeft(Cols)); }
        return Line(left + right.PadLeft(Cols - left.Length));
    }
    // Code128 штрихкоды (GS k 73), жұп сан цифрлар — C жиынымен (ықшам). Астында адам оқитын сан (HRI)
    public EscPos Code128(string digits, int height = 70)
    {
        byte[] data;
        if (digits.Length % 2 == 0 && digits.All(char.IsDigit))
        {
            var d = new List<byte> { (byte)'{', (byte)'C' };
            for (int i = 0; i < digits.Length; i += 2) d.Add((byte)int.Parse(digits.Substring(i, 2)));
            data = [.. d];
        }
        else data = [(byte)'{', (byte)'B', .. System.Text.Encoding.ASCII.GetBytes(digits)];
        b.AddRange([0x1D, 0x68, (byte)height, 0x1D, 0x77, 2, 0x1D, 0x48, 2, 0x1D, 0x66, 0, 0x1D, 0x6B, 73, (byte)data.Length]);
        b.AddRange(data); b.Add(0x0A);
        return this;
    }
    public EscPos Cut() { b.AddRange([0x1B, 0x64, 4, 0x1D, 0x56, 0x42, 0x00]); return this; }
    public EscPos Drawer() { b.AddRange([0x1B, 0x70, 0x00, 0x19, 0xFA]); return this; }
    public byte[] Bytes() => b.ToArray();
}
