using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using BerikKassa.Data;

namespace BerikKassa.Hw;

public class LabelItem
{
    public long ProductId { get; set; }
    public string Name { get; set; } = "";
    public long Price { get; set; }
    public string? Unit { get; set; }      // бөлшекпен сатылатын тауарда: «кг», «л», «м»
    public string? Code { get; set; }      // штрихкод (жоқ болса сызықсыз басылады)
    public string? Article { get; set; }
    public int Qty { get; set; } = 1;
}

// Баға жапсырмасы (этикетка): термо жапсырма принтеріне басу.
// Жапсырма бір рет суретке салынады (Draw), сосын екі жолдың бірімен кетеді:
//   drv  — Windows драйвері арқылы (PrintDocument): кез келген жапсырма принтері, өлшемі драйверде де сәйкес қойылуы керек;
//   tspl — тікелей TSPL командалары (XPrinter, TSC, Gprinter т.б.): драйвер баптауына тәуелсіз, сурет BITMAP болып кетеді (қазақ әріптері бұзылмайды).
// Баптаулар: label_printer, label_size, label_mode, label_gap, label_dpi, label_shop, label_art, label_date, label_bc.
public static class Label
{
    // кілт, ені, биіктігі, атау қарпі, баға қарпі, штрихкод сызығының биіктігі, ұсақ қаріп, жиек (мм) — админдегі /products/labels.php өлшемдерімен бірдей
    public static readonly (string Key, int W, int H, float Fn, float Fp, float Hb, float Fs, float Pad)[] Sizes =
    [
        ("58x40", 58, 40, 3.4f, 6.8f, 10f, 2.4f, 1.5f),
        ("58x30", 58, 30, 3.0f, 5.4f, 7f, 2.2f, 1.2f),
        ("43x25", 43, 25, 2.6f, 4.6f, 6f, 2.0f, 1f),
        ("40x30", 40, 30, 2.7f, 5.0f, 8f, 2.0f, 1f),
        ("30x20", 30, 20, 2.1f, 3.6f, 4.5f, 1.8f, .7f),
    ];

    public static string Printer => Db.Get("label_printer");
    public static string SizeKey { get { var k = Db.Get("label_size", "58x40"); return Sizes.Any(s => s.Key == k) ? k : "58x40"; } }
    public static bool Tspl => Db.Get("label_mode", "drv") == "tspl";
    static bool On(string k, string def) => Db.Get(k, def) == "1";

    // Тауардан жапсырма: штрихкодтардың ішінен EAN-13 барын алады, болмаса біріншісін
    public static LabelItem From(Core.Product p)
    {
        using var c = Db.Open();
        var codes = Db.Query(c, "SELECT barcode FROM barcode WHERE product_id = $p ORDER BY rowid", r => r.GetString(0), ("$p", p.Id));
        return new LabelItem
        {
            ProductId = p.Id, Name = p.Name, Price = p.Price, Unit = p.IsKg ? p.U : null, Article = p.Article,
            Code = codes.FirstOrDefault(x => Barcode.Ean(x) != null) ?? codes.FirstOrDefault(),
        };
    }

