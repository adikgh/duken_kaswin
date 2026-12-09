using System.Text.Json.Nodes;
using System.Windows;
using BerikKassa.Sync;

namespace BerikKassa.Views;

public partial class SetupWindow : Window
{
    record Br(long Id, string Name);

    public SetupWindow()
    {
        InitializeComponent();
        var server = Data.Db.Get("server");
        if (server != "") Server.Text = server;
        var dev = Data.Db.Get("device_name");
        if (dev != "") DevName.Text = dev;
        Loaded += (_, _) => Code.Focus();
    }

    async void Go_Click(object sender, RoutedEventArgs e)
    {
        Err.Text = ""; Go.IsEnabled = false; Go.Content = Lng.T("Қосылуда…");
        try
        {
            long branch = Branch.SelectedItem is Br b ? b.Id : 0;
            await SyncService.Login(Server.Text, Code.Text, DevName.Text, branch);
            Data.Db.Set("device_name", DevName.Text.Trim());
            Go.Content = Lng.T("Тауарлар жүктелуде…");
            await SyncService.Pull();
            DialogResult = true;
        }
        catch (ApiError ex) when (ex.Code == "choose_branch" && ex.Body?["branches"] is JsonArray list)
        {
            Branch.ItemsSource = list.Select(x => new Br((long)double.Parse(x!["id"]!.ToString()), x["name"]!.ToString())).ToList();
            BranchBox.Visibility = Visibility.Visible;
            Err.Text = Lng.T("Точканы таңдаңыз");
        }
        catch (ApiError ex) { Err.Text = ex.Human; }
        catch (Exception ex) { Err.Text = Lng.T("Серверге қосылмады: ") + ex.Message; }
        finally { Go.IsEnabled = true; if (Go.Content is string s && s != Lng.T("Қосу")) Go.Content = Lng.T("Қосу"); }
    }
}
