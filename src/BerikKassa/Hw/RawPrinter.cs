using System.Runtime.InteropServices;
using System.Text;

namespace BerikKassa.Hw;

// Windows принтеріне шикі (RAW) байттар жіберу: ESC/POS чек принтерлері (58/80 мм) драйвер арқылы тікелей.
// Ақша жәшігі принтерге қосылады, оны да ESC/POS командасы ашады.
public static class RawPrinter
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    class DOCINFO { public string pDocName = Lng.T("Berik чек"); public string? pOutputFile; public string pDataType = "RAW"; }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool OpenPrinter(string name, out IntPtr h, IntPtr d);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool ClosePrinter(IntPtr h);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern int StartDocPrinter(IntPtr h, int level, [In] DOCINFO di);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool EndDocPrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool StartPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool EndPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool WritePrinter(IntPtr h, byte[] buf, int n, out int written);

    public static void Send(string printer, byte[] data)
    {
        if (!OpenPrinter(printer, out var h, IntPtr.Zero)) throw new InvalidOperationException(Lng.T("Принтер табылмады: ") + printer);
        try
        {
            if (StartDocPrinter(h, 1, new DOCINFO()) == 0) throw new InvalidOperationException(Lng.T("Принтер басуды бастамады"));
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

// ESC/POS чек құрастырушы. Екі тәсіл (Баптаулар → «Чек басу тәсілі», receipt_mode):
//  img  — әр жол суретке (растр, GS v 0) айналады: кез келген принтерде қазақ әріптері дұрыс шығады (әдепкі);
//  text — CP866 мәтін: жылдам, бірақ қазақ әріптері ұқсас орыс әріпіне ауысады.
// Қытай режиміндегі принтер (кириллица иероглиф болып шығады) үшін FS . жіберіледі.
public class EscPos
{
    readonly List<byte> b = [];
    public int Cols { get; }
    readonly bool img;
    readonly System.Text.StringBuilder line = new();
    bool center, bold, big;
    static readonly Encoding enc = Encoding.GetEncoding(866);

    public EscPos(int cols, string? mode = null)
    {
        Cols = cols;
        img = (mode ?? Data.Db.Get("receipt_mode", "img")) != "text";
        b.AddRange([0x1B, 0x40, 0x1C, 0x2E, 0x1B, 0x74, 17]); // init, қытай режимін өшіру, code page 17 = CP866
    }

    static string Kz(string s) => new(s.Select(ch => ch switch
    {
        'Ә' => 'А', 'ә' => 'а', 'Ғ' => 'Г', 'ғ' => 'г', 'Қ' => 'К', 'қ' => 'к', 'Ң' => 'Н', 'ң' => 'н',
        'Ө' => 'О', 'ө' => 'о', 'Ұ' => 'У', 'ұ' => 'у', 'Ү' => 'У', 'ү' => 'у', 'Һ' => 'Х', 'һ' => 'х',
        'І' => 'I', 'і' => 'i', '₸' => 'т', _ => ch,
    }).ToArray());

    public EscPos Text(string s)
    {
        foreach (var ch in s)
        {
            if (ch == '\n') Flush(true);
            else line.Append(ch);
        }
        return this;
    }
    public EscPos Line(string s = "") => Text(s + "\n");
    public EscPos Center(bool on = true) { Flush(false); center = on; b.AddRange([0x1B, 0x61, (byte)(on ? 1 : 0)]); return this; }
    public EscPos Bold(bool on = true) { Flush(false); bold = on; b.AddRange([0x1B, 0x45, (byte)(on ? 1 : 0)]); return this; }
    public EscPos Big(bool on = true) { Flush(false); big = on; b.AddRange([0x1D, 0x21, (byte)(on ? 0x11 : 0x00)]); return this; }

    // Жинақталған жолды жіберу. nl=false: жол аяқталмаған (стиль ауысты) — мәтін режимінде сол жолда жалғасады
    void Flush(bool nl)
    {
        if (!img) { if (line.Length > 0) b.AddRange(enc.GetBytes(Kz(line.ToString()))); if (nl) b.Add(0x0A); line.Clear(); return; }
        if (line.Length == 0 && !nl) return;
        Raster(line.ToString());
        line.Clear();
    }

    // Бір жолды растрға салу: әр таңба өз ұяшығында (бағандар мәтін режиміндегідей тураланады)
    void Raster(string text)
    {
        int width = Cols >= 48 ? 576 : 384;          // 80 мм / 58 мм, 203 dpi
        int cw = width / Cols, chh = 24;             // A шрифті: 12×24
        if (big) { cw *= 2; chh *= 2; }
        int h = chh + 4;
        using var bmp = new System.Drawing.Bitmap(width, h);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
            using var f = new System.Drawing.Font("Consolas", chh * 0.8f, bold ? System.Drawing.FontStyle.Bold : System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel);
            using var sf = new System.Drawing.StringFormat(System.Drawing.StringFormat.GenericTypographic) { Alignment = System.Drawing.StringAlignment.Center };
            int n = Math.Min(text.Length, width / cw);
            int x0 = center ? (width - n * cw) / 2 : 0;
            for (int i = 0; i < n; i++)
                if (text[i] != ' ') g.DrawString(text[i].ToString(), f, System.Drawing.Brushes.Black, new System.Drawing.RectangleF(x0 + i * cw - cw, 2, cw * 3, chh + 2), sf);
        }
        int wb = width / 8;
        var data = new byte[wb * h];
        var bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, width, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var px = new byte[bd.Stride * h];
        System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length);
        bmp.UnlockBits(bd);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < width; x++)
            {
                int o = y * bd.Stride + x * 4;
                if (px[o] + px[o + 1] + px[o + 2] < 384) data[y * wb + x / 8] |= (byte)(0x80 >> (x % 8));
            }
        b.AddRange([0x1B, 0x61, 0, 0x1D, 0x76, 0x30, 0, (byte)(wb & 0xFF), (byte)(wb >> 8), (byte)(h & 0xFF), (byte)(h >> 8)]);
        b.AddRange(data);
        b.AddRange([0x1B, 0x61, (byte)(center ? 1 : 0)]);
    }

    public EscPos Sep() => Line(new string('-', Cols));
    public EscPos Pair(string left, string right)
    {
        int cols = big ? Cols / 2 : Cols;
        right = " " + right;
        if (left.Length + right.Length > cols) { Line(left); return Line(right.PadLeft(cols)); }
        return Line(left + right.PadLeft(cols - left.Length));
    }
    // Code128 штрихкоды (GS k 73), жұп сан цифрлар — C жиынымен (ықшам). Астында адам оқитын сан (HRI)
    public EscPos Code128(string digits, int height = 70)
    {
        Flush(false);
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
    public EscPos Cut() { Flush(false); b.AddRange([0x1B, 0x64, 4, 0x1D, 0x56, 0x42, 0x00]); return this; }
    public EscPos Drawer() { b.AddRange([0x1B, 0x70, 0x00, 0x19, 0xFA]); return this; }
    public byte[] Bytes() { Flush(false); return b.ToArray(); }
}
