#if DEBUG
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BerikKassa;

// Тек Debug жинақта: BERIK_SHOT=<папка> берілсе, ашық терезелердің суретін 2 секунд сайын сақтайды (UI тексеруге).
static class DebugShots
{
    public static void Start()
    {
        var dir = Environment.GetEnvironmentVariable("BERIK_SHOT");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) =>
        {
            int i = 0;
            foreach (Window w in Application.Current.Windows)
            {
                if (!w.IsVisible || w.ActualWidth < 10) continue;
                try
                {
                    var bmp = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen())
                    {
                        dc.DrawRectangle(w.Background ?? Brushes.White, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
                        if ((VisualTreeHelper.GetChildrenCount(w) > 0 ? VisualTreeHelper.GetChild(w, 0) : w.Content) is Visual v) dc.DrawRectangle(new VisualBrush(v) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
                    }
                    bmp.Render(dv);
                    var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var f = File.Create(Path.Combine(dir, $"w{i++}_{w.GetType().Name}.png"));
                    enc.Save(f);
                }
                catch { }
            }
        };
        t.Start();
    }
}
#endif
