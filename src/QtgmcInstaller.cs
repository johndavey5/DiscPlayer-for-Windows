using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace DiscPlayer;

/// <summary>
/// One-click installer for the real QTGMC deinterlacer.
///
/// Everything goes into %LOCALAPPDATA%\DiscPlayer\QTGMC and nothing is installed system-wide
/// (except the Microsoft Visual C++ runtime, if Windows doesn't have it yet):
///   python\                       private Python 3.13 (official "python" package on NuGet)
///   python\Lib\site-packages\     VapourSynth + vsjetpack (QTGMC = QTempGaussMC)
///                                 and its plugins (mvtools-utensils, znedi3, zsmooth, ...) from PyPI
/// At run time the python folder and VapourSynth folder are put on PATH and VSSCRIPT_PATH is set,
/// so libmpv's "vapoursynth" video filter can load VSScript and run QTGMC.
/// </summary>
internal static class QtgmcInstaller
{
    public const string PythonFallbackVersion = "3.13.17";
    // QTGMC (QTempGaussMC from vsjetpack) plus the VapourSynth plugins it uses. Only packages
    // with ready-made Windows wheels, so nothing has to be compiled on the user's PC.
    // (vsjetpack's [deinterlace] extra is avoided: it pulls in vapoursynth-ffms2, which has no wheel.)
    public static readonly string[] PipPackages =
    {
        "vsjetpack>=3", "vapoursynth-mvutensils", "vapoursynth-mvtools", "vapoursynth-zsmooth",
        "vapoursynth-znedi3", "vapoursynth-resize2", "vapoursynth-bwdif", "vapoursynth-fmtconv",
    };

    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiscPlayer", "QTGMC");
    public static string PythonDir => Path.Combine(Root, "python");
    public static string PythonExe => Path.Combine(PythonDir, "python.exe");
    public static string VapourSynthDir => Path.Combine(PythonDir, "Lib", "site-packages", "vapoursynth");
    public static string VsScriptDll => Path.Combine(VapourSynthDir, "vsscript.dll");
    private static string Marker => Path.Combine(Root, "installed.ok");

    public static bool IsInstalled => File.Exists(Marker) && File.Exists(PythonExe) && File.Exists(VsScriptDll);

    /// <summary>Make an existing install visible to libmpv. Safe to call at any time.</summary>
    public static void Activate()
    {
        if (!File.Exists(VsScriptDll)) return;
        NativeEnv.PrependToPath(VapourSynthDir);
        NativeEnv.PrependToPath(PythonDir);           // VSScript finds python.exe / python3.dll via PATH
        NativeEnv.Set("VSSCRIPT_PATH", VsScriptDll);
        NativeEnv.Set("PYTHONNOUSERSITE", "1");
    }

