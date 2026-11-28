using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;

namespace ReleasePublisher;

public partial class MainWindow : Window
{
    private const string PackId = "CAN-Tester";
    private const string MainExe = "CanReaderFD.exe";
    private const string PackTitle = "CAN-Tester by tomoff";
    private const string PackAuthors = "tomoff";

    private readonly string _repoRoot;
    private readonly string _appCsproj;
    private readonly string _publishDir;
    private readonly string _releasesDir;

    public MainWindow()
    {
        InitializeComponent();
        _repoRoot = FindRepoRoot();
        _appCsproj = Path.Combine(_repoRoot, "src", "CanReaderFD.App", "CanReaderFD.App.csproj");
        _publishDir = Path.Combine(_repoRoot, "publish");
        _releasesDir = Path.Combine(_repoRoot, "releases");

        string cur = ReadCurrentVersion();
        CurrentVersionText.Text = cur;
        VersionBox.Text = BumpPatch(cur);
    }

    // ---------- akcje ----------

    private async void Build_Click(object sender, RoutedEventArgs e) => await RunPipeline(publishToGithub: false);
    private async void Publish_Click(object sender, RoutedEventArgs e) => await RunPipeline(publishToGithub: true);

    private async Task RunPipeline(bool publishToGithub)
    {
        string ver = VersionBox.Text.Trim();
        if (!Regex.IsMatch(ver, @"^\d+\.\d+\.\d+$"))
        {
            MessageBox.Show(this, "Wersja musi być w formacie X.Y.Z (np. 0.1.2).", PackTitle,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string repoUrl = RepoBox.Text.Trim();
        string token = TokenBox.Password.Length > 0
            ? TokenBox.Password
            : Environment.GetEnvironmentVariable("GITHUB_TOKEN") ?? "";

        if (publishToGithub)
        {
            if (repoUrl.Contains("TOMOFF", StringComparison.OrdinalIgnoreCase) || !repoUrl.StartsWith("http"))
            {
                MessageBox.Show(this, "Podaj prawidłowy adres repo GitHub.", PackTitle,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(token))
            {
                MessageBox.Show(this, "Do wysyłki na GitHub potrzebny jest token (PAT) — wpisz go lub ustaw zmienną GITHUB_TOKEN.",
                    PackTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        SetBusy(true);
        LogBox.Clear();
        string vpk = FindVpk();
        try
        {
            Log($"== Wydanie {ver} ==  (repo root: {_repoRoot})\n");

            PatchVersion(_appCsproj, ver);
            Log($"[1/4] Ustawiono <Version>{ver}</Version> w csproj.\n");

            if (publishToGithub)
            {
                Status("Pobieram poprzednie wydania (dla delt)...");
                Log("[2/4] vpk download github (poprzednie wydania do delt)...");
                // pierwszy raz moze nie byc zadnych wydan - to nie blad krytyczny
                await Run(vpk, $"download github --repoUrl \"{repoUrl}\" --token \"{token}\" -o \"{_releasesDir}\"",
                    tolerateFailure: true);
            }

            Status("Publikuję aplikację (self-contained win-x64)...");
            Log("\n[2/4] dotnet publish...");
            int pub = await Run("dotnet",
                $"publish \"{_appCsproj}\" -c Release -r win-x64 --self-contained true -o \"{_publishDir}\" -nologo");
            if (pub != 0) { Fail("dotnet publish zwrócił błąd."); return; }

            Status("Pakuję instalator (Velopack)...");
            Log("\n[3/4] vpk pack...");
            int pack = await Run(vpk,
                $"pack --packId {PackId} --packVersion {ver} --packDir \"{_publishDir}\" --mainExe {MainExe} " +
                $"--packTitle \"{PackTitle}\" --packAuthors {PackAuthors} --runtime win-x64 -o \"{_releasesDir}\"");
            if (pack != 0) { Fail("vpk pack zwrócił błąd."); return; }

            if (publishToGithub)
            {
                Status("Wysyłam wydanie na GitHub...");
                Log("\n[4/4] vpk upload github...");
                int up = await Run(vpk,
                    $"upload github --repoUrl \"{repoUrl}\" --token \"{token}\" --publish " +
                    $"--releaseName \"{PackTitle} {ver}\" --tag v{ver} -o \"{_releasesDir}\"");
                if (up != 0) { Fail("vpk upload github zwrócił błąd."); return; }
                Log($"\nGOTOWE. Wydanie {ver} opublikowane na {repoUrl}.");
                Status($"Opublikowano {ver} na GitHub.");
            }
            else
            {
                Log($"\nGOTOWE. Instalator w: {_releasesDir}\\{PackId}-win-Setup.exe");
                Status($"Zbudowano instalator {ver} lokalnie.");
            }

            CurrentVersionText.Text = ver;
            VersionBox.Text = BumpPatch(ver);
        }
        catch (Exception ex)
        {
            Fail("Wyjątek: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    // ---------- proces ----------

    private Task<int> Run(string exe, string args, bool tolerateFailure = false)
    {
        var tcs = new TaskCompletionSource<int>();
        var psi = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = _repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, ev) => { if (ev.Data != null) Log(ev.Data); };
        proc.ErrorDataReceived += (_, ev) => { if (ev.Data != null) Log(ev.Data); };
        proc.Exited += (_, _) =>
        {
            int code = proc.ExitCode;
            proc.Dispose();
            tcs.TrySetResult(tolerateFailure ? 0 : code);
        };
        try
        {
            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            Log("Nie udało się uruchomić: " + exe + " — " + ex.Message);
            tcs.TrySetResult(tolerateFailure ? 0 : -1);
        }
        return tcs.Task;
    }

    // ---------- pomocnicze ----------

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CAN-Tester.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        // awaryjnie: typowa sciezka wzgledem tools\ReleasePublisher\bin\...
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    }

    private string ReadCurrentVersion()
    {
        try
        {
            var m = Regex.Match(File.ReadAllText(_appCsproj), @"<Version>([^<]+)</Version>");
            return m.Success ? m.Groups[1].Value.Trim() : "0.0.0";
        }
        catch { return "0.0.0"; }
    }

    private static void PatchVersion(string csproj, string ver)
    {
        string txt = File.ReadAllText(csproj);
        txt = Regex.Replace(txt, @"<Version>[^<]+</Version>", $"<Version>{ver}</Version>");
        File.WriteAllText(csproj, txt);
    }

    private static string BumpPatch(string ver)
    {
        var p = ver.Split('.');
        if (p.Length == 3 && int.TryParse(p[2], out int patch)) return $"{p[0]}.{p[1]}.{patch + 1}";
        return ver;
    }

    private static string FindVpk()
    {
        string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools", "vpk.exe");
        return File.Exists(home) ? home : "vpk";
    }

    private void Log(string line) => Dispatcher.Invoke(() =>
    {
        LogBox.AppendText(line + "\n");
        LogBox.ScrollToEnd();
    });

    private void Status(string s) => Dispatcher.Invoke(() => StatusText.Text = s);

    private void Fail(string s)
    {
        Log("\nBŁĄD: " + s);
        Status("Błąd — zobacz log.");
    }

    private void SetBusy(bool busy) => Dispatcher.Invoke(() =>
    {
        BuildBtn.IsEnabled = !busy;
        PublishBtn.IsEnabled = !busy;
        Cursor = busy ? System.Windows.Input.Cursors.Wait : System.Windows.Input.Cursors.Arrow;
    });
}