    // ---------- Сурет ----------
    // W×H нүкте, dpi — принтер айқындығы. Тек ақ-қара (термо бас сұр түсті баспайды), сондықтан тегістеу өшірулі.
    public static void Draw(Graphics g, string sizeKey, float dpi, LabelItem it)
    {
        var z = Sizes.First(s => s.Key == sizeKey);
        float mm = dpi / 25.4f;
        int W = (int)Math.Round(z.W * mm), H = (int)Math.Round(z.H * mm), pad = (int)Math.Round(z.Pad * mm);
        g.SmoothingMode = SmoothingMode.None; g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
        g.FillRectangle(Brushes.White, 0, 0, W, H);

        using var fSmall = new Font("Arial", z.Fs * mm, FontStyle.Regular, GraphicsUnit.Pixel);
        using var fName = new Font("Arial", z.Fn * mm, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fPrice = new Font("Arial", z.Fp * mm, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fUnit = new Font("Arial", z.Fp * mm * .55f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var center = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit };
        using var one = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces };
        float y = pad, inner = W - 2 * pad;

        // 1) күні (сол) және артикул (оң)
        bool date = On("label_date", "0"), art = On("label_art", "0") && !string.IsNullOrWhiteSpace(it.Article);
        if (date || art)
        {
            float h = fSmall.GetHeight(g);
            if (date) g.DrawString(Db.Local.ToString("dd.MM.yyyy"), fSmall, Brushes.Black, new RectangleF(pad, y, inner / 2, h), one);
            if (art) { using var right = new StringFormat(one) { Alignment = StringAlignment.Far }; g.DrawString(it.Article!.Trim(), fSmall, Brushes.Black, new RectangleF(pad + inner / 2, y, inner / 2, h), right); }
            y += h;
        }
        // 2) дүкен атауы
        var shop = On("label_shop", "1") ? Db.Get("company_name").Trim() : "";
        if (shop != "")
        {
            float h = fSmall.GetHeight(g);
            using var c1 = new StringFormat(one) { Alignment = StringAlignment.Center };
            g.DrawString(shop, fSmall, Brushes.Black, new RectangleF(pad, y, inner, h), c1);
            y += h;
        }

        // 3) штрихкод төменде: сызық + астында цифрлар
        float bottom = H - pad;
        var code = On("label_bc", "1") ? (it.Code ?? "").Trim() : "";
        if (code != "")
        {
            var ean = Barcode.Ean(code);
            var mods = ean != null ? Barcode.Ean13(ean) : Barcode.Code128(code);
            int mMax = Math.Max(2, (int)Math.Round(.38f * mm)), mMin = dpi < 250 ? 2 : 3; // 1 нүктелік (0.125 мм) сызықты сканер оқымайды
            int m = mods == "" ? 0 : Math.Min(mMax, W / (mods.Length + 14));
            float th = fSmall.GetHeight(g);
            if (m >= mMin)
            {
                float priceH = fPrice.GetHeight(g) * .92f, nameH = fName.GetHeight(g);
                int bh = (int)Math.Round(Math.Max(Math.Min(z.Hb, 3) * mm, Math.Min(z.Hb * mm, bottom - th - y - priceH - nameH)));
                int x0 = (W - mods.Length * m) / 2, by = (int)(bottom - th - bh);
                for (int i = 0; i < mods.Length; i++)
                {
                    if (mods[i] != '1') continue;
                    int j = i; while (j + 1 < mods.Length && mods[j + 1] == '1') j++;
                    bool guard = ean != null && (i < 3 || (i >= 45 && i < 50) || i >= 92); // EAN күзет сызықтары ұзынырақ
                    g.FillRectangle(Brushes.Black, x0 + i * m, by, (j - i + 1) * m, bh + (guard ? (int)(th * .45f) : 0));
                    i = j;
                }
                using var cc = new StringFormat(one) { Alignment = StringAlignment.Center };
                if (ean != null)
                {
                    using var rr = new StringFormat(one) { Alignment = StringAlignment.Far };
                    g.DrawString(ean.Substring(0, 1), fSmall, Brushes.Black, new RectangleF(0, bottom - th, x0 - m, th), rr);
                    g.DrawString(ean.Substring(1, 6), fSmall, Brushes.Black, new RectangleF(x0 + 3 * m, bottom - th, 42 * m, th), cc);
                    g.DrawString(ean.Substring(7, 6), fSmall, Brushes.Black, new RectangleF(x0 + 50 * m, bottom - th, 42 * m, th), cc);
                }
                else g.DrawString(code, fSmall, Brushes.Black, new RectangleF(pad, bottom - th, inner, th), cc);
                bottom = by - (int)(.4f * mm);
            }
            else
            {
                using var cc = new StringFormat(one) { Alignment = StringAlignment.Center };
                g.DrawString(code, fSmall, Brushes.Black, new RectangleF(pad, bottom - th, inner, th), cc);
                bottom -= th;
            }
        }

        // 4) атауы (сыйғанынша 1–3 жол) және бағасы: қалған орынның ортасында
        var price = it.Price.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ') + " ₸";
        var unit = string.IsNullOrWhiteSpace(it.Unit) ? "" : "/" + it.Unit!.Trim();
        float ph = fPrice.GetHeight(g) * .92f, lh = fName.GetHeight(g);
        int lines = Math.Max(1, Math.Min(3, (int)Math.Floor((bottom - y - ph) / lh)));
        var nameBox = g.MeasureString(it.Name, fName, new SizeF(inner, lines * lh + 1), center);
        float nh = Math.Min(lines * lh, (float)Math.Ceiling(nameBox.Height)), free = Math.Max(0, bottom - y - nh - ph);
        y += free / 2;
        g.DrawString(it.Name, fName, Brushes.Black, new RectangleF(pad, y, inner, nh + 1), center);
        y += nh;
        float pw = g.MeasureString(price, fPrice, 9999, one).Width, uw = unit == "" ? 0 : g.MeasureString(unit, fUnit, 9999, one).Width;
        float px = Math.Max(pad, (W - pw - uw) / 2);
        g.DrawString(price, fPrice, Brushes.Black, new PointF(px, y - fPrice.GetHeight(g) * .06f), one);
        if (unit != "") g.DrawString(unit, fUnit, Brushes.Black, new PointF(px + pw, y + fPrice.GetHeight(g) * .86f - fUnit.GetHeight(g)), one);
    }

    public static Bitmap Render(string sizeKey, int dpi, LabelItem it)
    {
        var z = Sizes.First(s => s.Key == sizeKey);
        var bmp = new Bitmap((int)Math.Round(z.W * dpi / 25.4), (int)Math.Round(z.H * dpi / 25.4), PixelFormat.Format24bppRgb);
        bmp.SetResolution(dpi, dpi);
        using var g = Graphics.FromImage(bmp);
        Draw(g, sizeKey, dpi, it);
        return bmp;
    }

    // Экрандағы алдын ала көрініс (WPF)
    public static System.Windows.Media.ImageSource Preview(string sizeKey, LabelItem it)
    {
        using var bmp = Render(sizeKey, 203, it);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;
        var img = new System.Windows.Media.Imaging.BitmapImage();
        img.BeginInit(); img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; img.StreamSource = ms; img.EndInit(); img.Freeze();
        return img;
    }

    // ---------- Басу ----------
    public static string? ToFile; // тексеру үшін: драйвер режимінде файлға басу (Microsoft Print to PDF)

    public static void Print(IList<LabelItem> items)
    {
        var pr = Printer;
        if (pr == "") throw new InvalidOperationException(Lng.T("Жапсырма принтері таңдалмаған: Мәзір → Баптаулар"));
        var list = items.Where(i => i.Qty > 0).ToList();
        if (list.Count == 0) return;
        var key = SizeKey;
        if (Tspl) { RawPrinter.Send(pr, TsplBytes(list, key)); return; }

        var z = Sizes.First(s => s.Key == key);
        var pages = list.SelectMany(i => Enumerable.Repeat(i, i.Qty)).ToList();
        int n = 0;
        using var doc = new PrintDocument();
        doc.PrinterSettings.PrinterName = pr;
        if (!doc.PrinterSettings.IsValid) throw new InvalidOperationException(Lng.T("Принтер табылмады: ") + pr);
        if (ToFile != null) { doc.PrinterSettings.PrintToFile = true; doc.PrinterSettings.PrintFileName = ToFile; }
        doc.PrintController = new StandardPrintController(); // «Басылып жатыр» терезесі шықпайды
        doc.DocumentName = Lng.T("Berik жапсырма");
        doc.DefaultPageSettings.PaperSize = new PaperSize("Berik " + key, (int)Math.Round(z.W / 25.4 * 100), (int)Math.Round(z.H / 25.4 * 100));
        doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        doc.DefaultPageSettings.Landscape = false;
        doc.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            float dx = g.DpiX, dy = g.DpiY;
            g.PageUnit = GraphicsUnit.Pixel;
            g.TranslateTransform(-e.PageSettings.HardMarginX * dx / 100f, -e.PageSettings.HardMarginY * dy / 100f); // басылмайтын жиекті есепке алу
            Draw(g, key, dx, pages[n]);
            e.HasMorePages = ++n < pages.Count;
        };
        doc.Print();
    }

