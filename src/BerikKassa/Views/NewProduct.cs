using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BerikKassa.Core;
using BerikKassa.Data;
using BerikKassa.Sync;

namespace BerikKassa.Views;

// «+ Тауар қосу»: кассадан жаңа тауар (api/sync/product_add.php). Кез келген кассир қоса алады, PIN керек емес.
// Тауарды кассадан өшіру жоқ. Штрихкод бос болса, сервер EAN-13 жасайды.
public static class NewProduct
{
    static T R<T>(string k) => (T)Application.Current.FindResource(k);

    // Жаңа (не штрихкоды бұрыннан бар) тауар: жергілікті базаға жазылған, себетке қосуға дайын
    public static Product? Show(Window owner, long catId, string? barcode = null)
    {
        var cats = Store.Catalogs();
        if (cats.Count == 0) { Ask.Toast(owner, Lng.T("Санат жоқ: алдымен синхрондаңыз")); return null; }
        if (!cats.Any(c => c.Id == catId)) catId = cats[0].Id;

        var name = new TextBox { Style = R<Style>("FormField") };
        var price = new TextBox { Style = R<Style>("FormField"), FontSize = 22 };
        var code = new TextBox { Style = R<Style>("FormField"), Text = barcode ?? "" };
        NumInput.Only(price, "int"); NumInput.Only(code, "int");
        System.Windows.Automation.AutomationProperties.SetAutomationId(name, "NpName");
        System.Windows.Automation.AutomationProperties.SetAutomationId(price, "NpPrice");
        System.Windows.Automation.AutomationProperties.SetAutomationId(code, "NpCode");

        var units = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, -8, 0) };
        foreach (var (k, t) in new[] { ("", Lng.T("Дана")), ("kg", Lng.T("Кг")), ("l", Lng.T("Литр")), ("m", Lng.T("Метр")) })
            units.Children.Add(new RadioButton { Style = R<Style>("Seg"), Padding = new Thickness(4, 0, 4, 0), GroupName = "npu", Tag = k, Content = t, IsChecked = k == "" });

        var catBtn = new Button { Style = R<Style>("GrayBtn"), Height = 56, HorizontalContentAlignment = HorizontalAlignment.Left };
        void CatText() => catBtn.Content = cats.First(c => c.Id == catId).Name;
        CatText();

        var err = new TextBlock { Foreground = R<System.Windows.Media.Brush>("Red"), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        var body = new StackPanel();
        body.Children.Add(Ask.Label(Lng.T("Атауы")));
        body.Children.Add(name);
        body.Children.Add(Ask.Label(Lng.T("Бағасы, ₸"), 14));
        body.Children.Add(price);
        body.Children.Add(Ask.Label(Lng.T("Өлшем бірлігі"), 14));
        body.Children.Add(units);
        body.Children.Add(Ask.Label(Lng.T("Санаты"), 6));
        body.Children.Add(catBtn);
        body.Children.Add(Ask.Label(Lng.T("Штрихкод: сканерлеңіз не бос қалдырыңыз, касса өзі жасайды"), 14));
        body.Children.Add(code);
        body.Children.Add(err);

        Window w = null!;
        Product? result = null;
        Button ok = null!;
        ok = Ask.Ok(Lng.T("Қосу және себетке салу"), async () =>
        {
            err.Text = "";
            var n = System.Text.RegularExpressions.Regex.Replace(name.Text.Trim(), @"\s+", " ");
            long p = Money.Parse(price.Text);
            if (n.Length < 2) { err.Text = Lng.T("Атауын жазыңыз"); name.Focus(); return; }
            if (p <= 0 || p > 100000000) { err.Text = Lng.T("Бағасын жазыңыз"); price.Focus(); return; }
            var unit = units.Children.OfType<RadioButton>().First(r => r.IsChecked == true).Tag as string ?? "";
            var bc = code.Text.Trim();
            ok.IsEnabled = false;
            try
            {
                var j = await Api.Call("product_add.php", new { api = 3, name = n.Length > 120 ? n.Substring(0, 120) : n, price = p, unit, catalog_id = catId, barcode = bc });
                result = Save(j["product"]!, j["barcode"]?.ToString());
                w.DialogResult = true;
            }
            catch (ApiError ex) when (ex.Code == "dup_barcode")
            {
                var ex2 = ex.Body?["product"];
                if (ex2 != null && Ask.Confirm(w, Lng.T("Штрихкод бұрыннан бар"), Lng.T("Бұл штрихкод «") + ex2["name_kz"] + Lng.T("» тауарында тұр.\nСол тауарды себетке саласыз ба?"), Lng.T("Иә, себетке")))
                { result = Save(ex2, bc); w.DialogResult = true; }
                else err.Text = Lng.T("Бұл штрихкод басқа тауарда тұр");
            }
            catch (ApiError ex)
            {
                err.Text = ex.Code switch
                {
                    "name" => Lng.T("Атауы қате"), "price" => Lng.T("Бағасы қате"), "unit" => Lng.T("Өлшем бірлігі қате"), "catalog" => Lng.T("Санат табылмады: синхрондаңыз"),
                    "barcode" => Lng.T("Штрихкод қате"), "too_many" => Lng.T("Тым жиі: бір минуттан кейін қайталаңыз"), _ => ex.Human,
                };
            }
            catch { err.Text = Lng.T("Желі жоқ: жаңа тауар тек интернет бар кезде қосылады"); }
            finally { ok.IsEnabled = true; }
        });
        body.Children.Add(ok);
        w = Ask.Shell(owner, Lng.T("Жаңа тауар"), body, 460);
        catBtn.Click += (_, _) =>
        {
            var i = Ask.Choose(w, Lng.T("Санат"), cats.Select(c => c.Name).ToList(), Lng.T("Таңдау"));
            if (i >= 0) { catId = cats[i].Id; CatText(); }
        };
        w.Loaded += (_, _) => name.Focus();
        return w.ShowDialog() == true ? result : null;
    }

    // Серверден келген тауарды жергілікті базаға жазып, Product ретінде қайтарамыз
    static Product? Save(JsonNode p, string? barcode)
    {
        using (var c = Db.Open())
        {
            SyncService.SaveProduct(c, p);
            if (!string.IsNullOrEmpty(barcode))
                Db.Exec(c, "INSERT OR REPLACE INTO barcode (barcode, product_id) VALUES ($b, $p)", ("$b", barcode), ("$p", Money.Parse(p["id"]?.ToString())));
        }
        var id = Money.Parse(p["id"]?.ToString());
        return Store.ProductById(id);
    }
}
