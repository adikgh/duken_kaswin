using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using BerikKassa.Data;

namespace BerikKassa.Sync;

// Кассаның өзі жаңаруы (API.md «app.php»).
// 1) Іске қосылғанда және 30 минут сайын серверден соңғы нұсқаны сұрайды.
// 2) Жаңасы болса фонда жүктейді (жолақ көрінеді), sha256 тексереді, ProgramData\BerikKassa\update\<ver>\ ішіне ашады.
// 3) Касса бос кезде (себет бос, 2 минут ешкім баспаған) не келесі іске қосылғанда орнатады:
//    сыртқы скрипт программа жабылғанын күтеді, ескі файлдарды backup-қа көшіреді, жаңасын салады, жаңа нұсқаны ашады.
//    Жаңа нұсқа 60 секундта «дұрыс ашылдым» белгісін жазбаса — скрипт ескі нұсқаны қайтарады.
// Деректер (kassa.db) ProgramData-да, оларға тимейді.
public static class Updater
{
    public enum St { Idle, Downloading, Ready, Installing, Failed }
    public static St State { get; private set; }
    public static string Ver { get; private set; } = "";   // жаңа нұсқа
    public static double Progress { get; private set; }     // 0..1
    public static string? Error { get; private set; }
    public static event Action? Changed;