    // TSPL: әр жапсырма 1-биттік BITMAP (0 = қара нүкте), PRINT 1,n — n дана
    public static byte[] TsplBytes(IList<LabelItem> items, string sizeKey)
    {
        var z = Sizes.First(s => s.Key == sizeKey);
        int dpi = Db.Get("label_dpi", "203") == "300" ? 300 : 203;
        var gap = Db.Get("label_gap", "2");
        if (gap != "0" && gap != "2" && gap != "3") gap = "2";
        var o = new List<byte>();
        void A(string s) => o.AddRange(System.Text.Encoding.ASCII.GetBytes(s));
        foreach (var it in items)
        {
            using var bmp = Render(sizeKey, dpi, it);
            int w = bmp.Width, h = bmp.Height, wb = (w + 7) / 8;
            var bits = new byte[wb * h];
            for (int i = 0; i < bits.Length; i++) bits[i] = 0xFF;
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[d.Stride];
                for (int y = 0; y < h; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, d.Stride);
                    for (int x = 0; x < w; x++)
                        if (row[x * 3] + row[x * 3 + 1] + row[x * 3 + 2] < 384) bits[y * wb + x / 8] &= (byte)~(0x80 >> (x % 8));
                }
            }
            finally { bmp.UnlockBits(d); }
            A($"SIZE {z.W} mm,{z.H} mm\r\nGAP {gap} mm,0 mm\r\nDIRECTION 1\r\nCLS\r\nBITMAP 0,0,{wb},{h},0,");
            o.AddRange(bits);
            A($"\r\nPRINT 1,{Math.Max(1, Math.Min(500, it.Qty))}\r\n");
        }
        return o.ToArray();
    }
}
