using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BerikKassa.Core;
using BerikKassa.Data;

namespace BerikKassa.Views;

// Клиентке арналған екінші экран: тауарлар мен жиыны, төлем кезінде сома, соңында «Рақмет».
public class CustomerWindow : Window
{
    readonly Cart cart;
    readonly TextBlock big = new() { FontSize = 64, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock small = new() { FontSize = 28, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
    readonly ItemsControl list = new();

    public static CustomerWindow? Open(Cart cart)
    {
        if (Db.Get("customer_screen") != "1") return null;
        var screens = System.Windows.Forms.Screen.AllScreens;
        var s = screens.FirstOrDefault(x => !x.Primary);
        if (s == null) return null;
        var w = new CustomerWindow(cart) { Left = s.WorkingArea.Left, Top = s.WorkingArea.Top, Width = s.WorkingArea.Width, Height = s.WorkingArea.Height };
        w.Show();
        w.WindowState = WindowState.Maximized;
        return w;
    }

    CustomerWindow(Cart cart)
    {
        this.cart = cart;
        WindowStyle = WindowStyle.None; ShowInTaskbar = false; ShowActivated = false; Focusable = false;
        Style = (Style)Application.Current.FindResource("Win");
        list.ItemsSource = cart.Lines;
        list.ItemTemplate = ItemTpl();
        var top = new TextBlock { Text = Db.Get("company_name", "Berik"), FontSize = 30, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 16) };
        var grid = new DockPanel { Margin = new Thickness(40) };
        DockPanel.SetDock(top, Dock.Top); grid.Children.Add(top);
        var foot = new StackPanel(); foot.Children.Add(small); foot.Children.Add(big);
        DockPanel.SetDock(foot, Dock.Bottom); grid.Children.Add(foot);
        grid.Children.Add(new Border { Style = (Style)Application.Current.FindResource("CardBox"), Child = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden } });
        Content = grid;
        cart.PropertyChanged += (_, _) => ShowCart();
        ShowCart();
    }

    static DataTemplate ItemTpl()
    {
        var d = new FrameworkElementFactory(typeof(DockPanel));
        d.SetValue(MarginProperty, new Thickness(0, 6, 0, 6));
        var sum = new FrameworkElementFactory(typeof(TextBlock));
        sum.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("SumText"));
        sum.SetValue(DockPanel.DockProperty, Dock.Right); sum.SetValue(TextBlock.FontSizeProperty, 26.0); sum.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        var qty = new FrameworkElementFactory(typeof(TextBlock));
        qty.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("QtyText"));
        qty.SetValue(DockPanel.DockProperty, Dock.Right); qty.SetValue(TextBlock.FontSizeProperty, 22.0); qty.SetValue(MarginProperty, new Thickness(0, 0, 30, 0));
        qty.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x76, 0x7C, 0x78)));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
        name.SetValue(TextBlock.FontSizeProperty, 24.0); name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        d.AppendChild(sum); d.AppendChild(qty); d.AppendChild(name);
        return new DataTemplate { VisualTree = d };
    }

    bool thanks;
    public void ShowCart()
    {
        if (thanks && cart.Count == 0) return;
        thanks = false;
        small.Text = cart.Count > 0 ? Lng.T("Жиыны") : Lng.T("Қош келдіңіз!"); big.Text = cart.Count > 0 ? cart.TotalText : "";
    }
    public void ShowPay(long total) { small.Text = Lng.T("Төлеуге"); big.Text = Money.Fmt(total); }
    public void ShowThanks(long change) { thanks = true; small.Text = change > 0 ? Lng.T("Қайтарым ") + Money.Fmt(change) : ""; big.Text = Lng.T("Рақмет!"); }
}