    public static void Uninstall()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }

    // ------------------------------------------------------------------------------------
    public static async Task InstallAllAsync(IProgress<(int percent, string line)> progress, CancellationToken ct)
    {
        void Log(int pct, string s) => progress.Report((pct, s));
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DiscPlayer-QTGMC-Installer/1.0");

        Directory.CreateDirectory(Root);
        if (File.Exists(Marker)) File.Delete(Marker);

        // 1. Microsoft Visual C++ runtime (VapourSynth needs msvcp140.dll)
        if (!HasVcRuntime())
        {
            Log(2, "Microsoft Visual C++ runtime not found - downloading it…");
            string vc = Path.Combine(Root, "vc_redist.x64.exe");
            await DownloadAsync(http, "https://aka.ms/vs/17/release/vc_redist.x64.exe", vc, p => Log(2 + p / 20, null!), ct);
            Log(8, "Installing the Visual C++ runtime (Windows will ask for permission)…");
            var psi = new ProcessStartInfo(vc, "/install /passive /norestart") { UseShellExecute = true, Verb = "runas" };
            using (var proc = Process.Start(psi)!) await proc.WaitForExitAsync(ct);
            File.Delete(vc);
            if (!HasVcRuntime()) throw new InvalidOperationException("The Visual C++ runtime was not installed. Please allow the Windows prompt and try again.");
        }
        else Log(8, "Visual C++ runtime: already installed.");

        // 2. Private Python 3.13 from the official NuGet package
        if (!File.Exists(PythonExe))
        {
            string ver = await LatestPythonVersionAsync(http, ct);
            Log(10, $"Downloading Python {ver}…");
            string nupkg = Path.Combine(Root, "python.nupkg");
            await DownloadAsync(http, $"https://api.nuget.org/v3-flatcontainer/python/{ver}/python.{ver}.nupkg", nupkg,
                p => Log(10 + p / 10, null!), ct);
            Log(20, "Unpacking Python…");
            if (Directory.Exists(PythonDir)) Directory.Delete(PythonDir, true);
            using (var zip = ZipFile.OpenRead(nupkg))
            {
                foreach (var e in zip.Entries)
                {
                    if (!e.FullName.StartsWith("tools/", StringComparison.Ordinal) || e.FullName.EndsWith('/')) continue;
                    string dst = Path.Combine(PythonDir, e.FullName["tools/".Length..].Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    e.ExtractToFile(dst, true);
                }
            }
            File.Delete(nupkg);
        }
        else Log(20, "Python: already downloaded.");

        // 3. pip (bundled with Python, no download)
        Log(22, "Setting up pip…");
        await RunPythonAsync(new[] { "-m", "ensurepip", "--upgrade" }, s => Log(23, s), ct);

        // 4. VapourSynth + QTGMC + plugins from PyPI
        Log(25, "Downloading VapourSynth, QTGMC and plugins: " + string.Join(", ", PipPackages));
        int pct = 25;
        await RunPythonAsync(new[] { "-m", "pip", "install", "--upgrade", "--only-binary=:all:",
                "--disable-pip-version-check", "--no-warn-script-location" }.Concat(PipPackages).ToArray(),
            s => { if (s.StartsWith("Collecting") || s.StartsWith("Downloading")) pct = Math.Min(85, pct + 1); Log(pct, s); }, ct);

        // 5. Test QTGMC on a small blank clip
        Log(90, "Testing QTGMC…");
        string test = Path.Combine(Root, "test_qtgmc.py");
        File.WriteAllText(test,
            "import vapoursynth as vs\n" +
            "from vsdeinterlace import QTempGaussMC\n" +
            "core = vs.core\n" +
            "c = core.std.BlankClip(format=vs.YUV420P8, width=160, height=120, length=12, fpsnum=30000, fpsden=1001)\n" +
            "c = core.std.SetFieldBased(c, 2)\n" +
            "o = QTempGaussMC().deinterlace(c, tff=True)\n" +
            "o.get_frame(5)\n" +
            "print('QTGMC test OK - VapourSynth', vs.__version__)\n");
        await RunPythonAsync(new[] { test }, s => Log(95, s), ct);
        File.Delete(test);

        if (!File.Exists(VsScriptDll)) throw new FileNotFoundException("vsscript.dll was not found after installing VapourSynth.", VsScriptDll);
        File.WriteAllText(Marker, DateTime.Now.ToString("O"));
        Activate();
        Log(100, "Done. Real QTGMC is installed.");
    }

    private static bool HasVcRuntime() =>
        File.Exists(Path.Combine(Environment.SystemDirectory, "msvcp140.dll")) &&
        File.Exists(Path.Combine(Environment.SystemDirectory, "vcruntime140_1.dll"));

    private static async Task<string> LatestPythonVersionAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.nuget.org/v3-flatcontainer/python/index.json", ct));
            return doc.RootElement.GetProperty("versions").EnumerateArray()
                .Select(v => v.GetString() ?? "")
                .Where(v => v.StartsWith("3.13.") && !v.Contains('-'))
                .OrderBy(v => int.TryParse(v.Split('.')[2], out int n) ? n : 0)
                .LastOrDefault() ?? PythonFallbackVersion;
        }
        catch { return PythonFallbackVersion; }
    }

    private static async Task DownloadAsync(HttpClient http, string url, string file, Action<int> pct, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? -1, done = 0;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(file);
        var buf = new byte[81920];
        int n, last = -1;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            if (total > 0) { int p = (int)(done * 100 / total); if (p != last) { last = p; pct(p); } }
        }
    }

    private static async Task RunPythonAsync(string[] args, Action<string> onLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(PythonExe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Root,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONNOUSERSITE"] = "1";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment.Remove("PYTHONHOME");
        psi.Environment.Remove("PYTHONPATH");
        psi.Environment["PATH"] = PythonDir + ";" + (Environment.GetEnvironmentVariable("PATH") ?? "");

        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var errTail = new Queue<string>();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            onLine(e.Data);
            lock (errTail) { errTail.Enqueue(e.Data); while (errTail.Count > 8) errTail.Dequeue(); }
        };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using (ct.Register(() => { try { p.Kill(true); } catch { } }))
            await p.WaitForExitAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"python {string.Join(' ', args)} failed (exit {p.ExitCode}).\n" +
                                                string.Join("\n", errTail));
    }
}

