using BerikKassa.Data;
using Microsoft.Data.Sqlite;

namespace BerikKassa.Core;

// Чек коды (API.md «Чек коды»): 14 цифр = 9 + ЖЖААКК (жұмыс күні 06:00–06:00) + КК (касса нөмірі, серверден бір рет) + СССС (осы кассаның сол күнгі реті) + Luhn.
// Касса интернетсіз өзі береді; сервер push кезінде тексеріп, қажет болса басқасын қайтарады (rcodes).
public static class RCode
{
    // Касса нөмірі (01–99), серверден: login / catalog branch / push жауабында kassa_no. 0 — әлі жоқ
    public static int KassaNo => int.TryParse(Db.Get("kassa_no"), out var n) ? n : 0;

    public static int Luhn(string d13)
    {
        int sum = 0; bool dbl = true;
        for (int i = d13.Length - 1; i >= 0; i--)
        {
            int x = d13[i] - '0';
            if (dbl) { x *= 2; if (x > 9) x -= 9; }
            sum += x; dbl = !dbl;
        }
        return (10 - sum % 10) % 10;
    }

    public static bool Ok(string? s) => s is { Length: 14 } && s[0] == '9' && s.All(char.IsDigit) && Luhn(s.Substring(0, 13)) == s[13] - '0';

    // «№ 07-0042»
    public static string Short(string? s) => Ok(s) ? s!.Substring(7, 2) + "-" + s.Substring(9, 4) : "";

    // Жаңа сатылымға код (транзакция ішінде). Касса нөмірі белгісіз болса null — сервер өзі береді
    public static string? Next(SqliteConnection c, DateTime dt)
    {
        var kk = KassaNo;
        if (kk is < 1 or > 99) return null;
        var pre = "9" + dt.AddHours(-6).ToString("yyMMdd") + kk.ToString("00");
        var last = Db.Scalar(c, "SELECT max(substr(rcode, 10, 4)) FROM sale WHERE rcode LIKE $p", ("$p", pre + "%"))?.ToString();
        var seq = (int.TryParse(last, out var l) ? l : 0) + 1;
        if (seq > 9999) return null;
        var d13 = pre + seq.ToString("0000");
        return d13 + Luhn(d13);
    }
}