    static string Dir => Path.Combine(Db.Dir, "update");
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(20) };
    static bool busy;
    static System.Threading.Timer? timer;

    static void Set(St s) { State = s; Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke()); }

    public static void Start()
    {
        // Алдыңғы жаңарту нәтижесі
        try
        {
            Directory.CreateDirectory(Dir);
            var args = Environment.GetCommandLineArgs();
            var i = Array.IndexOf(args, "--updated");
            if (i >= 0) Db.Set("update_done", Api.Ver);
            Clean();
            i = Array.IndexOf(args, "--update-failed");
            if (i >= 0 && i + 1 < args.Length) { Db.Set("update_skip", args[i + 1]); Error = Lng.T("Жаңа нұсқа ") + args[i + 1] + Lng.T(" ашылмады, бұрынғы нұсқа қайтарылды"); }
        }
        catch { }
        timer = new System.Threading.Timer(_ => _ = Check(), null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(30));
    }

    // Іске қосылғанда: бұрын жүктелген, осыдан жаңа нұсқа дайын тұрса — бірден орнату
    public static bool PendingAtStart()
    {
        try
        {
            // Жаңарудан кейінгі ашылу (сәтті не қайтарылған) қайта жаңартпайды — шексіз айналымға түспеу үшін
            var args = Environment.GetCommandLineArgs();
            if (!Directory.Exists(Dir) || args.Contains("--update-failed") || args.Contains("--updated")) return false;
            var best = Directory.GetDirectories(Dir).Select(Path.GetFileName)
                .Where(v => Newer(v!, Api.Ver) && v != Db.Get("update_skip") && File.Exists(Path.Combine(Dir, v!, ".ok")) && ExeIs(Path.Combine(Dir, v!), v!))
                .OrderByDescending(v => Version.Parse(v!)).FirstOrDefault();
            if (best == null) return false;
            Ver = best; State = St.Ready;
            return Apply();
        }
        catch { return false; }
    }

    // Жаңа нұсқа дұрыс ашылды: скрипт күтіп тұрған белгі
    public static void MarkHealthy()
    {
        try { File.WriteAllText(Path.Combine(Dir, "ok-" + Api.Ver), DateTime.Now.ToString("s")); } catch { }
    }

    // Ашылған архивтегі exe шынымен сол нұсқа ма
    static bool ExeIs(string target, string ver)
    {
        try
        {
            var f = Path.Combine(target, "app", "BerikDuken.exe");
            return File.Exists(f) && (FileVersionInfo.GetVersionInfo(f).ProductVersion ?? "").Split('+')[0] == ver;
        }
        catch { return false; }
    }

    // Сәтті жаңарғаннан кейін: ескі жүктемелерді тазалау (backup қалады — келесі жаңартуға дейін)
    static void Clean()
    {
        try
        {
            foreach (var d in Directory.GetDirectories(Dir))
                if (Version.TryParse(Path.GetFileName(d), out var v) && !Newer(v.ToString(), Api.Ver)) Directory.Delete(d, true);
            foreach (var f in Directory.GetFiles(Dir, "*.zip*")) File.Delete(f);
            foreach (var f in Directory.GetFiles(Dir, "ok-*")) if (f != Path.Combine(Dir, "ok-" + Api.Ver)) File.Delete(f);
        }
        catch { }
    }

    static bool Newer(string a, string b) => Version.TryParse(a, out var x) && Version.TryParse(b, out var y) && x > y;

    public static async Task Check()
    {
        if (busy || State is St.Ready or St.Installing) return;
        busy = true;
        try
        {
            var j = await Api.Call("app.php", new { });
            var l = j["latest"];
            var ver = l?["ver"]?.ToString() ?? "";
            if (l == null || !Newer(ver, Api.Ver) || ver == Db.Get("update_skip")) return;
            var target = Path.Combine(Dir, ver);
            if (File.Exists(Path.Combine(target, ".ok")) && ExeIs(target, ver)) { Ver = ver; Set(St.Ready); return; }

            Ver = ver; Progress = 0; Error = null; Set(St.Downloading);
            var zip = Path.Combine(Dir, "BerikDuken-" + ver + ".zip");
            var req = new HttpRequestMessage(HttpMethod.Get, Api.Server + "/api/sync/" + (l["url"]?.ToString() ?? "app.php?get=" + ver));
            req.Headers.Add("X-Device-Token", Api.Token); req.Headers.Add("X-App-Ver", Api.Ver);
            using (var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!res.IsSuccessStatusCode) throw new Exception(Lng.T("жүктеу қатесі ") + (int)res.StatusCode);
                var total = res.Content.Headers.ContentLength ?? (long?)l["size"]?.GetValue<long>() ?? 0;
                using var src = await res.Content.ReadAsStreamAsync();
                using var dst = File.Create(zip + ".part");
                var buf = new byte[81920]; long got = 0; int n; var last = DateTime.MinValue;
                while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                {
                    await dst.WriteAsync(buf, 0, n); got += n;
                    if (total > 0 && (DateTime.Now - last).TotalMilliseconds > 200) { Progress = Math.Min(1, (double)got / total); last = DateTime.Now; Set(St.Downloading); }
                }
            }
            // Тұтастығы
            var want = l["sha256"]?.ToString()?.ToLowerInvariant() ?? "";
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(zip + ".part"))
            {
                var got = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (want.Length != 64 || got != want) throw new Exception(Lng.T("файл бүлінген (sha256)"));
            }
            if (File.Exists(zip)) File.Delete(zip);
            File.Move(zip + ".part", zip);
            // Ашу: тек app/ ішіндегілер
            if (Directory.Exists(target)) Directory.Delete(target, true);
            using (var a = ZipFile.OpenRead(zip))
                foreach (var e in a.Entries)
                {
                    var name = e.FullName.Replace('\\', '/');
                    if (!name.StartsWith("app/") || name.EndsWith("/") || name.Contains("..")) continue;
                    var p = Path.Combine(target, name.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                    e.ExtractToFile(p, true);
                }
            if (!ExeIs(target, ver)) throw new Exception(Lng.T("архивтегі BerikDuken.exe нұсқасы ") + ver + Lng.T(" емес"));
            File.WriteAllText(Path.Combine(target, ".ok"), ver);
            File.Delete(zip);
            Progress = 1; Set(St.Ready);
        }
        catch (ApiError e) when (e.Status == 404) { } // серверде app.php әлі жоқ
        catch (Exception e) { if (State == St.Downloading) { Error = Lng.T("Жаңарту жүктелмеді: ") + e.Message; Set(St.Failed); } }
        finally { busy = false; }
    }

    // Орнату: скриптті іске қосып, программаны жабады. Себетті шақырушы бұрын сақтайды (MainWindow.Closing)
    public static bool Apply()
    {
        if (State != St.Ready) return false;
        try
        {
            var src = Path.Combine(Dir, Ver, "app");
            var inst = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            var backup = Path.Combine(Dir, "backup");
            var script = Path.Combine(Dir, "apply.ps1");
            File.WriteAllText(script, Script, new System.Text.UTF8Encoding(true));
            var exe = Path.GetFileName(Process.GetCurrentProcess().MainModule!.FileName);
            string Q(string s) => "\"" + s + "\"";
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File {Q(script)} -ProcId {Process.GetCurrentProcess().Id} -Src {Q(src)} -Inst {Q(inst)} -Backup {Q(backup)} -Exe {Q(exe)} -NewVer {Ver} -OldVer {Api.Ver} -Marker {Q(Path.Combine(Dir, "ok-" + Ver))}")
            { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(psi);
            Set(St.Installing);
            Application.Current.Shutdown();
            return true;
        }
        catch (Exception e) { Error = Lng.T("Жаңарту орнатылмады: ") + e.Message; Set(St.Failed); return false; }
    }

    // Сыртқы орнатушы (PowerShell 5.1, Windows 7 SP1+). Лог: update\update.log
    const string Script = """
        param([int]$ProcId, [string]$Src, [string]$Inst, [string]$Backup, [string]$Exe, [string]$NewVer, [string]$OldVer, [string]$Marker)
        $log = Join-Path (Split-Path $Backup) 'update.log'
        function L($m) { Add-Content -Path $log -Value ((Get-Date).ToString('s') + ' ' + $m) -Encoding UTF8 }
        L "start $OldVer -> $NewVer ($Inst)"
        try { Wait-Process -Id $ProcId -Timeout 40 -ErrorAction Stop } catch { }
        Get-Process -Id $ProcId -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Milliseconds 800
        function Restore($why) {
          L "rollback: $why"
          robocopy $Backup $Inst /MIR /R:3 /W:1 /NFL /NDL /NJH /NJS | Out-Null
          Start-Process (Join-Path $Inst $Exe) -ArgumentList '--update-failed', $NewVer -WorkingDirectory $Inst
          exit 1
        }
        if (Test-Path $Backup) { Remove-Item $Backup -Recurse -Force -ErrorAction SilentlyContinue }
        robocopy $Inst $Backup /MIR /R:3 /W:1 /NFL /NDL /NJH /NJS | Out-Null
        if ($LASTEXITCODE -ge 8) { L "backup failed $LASTEXITCODE"; Start-Process (Join-Path $Inst $Exe) -WorkingDirectory $Inst; exit 1 }
        robocopy $Src $Inst /E /R:5 /W:1 /NFL /NDL /NJH /NJS | Out-Null
        if ($LASTEXITCODE -ge 8) { Restore "copy failed $LASTEXITCODE" }
        Remove-Item $Marker -ErrorAction SilentlyContinue
        try { $p = Start-Process (Join-Path $Inst $Exe) -ArgumentList '--updated' -WorkingDirectory $Inst -PassThru -ErrorAction Stop } catch { Restore "start failed: $_" }
        for ($i = 0; $i -lt 90; $i++) {
          Start-Sleep -Seconds 1
          if (Test-Path $Marker) { L "ok $NewVer"; exit 0 }
          if ($p.HasExited) { Restore "new version exited (code $($p.ExitCode))" }
        }
        Get-Process -Id $p.Id -ErrorAction SilentlyContinue | Stop-Process -Force
        Restore "no health mark in 90 s"
        """;
}
