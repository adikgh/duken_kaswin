using System.Windows.Input;
using System.Windows.Media;
using System.Net;
using System.Windows;
using System.Windows.Threading;
using BerikKassa.Data;
using BerikKassa.Sync;
using BerikKassa.Views;

namespace BerikKassa;

public partial class App : Application
{
    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try { Directory.CreateDirectory(Db.Dir); File.AppendAllText(Path.Combine(Db.Dir, "error.log"), $"{DateTime.Now:s} {e.ExceptionObject}\n\n"); } catch { }
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Windows 7-де TLS 1.2 әдепкі қосулы емес
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        DispatcherUnhandledException += OnError;
        Core.Look.Init(); Core.Hover.Init(); Core.Dim.Init(); Core.Motion.Init();
        // Berik диалогтары: × батырмасы (ApplicationCommands.Close) және тақырыптан сүйреу
        CommandManager.RegisterClassCommandBinding(typeof(Window), new CommandBinding(ApplicationCommands.Close, (s, _) => ((Window)s).Close()));
        EventManager.RegisterClassHandler(typeof(Window), UIElement.MouseLeftButtonDownEvent, new MouseButtonEventHandler((s, a) =>
        {
            for (var d = a.OriginalSource as DependencyObject; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : null)
                if (d is FrameworkElement { Tag: "drag" }) { try { ((Window)s).DragMove(); } catch { } return; }
        }));

        // Тіл ауысқанда: ескі дана жабылғанша күтеміз
        var wi = Array.IndexOf(e.Args, "--wait");
        if (wi >= 0 && wi + 1 < e.Args.Length && int.TryParse(e.Args[wi + 1], out var wpid))
            try { System.Diagnostics.Process.GetProcessById(wpid).WaitForExit(15000); } catch { }

        // Бір кассада бір ғана программа
        mutex = new Mutex(true, "BerikKassa.Single", out var first);
#if DEBUG
        if (Environment.GetEnvironmentVariable("BERIK_SHOT") != null) first = true; // скрин үшін екінші дана
#endif
        if (!first) { MessageBox.Show(Lng.T("Касса программасы ашық тұр.")); Shutdown(); return; }

        Core.Splash.Show();
        Db.Init();
        Core.Splash.Status(Lng.T("Дайындалуда…"));
#if DEBUG
        // Тексеру: осы нұсқа «бұзық» болып, бірден жабылады (жаңартудың кері қайтуын сынау)
        if (Environment.GetEnvironmentVariable("BERIK_CRASH_VER") == Api.Ver) { Environment.Exit(3); return; }
        DebugShots.Start();
#endif
        if (Db.Get("token").Length != 64)
        {
            if (new SetupWindow().ShowDialog() != true) { Shutdown(); return; }
        }
        SyncService.Start();
        // Жүктеліп қойған жаңа нұсқа болса — кассир кірмей тұрып орнатамыз
        if (Updater.PendingAtStart()) return;
        Updater.Start();
        // Жаңа нұсқа сәтті ашылды: орнатушы скрипт осы белгіні күтеді (болмаса ескі нұсқаны қайтарады)
        var ok = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        ok.Tick += (_, _) => { ok.Stop(); Updater.MarkHealthy(); };
        ok.Start();
        Lock();
    }

    Mutex? mutex;

    // Кассирдің PIN-мен кіруі; MainWindow жабылса не «Бұғаттау» басылса қайта шақырылады
    public static void Lock()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("BERIK_PIN") is { } dp && Core.Store.StaffByPin(dp) is { } dw) { Core.Points.Use(Core.Points.For(dw).FirstOrDefault()); new MainWindow(dw).Show(); return; }
#endif
        Core.Splash.Show();
        var pin = new PinWindow();
        if (pin.ShowDialog() != true || pin.Who == null) { Current.Shutdown(); return; }
        var main = new MainWindow(pin.Who);
        Core.Splash.Hand(main);
        main.Show();
    }

    void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try { File.AppendAllText(Path.Combine(Db.Dir, "error.log"), $"{DateTime.Now:s} {e.Exception}\n\n"); } catch { }
        MessageBox.Show(Lng.T("Қате: ") + e.Exception.Message, "Berik Duken", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
