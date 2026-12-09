global using Lng = BerikKassa.Core.Lng;
using System.IO;
using System.Text.Json;
using System.Windows.Markup;
using BerikKassa.Data;

namespace BerikKassa.Core;

// Интерфейс тілі (веб-кассадағыдай: kz — негізгі, ru, en, uz, ky). Кілт — қазақша мәтіннің өзі:
// Lng.T("Сақтау") → орысшада «Сохранить». Аударма Lang/<тіл>.json ішінде (программаға кіріктірілген).
// Тіл ауысса программа қайта ашылады (L.Switch).
public static class Lng
{
    public static readonly (string Key, string Name)[] Langs = [("kz", "Қазақша"), ("ru", "Русский"), ("en", "English"), ("uz", "O‘zbekcha"), ("ky", "Кыргызча")];

    static Dictionary<string, string>? words;
    static string? lang;
#if DEBUG
    static readonly HashSet<string> missing = [];
#endif

    public static string Lang => lang ??= Load();

    static string Load()
    {
        var l = Db.Get("ui_lang", "kz");
#if DEBUG
        if (Environment.GetEnvironmentVariable("BERIK_LANG") is { Length: > 0 } dl) l = dl; // тексеру: базаға жазбай тіл
#endif
        if (!Langs.Any(x => x.Key == l)) l = "kz";
        if (l != "kz")
        {
            try
            {
                using var s = typeof(Lng).Assembly.GetManifestResourceStream("BerikKassa.Lang." + l + ".json");
                if (s != null) words = JsonSerializer.Deserialize<Dictionary<string, string>>(s);
            }
            catch { words = null; }
        }
        return l;
    }

    public static string T(string kz)
    {
        if (Lang == "kz" || words == null) return kz;
        if (words.TryGetValue(kz, out var v)) return v;
#if DEBUG
        lock (missing) if (missing.Add(kz)) try { File.AppendAllText(Path.Combine(Db.Dir, "lang-missing.txt"), JsonSerializer.Serialize(kz) + "\n"); } catch { }
#endif
        return kz;
    }

    public static string F(string kz, params object?[] a) => string.Format(T(kz), a);

    // Тілді сақтап, программаны қайта ашу (себет сақталады: MainWindow жабылғанда кейінге қалдырады)
    public static void Switch(string to)
    {
        if (to == Lang) return;
        Db.Set("ui_lang", to);
        var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName;
        System.Diagnostics.Process.Start(exe, "--wait " + System.Diagnostics.Process.GetCurrentProcess().Id);
        System.Windows.Application.Current.Shutdown();
    }
}

// XAML: Text="{l:T 'Сақтау'}"
[MarkupExtensionReturnType(typeof(string))]
public class TExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;
    public override object ProvideValue(IServiceProvider sp) => Lng.T(Key);
}
