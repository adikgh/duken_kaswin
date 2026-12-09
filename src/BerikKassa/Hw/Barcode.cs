namespace BerikKassa.Hw;

// Штрихкод сызықтары: EAN-13 (12 цифр болса UPC-A) және Code 128. Нәтиже — модульдер жолы ('1' қара, '0' ақ) не "" (сызуға келмейді).
// Сервердегі config/barcode.php (bc::ean13, bc::code128) ережесімен бірдей.
public static class Barcode
{
    static readonly string[] L = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
    static readonly string[] Par = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLL", "LGLGGL", "LGGLGL"];

    public static int Check13(string d12)
    {
        int s = 0;
        for (int i = 0; i < 12; i++) s += (d12[i] - '0') * (i % 2 == 1 ? 3 : 1);
        return (10 - s % 10) % 10;
    }

    // Толық 13 цифр (тексеру саны дұрыс) не null
    public static string? Ean(string? code)
    {
        code = (code ?? "").Trim();
        if (code.Length == 12) code = "0" + code;
        if (code.Length != 13 || !code.All(c => c >= '0' && c <= '9') || code[12] - '0' != Check13(code)) return null;
        return code;
    }

    public static string Ean13(string? code)
    {
        var c = Ean(code);
        if (c == null) return "";
        var sb = new System.Text.StringBuilder("101");
        var par = Par[c[0] - '0'];
        for (int i = 1; i <= 6; i++)
        {
            var l = L[c[i] - '0'];
            sb.Append(par[i - 1] == 'L' ? l : new string(l.Select(x => x == '0' ? '1' : '0').Reverse().ToArray())); // G = R-дің айнасы
        }
        sb.Append("01010");
        for (int i = 7; i <= 12; i++) sb.Append(new string(L[c[i] - '0'].Select(x => x == '0' ? '1' : '0').ToArray())); // R = L-дің керісі
        return sb.Append("101").ToString();
    }

    static readonly string[] P128 = ("212222 222122 222221 121223 121322 131222 122213 122312 132212 221213 221312 231212 112232 122132 122231 113222 123122 123221 223211 221132 221231 213212 223112 312131 311222 321122 321221 312212 322112 322211 212123 212321 232121 111323 131123 131321 112313 132113 132311 211313 231113 231311 112133 112331 132131 113123 113321 133121 313121 211331 231131 213113 213311 213131 311123 311321 331121 312113 312311 332111 314111 221411 431111 111224 111422 121124 121421 141122 141221 112214 112412 122114 122411 142112 142211 241211 221114 413111 241112 134111 111242 121142 121241 114212 124112 124211 411212 421112 421211 212141 214121 412121 111143 111341 131141 114113 114311 411113 411311 113141 114131 311141 411131 211412 211214 211232 2331112").Split(' ');

    // Тек цифр болса C жиыны (екі цифр = бір таңба), әйтпесе B. ASCII 32..126, 32 таңбаға дейін.
    public static string Code128(string? code)
    {
        code = code ?? "";
        if (code.Length < 1 || code.Length > 32 || code.Any(c => c < 32 || c > 126)) return "";
        var v = new List<int>();
        if (code.Length >= 4 && code.All(char.IsDigit))
        {
            v.Add(105);
            for (int i = 0; i + 1 < code.Length; i += 2) v.Add((code[i] - '0') * 10 + (code[i + 1] - '0'));
            if (code.Length % 2 == 1) { v.Add(100); v.Add(code[code.Length - 1] - 32); }
        }
        else
        {
            v.Add(104);
            foreach (var c in code) v.Add(c - 32);
        }
        int s = v[0];
        for (int i = 1; i < v.Count; i++) s += v[i] * i;
        v.Add(s % 103); v.Add(106);
        var sb = new System.Text.StringBuilder();
        foreach (var x in v)
            for (int k = 0; k < P128[x].Length; k++) sb.Append(k % 2 == 0 ? '1' : '0', P128[x][k] - '0');
        return sb.ToString();
    }
}