/// <summary>The "Install all" window.</summary>
internal sealed class QtgmcInstallDialog : Form
{
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 22, Maximum = 100 };
    private readonly Label _head = new() { Dock = DockStyle.Top, Height = 92, Padding = new Padding(12, 10, 12, 4) };
    private readonly TextBox _log = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        BackColor = Color.FromArgb(14, 14, 18), ForeColor = Color.FromArgb(190, 200, 215), BorderStyle = BorderStyle.None,
        Font = new Font("Consolas", 9f),
    };
    private readonly Button _install, _close, _remove;
    private CancellationTokenSource? _cts;
    public bool Installed { get; private set; }

    public QtgmcInstallDialog()
    {
        Text = "Real QTGMC – install"; Width = 720; Height = 480;
        StartPosition = FormStartPosition.CenterParent; MinimizeBox = false;
        BackColor = Color.FromArgb(24, 24, 28); ForeColor = Color.FromArgb(230, 230, 235);
        Font = new Font("Segoe UI", 9.5f);

        _head.Text = "Downloads and sets up everything the real QTGMC deinterlacer needs: a private copy of " +
                     "Python 3.13, VapourSynth, QTGMC (QTempGaussMC from vsjetpack) and its plugins. " +
                     "About 130 MB to download and 400 MB on disk, in " + QtgmcInstaller.Root + ". Nothing else on your PC is changed, " +
                     "except installing the Microsoft Visual C++ runtime if it is missing.";

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8), BackColor = Color.FromArgb(36, 36, 42) };
        _close = Btn("Close", Color.FromArgb(54, 54, 62), 90);
        _install = Btn(QtgmcInstaller.IsInstalled ? "Reinstall / update all" : "Install all", Color.FromArgb(0, 120, 215), 170);
        _remove = Btn("Remove", Color.FromArgb(54, 54, 62), 90);
        _remove.Enabled = Directory.Exists(QtgmcInstaller.Root);
        buttons.Controls.AddRange(new Control[] { _close, _install, _remove });

        Controls.Add(_log);
        Controls.Add(_bar);
        Controls.Add(_head);
        Controls.Add(buttons);

        _install.Click += async (_, _) => await RunInstall();
        _close.Click += (_, _) => { if (_cts != null) _cts.Cancel(); else Close(); };
        _remove.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Delete the QTGMC install folder?\n" + QtgmcInstaller.Root, "DiscPlayer",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { QtgmcInstaller.Uninstall(); Append("Removed."); _remove.Enabled = false; _install.Text = "Install all"; }
            catch (Exception ex) { Append("Could not remove: " + ex.Message + "\r\n(Close DiscPlayer first if QTGMC is in use.)"); }
        };
        FormClosing += (_, e) => { if (_cts != null) { e.Cancel = true; _cts.Cancel(); } };
        Append(QtgmcInstaller.IsInstalled ? "Real QTGMC is already installed." : "Real QTGMC is not installed yet. Press \"Install all\".");
    }

    private async Task RunInstall()
    {
        _install.Enabled = false; _remove.Enabled = false; _close.Text = "Cancel";
        _cts = new CancellationTokenSource();
        var progress = new Progress<(int percent, string line)>(t =>
        {
            _bar.Value = Math.Clamp(t.percent, 0, 100);
            if (!string.IsNullOrEmpty(t.line)) Append(t.line);
        });
        try
        {
            await QtgmcInstaller.InstallAllAsync(progress, _cts.Token);
            Installed = true;
            Append("\r\nAll done. Choose \"Real QTGMC\" in the Deinterlace box (it has been selected for you).");
            _install.Text = "Reinstall / update all";
        }
        catch (OperationCanceledException) { Append("Cancelled."); }
        catch (Exception ex)
        {
            Append("\r\nINSTALL FAILED: " + ex.Message);
            Append("Check your internet connection and press \"Install all\" to try again.");
        }
        finally
        {
            _cts.Dispose(); _cts = null;
            _install.Enabled = true; _remove.Enabled = Directory.Exists(QtgmcInstaller.Root); _close.Text = "Close";
        }
    }

    private void Append(string s)
    {
        if (_log.TextLength > 200_000) _log.Text = _log.Text[^100_000..];
        _log.AppendText(s + "\r\n");
    }

    private static Button Btn(string text, Color back, int w)
    {
        var b = new Button { Text = text, Width = w, Height = 32, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = Color.White };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }
}
