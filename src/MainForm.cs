using System.Globalization;
using System.Runtime.InteropServices;

namespace DiscPlayer;

internal sealed class MainForm : Form
{
    // ---- theme ----
    private static readonly Color Bg = Color.FromArgb(24, 24, 28);
    private static readonly Color Panel2 = Color.FromArgb(36, 36, 42);
    private static readonly Color Fg = Color.FromArgb(230, 230, 235);
    private static readonly Color Accent = Color.FromArgb(0, 120, 215);

    // ---- controls ----
    private readonly Panel _video = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
    private readonly Label _splash = new()
    {
        Dock = DockStyle.Fill, ForeColor = Color.FromArgb(150, 150, 160), BackColor = Color.Black,
        TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 14f),
        Text = "Insert a Blu-ray or DVD (internal or external USB drive) and press \u25B6 Play Disc\r\n\r\n" +
               "or press Open to play any video file \u2013 MP4, MKV, AVI, MOV, WMV, WebM, TS\u2026\r\n(you can also drag files onto this window)"
    };
    private readonly FlowLayoutPanel _top = new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6, 6, 6, 4), BackColor = Panel2, WrapContents = true };
    private readonly Panel _bottom = new() { Dock = DockStyle.Bottom, Height = 84, BackColor = Panel2 };
    private readonly ComboBox _drives = new() { Width = 240, DropDownWidth = 400, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _titles = new() { Width = 100, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _deint = new() { Width = 250, DropDownWidth = 400, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TrackBar _seek = new() { Minimum = 0, Maximum = 1000, TickStyle = TickStyle.None, Dock = DockStyle.Top, Height = 30 };
    private readonly TrackBar _volume = new() { Minimum = 0, Maximum = 130, TickStyle = TickStyle.None, Width = 120, Value = 100 };
    private readonly Label _time = new() { AutoSize = true, ForeColor = Fg, Font = new Font("Consolas", 10f), Text = "00:00:00 / 00:00:00", Margin = new Padding(10, 8, 10, 0) };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Color.FromArgb(160, 200, 255), Margin = new Padding(10, 8, 0, 0) };
    private readonly Button _playPause;
    private readonly Button _keysBtn;
    private FileSystemWatcher? _keysWatcher;
    private KeysFolder.Status? _keys;
    private readonly System.Windows.Forms.Timer _ui = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _drivePoll = new() { Interval = 3000 };

    private Mpv? _mpv;
    private readonly Settings _settings = Settings.Load();
    private readonly string? _startupPath;
    private bool _seekDragging, _updatingTitles, _fullscreen, _scanning;
    private FormWindowState _prevState;
    private Dictionary<string, bool> _lastReady = new();
    private DiscKind _currentKind = DiscKind.None;
    // Video files: the deinterlacer stays on standby until the decoder reports an interlaced frame,
    // so normal progressive MP4/MKV files are shown untouched (no smoothing, no frame doubling).
    private bool _interlacedSeen;

    private const string VideoExtensions =
        "*.mp4;*.m4v;*.mkv;*.webm;*.avi;*.mov;*.wmv;*.asf;*.flv;*.f4v;*.mpg;*.mpeg;*.mpe;*.m2v;*.vob;" +
        "*.ts;*.m2ts;*.mts;*.tod;*.3gp;*.3g2;*.ogv;*.ogm;*.divx;*.xvid;*.rm;*.rmvb;*.dv;*.mxf;*.y4m;" +
        "*.hevc;*.h264;*.264;*.265;*.av1;*.ivf;*.nut;*.iso";

    public MainForm(string? startupPath)
    {
        _startupPath = startupPath;
        Text = "DiscPlayer – Blu-ray & DVD";
        Width = 1280; Height = 800; MinimumSize = new Size(800, 500);
        BackColor = Bg; ForeColor = Fg; Font = new Font("Segoe UI", 9.5f);
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // ---------- top bar ----------
        _top.Controls.Add(MakeLabel("Drive:"));
        StyleCombo(_drives); _top.Controls.Add(_drives);
        _top.Controls.Add(MakeButton("↻", "Rescan drives", (_, _) => RescanDrives(false), 34));
        _top.Controls.Add(MakeButton("▶ Play Disc", "Play the disc in the selected drive", (_, _) => PlaySelectedDrive(), 100, Accent));
        _top.Controls.Add(MakeButton("⏏ Eject", "Eject the selected drive", (_, _) => EjectSelected(), 70));
        _top.Controls.Add(MakeButton("\U0001F4C2 Open \u25BE", "Open video files, a disc image or a disc folder (Ctrl+O)", (s, _) => ShowOpenMenu((Control)s!), 90));
        _top.Controls.Add(MakeLabel("  Title:"));
        StyleCombo(_titles); _top.Controls.Add(_titles);
        _top.Controls.Add(MakeLabel("  Deinterlace:"));
        StyleCombo(_deint); _top.Controls.Add(_deint);
        foreach (var m in Deinterlace.Modes) _deint.Items.Add(m.Name);
        _deint.SelectedIndex = Math.Max(0, Array.FindIndex(Deinterlace.Modes, m => m.Mode == _settings.Deinterlace));
        _top.Controls.Add(MakeButton("\u2699", "Deinterlacer & playback options", (s, _) => ShowOptionsMenu((Control)s!), 34));
        _keysBtn = MakeButton("\U0001F511 Keys", "Blu-ray decryption keys folder", (_, _) => ShowKeysDialog(), 110);
        _top.Controls.Add(_keysBtn);

        // ---------- bottom bar ----------
        _seek.BackColor = Panel2;
        var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Panel2, WrapContents = false, Padding = new Padding(6, 4, 6, 0) };
        controls.Controls.Add(MakeButton("⏮", "Previous chapter (PgUp)", (_, _) => _mpv?.Command("add", "chapter", "-1"), 40));
        controls.Controls.Add(MakeButton("⏪", "Back 10 s (←)", (_, _) => _mpv?.Command("seek", "-10"), 40));
        _playPause = MakeButton("⏯", "Play / Pause (Space)", (_, _) => TogglePause(), 48, Accent);
        controls.Controls.Add(_playPause);
        controls.Controls.Add(MakeButton("⏩", "Forward 10 s (→)", (_, _) => _mpv?.Command("seek", "10"), 40));
        controls.Controls.Add(MakeButton("⏭", "Next chapter (PgDn)", (_, _) => _mpv?.Command("add", "chapter", "1"), 40));
        controls.Controls.Add(MakeButton("⏹", "Stop", (_, _) => StopPlayback(), 40));
        controls.Controls.Add(_time);
        controls.Controls.Add(MakeButton("Audio", "Audio track", (s, _) => ShowTrackMenu((Control)s!, "audio"), 60));
        controls.Controls.Add(MakeButton("Subtitles", "Subtitle track", (s, _) => ShowTrackMenu((Control)s!, "sub"), 76));
        controls.Controls.Add(MakeButton("⛶", "Fullscreen (F / double-click)", (_, _) => ToggleFullscreen(), 40));
        controls.Controls.Add(MakeLabel("  \U0001F50A"));
        _volume.Value = Math.Clamp(_settings.Volume, 0, 130);
        _volume.BackColor = Panel2;
        controls.Controls.Add(_volume);
        controls.Controls.Add(_status);
        _bottom.Controls.Add(controls);
        _bottom.Controls.Add(_seek);

        _video.Controls.Add(_splash);
        Controls.Add(_video);
        Controls.Add(_bottom);
        Controls.Add(_top);

        // ---------- events ----------
        _seek.MouseDown += (_, _) => _seekDragging = true;
        _seek.MouseUp += (_, _) => { _seekDragging = false; SeekToBar(); };
        _seek.KeyUp += (_, _) => SeekToBar();
        _volume.ValueChanged += (_, _) => { _mpv?.SetProperty("volume", _volume.Value.ToString()); _settings.Volume = _volume.Value; };
        _titles.SelectedIndexChanged += (_, _) => { if (!_updatingTitles && _titles.SelectedIndex >= 0) _mpv?.SetProperty("disc-title", _titles.SelectedIndex.ToString()); };
        _deint.SelectedIndexChanged += (_, _) => { _settings.Deinterlace = Deinterlace.Modes[_deint.SelectedIndex].Mode; ApplyDeinterlace(); };
        _splash.DoubleClick += (_, _) => ToggleFullscreen();
        _ui.Tick += (_, _) => UiTick();
        _drivePoll.Tick += (_, _) => RescanDrives(true);
        Shown += OnShownInit;
        FormClosing += (_, _) => { _keysWatcher?.Dispose(); _settings.Save(); _ui.Stop(); _drivePoll.Stop(); _mpv?.Dispose(); _mpv = null; };
        AllowDrop = true;
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) PlayPaths(f); };
    }

    // =====================================================================
    private void OnShownInit(object? sender, EventArgs e)
    {
        // Set up the Keys folder before libmpv/libbluray load, so they can find libaacs.
        KeysFolder.Initialize();
        QtgmcInstaller.Activate();   // real QTGMC, if it has been installed
        RefreshKeys();
        WatchKeysFolder();
        try
        {
            _mpv = new Mpv(_video.Handle);
        }
        catch (DllNotFoundException)
        {
            MessageBox.Show(this, "The playback engine (libmpv-2.dll) could not be loaded.\nPlease re-download DiscPlayer.",
                "DiscPlayer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close(); return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not start the video engine:\n" + ex.Message, "DiscPlayer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close(); return;
        }
        _mpv.SetProperty("volume", _volume.Value.ToString());
        // mouse: double-click = fullscreen, wheel = volume, right-click = pause
        _mpv.Command("keybind", "MBTN_LEFT_DBL", "script-message dp-dblclick");
        _mpv.Command("keybind", "MBTN_RIGHT", "cycle pause");
        _mpv.Command("keybind", "WHEEL_UP", "add volume 5");
        _mpv.Command("keybind", "WHEEL_DOWN", "add volume -5");
        ApplyDeinterlace();
        _ui.Start();
        _drivePoll.Start();
        RescanDrives(false);
        if (!string.IsNullOrEmpty(_startupPath)) PlayPath(_startupPath);
    }

    // =====================================================================
    // Drive detection (internal + external USB optical drives)
    // =====================================================================
    private async void RescanDrives(bool background)
    {
        if (_scanning) return;
        _scanning = true;
        try
        {
            // IsReady on an empty drive can block while it spins up - keep it off the UI thread.
            var drives = await Task.Run(DiscDetector.Scan);
            string? selectedRoot = (_drives.SelectedItem as OpticalDrive)?.Root;

            bool changed = drives.Count != _drives.Items.Count ||
                           drives.Where((d, i) => !d.Equals(_drives.Items[i])).Any();
            if (changed)
            {
                _drives.BeginUpdate();
                _drives.Items.Clear();
                foreach (var d in drives) _drives.Items.Add(d);
                if (drives.Count == 0) _drives.Items.Add("No optical drive found – connect a USB Blu-ray/DVD drive");
                int idx = drives.FindIndex(d => d.Root == selectedRoot);
                if (idx < 0) idx = Math.Max(0, drives.FindIndex(d => d.Ready));
                _drives.SelectedIndex = _drives.Items.Count > 0 ? idx : -1;
                _drives.EndUpdate();
            }

            // auto-play newly inserted discs
            foreach (var d in drives)
            {
                bool wasReady = _lastReady.TryGetValue(d.Root, out var r) && r;
                if (background && d.Ready && !wasReady && d.Kind is DiscKind.BluRay or DiscKind.Dvd)
                {
                    SetStatus($"{(d.Kind == DiscKind.BluRay ? "Blu-ray" : "DVD")} detected in {d.Root.TrimEnd('\\')}" +
                              (d.Kind == DiscKind.BluRay && _keys?.AacsReady != true ? "  \u2022  no decryption keys in Keys folder" : ""));
                    _drives.SelectedItem = d;
                    if (_settings.AutoPlay && IsIdle()) PlayDrive(d);
                }
            }
            _lastReady = drives.ToDictionary(d => d.Root, d => d.Ready);
        }
        catch { /* ignore transient drive errors */ }
        finally { _scanning = false; }
    }

    private const int WM_DEVICECHANGE = 0x0219;
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // Fired when a USB drive is plugged/unplugged or a disc is inserted/removed.
        if (m.Msg == WM_DEVICECHANGE && IsHandleCreated)
            BeginInvoke(() => RescanDrives(true));
    }

    private bool IsIdle() => _mpv == null || _mpv.GetProperty("idle-active") == "yes";

    private void PlaySelectedDrive()
    {
        if (_drives.SelectedItem is OpticalDrive d)
        {
            if (!d.Ready) { RescanDrives(false); SetStatus("No disc in " + d.Root.TrimEnd('\\')); return; }
            PlayDrive(d);
        }
        else MessageBox.Show(this, "No Blu-ray/DVD drive detected.\nConnect an external USB drive and press ↻.", "DiscPlayer");
    }

    private void PlayDrive(OpticalDrive d)
    {
        var kind = d.Kind == DiscKind.Other ? DiscDetector.Classify(d.Root) : d.Kind;
        if (kind == DiscKind.Other)
        {
            // Data disc - let the user pick a video file from it.
            using var ofd = new OpenFileDialog { InitialDirectory = d.Root, Filter = "Video files|" + VideoExtensions + "|All files|*.*", Multiselect = true };
            if (ofd.ShowDialog(this) == DialogResult.OK) PlayPaths(ofd.FileNames);
            return;
        }
        PlayDisc(kind, d.Root, d.Label);
    }

    private void PlayDisc(DiscKind kind, string device, string label)
    {
        if (_mpv == null) return;
        _currentKind = kind;
        device = device.TrimEnd('\\', '/');
        if (device.Length == 2 && device[1] == ':') device += "\\";
        if (kind == DiscKind.BluRay)
        {
            KeysFolder.SyncKeyFiles();
            RefreshKeys();
            _mpv.SetProperty("bluray-device", device);
            _mpv.Command("loadfile", "bluray://longest");
        }
        else
        {
            _mpv.SetProperty("dvd-device", device);
            _mpv.Command("loadfile", "dvd://longest");
        }
        _splash.Visible = false;
        Text = $"DiscPlayer – {label}";
        SetStatus($"Opening {(kind == DiscKind.BluRay ? "Blu-ray" : "DVD")}…");
    }

    private void PlayPath(string path) => PlayPaths(new[] { path });

    /// <summary>Plays one or more paths. Disc images / disc folders play as discs; anything else
    /// (MP4, MKV, AVI, …) goes to mpv as a playlist in the order given.</summary>
    private void PlayPaths(IReadOnlyList<string> paths)
    {
        if (_mpv == null || paths.Count == 0) return;
        string first = paths[0];
        var kind = DiscDetector.ClassifyPath(first);
        string name = Path.GetFileName(first.TrimEnd('\\', '/'));
        if (kind is DiscKind.BluRay or DiscKind.Dvd)
        {
            string dev = first;
            if (Directory.Exists(first) && (name.Equals("BDMV", StringComparison.OrdinalIgnoreCase)))
                dev = Path.GetDirectoryName(first.TrimEnd('\\', '/')) ?? first;
            PlayDisc(kind, dev, name);
            return;
        }

        // A plain folder: play every video file in it, sorted by name.
        var files = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
                files.AddRange(Directory.EnumerateFiles(p).Where(IsVideoFile).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase));
            else files.Add(p);
        }
        if (files.Count == 0) { SetStatus("No video files found."); return; }

        _currentKind = DiscKind.Other;
        _interlacedSeen = false;
        _titles.Items.Clear();
        ApplyDeinterlace();
        _mpv.Command("loadfile", files[0], "replace");
        for (int i = 1; i < files.Count; i++) _mpv.Command("loadfile", files[i], "append");
        _splash.Visible = false;
        Text = "DiscPlayer \u2013 " + Path.GetFileName(files[0]) + (files.Count > 1 ? $"  (+{files.Count - 1} more)" : "");
    }

    private static readonly HashSet<string> VideoExtSet = VideoExtensions.Split(';')
        .Select(e => e.TrimStart('*').ToLowerInvariant()).Where(e => e != ".iso").ToHashSet();

    private static bool IsVideoFile(string f) => VideoExtSet.Contains(Path.GetExtension(f).ToLowerInvariant());

    private void ShowOpenMenu(Control anchor)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Video file(s)\u2026   Ctrl+O", null, (_, _) => OpenVideoFiles());
        menu.Items.Add("Folder of videos\u2026", null, (_, _) => OpenFolder("Choose a folder of video files"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Blu-ray / DVD disc image (.iso)\u2026", null, (_, _) =>
        {
            using var ofd = new OpenFileDialog { Title = "Open a Blu-ray or DVD image", Filter = "Disc images|*.iso|All files|*.*" };
            if (ofd.ShowDialog(this) == DialogResult.OK) PlayPath(ofd.FileName);
        });
        menu.Items.Add("Blu-ray / DVD folder (BDMV or VIDEO_TS)\u2026", null, (_, _) => OpenFolder("Choose a Blu-ray (BDMV) or DVD (VIDEO_TS) folder"));
        menu.Items.Add(new ToolStripSeparator());
        var sub = menu.Items.Add("Load subtitle file\u2026", null, (_, _) => LoadSubtitleFile());
        sub.Enabled = !IsIdle();
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void OpenVideoFiles()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Open video files", Multiselect = true,
            Filter = "Video files|" + VideoExtensions + "|All files|*.*",
        };
        if (ofd.ShowDialog(this) == DialogResult.OK) PlayPaths(ofd.FileNames);
    }

    private void OpenFolder(string description)
    {
        using var fbd = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true };
        if (fbd.ShowDialog(this) == DialogResult.OK) PlayPath(fbd.SelectedPath);
    }

    private void LoadSubtitleFile()
    {
        using var ofd = new OpenFileDialog { Title = "Load subtitles", Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub;*.idx;*.sup|All files|*.*" };
        if (ofd.ShowDialog(this) == DialogResult.OK) _mpv?.Command("sub-add", ofd.FileName, "select");
    }

    private void EjectSelected()
    {
        if (_drives.SelectedItem is not OpticalDrive d) return;
        if (_currentKind is DiscKind.BluRay or DiscKind.Dvd) StopPlayback();
        string letter = d.Root.TrimEnd('\\');
        mciSendString($"open {letter} type cdaudio alias dpdrive", null, 0, IntPtr.Zero);
        mciSendString("set dpdrive door open", null, 0, IntPtr.Zero);
        mciSendString("close dpdrive", null, 0, IntPtr.Zero);
        RescanDrives(false);
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string command, System.Text.StringBuilder? ret, int retLen, IntPtr callback);

    // =====================================================================
    // Keys folder
    // =====================================================================
    private void RefreshKeys()
    {
        _keys = KeysFolder.Check();
        _keysBtn.Text = _keys.AacsReady ? "\U0001F511 Keys \u2713" : "\U0001F511 No keys";
        _keysBtn.BackColor = _keys.AacsReady ? Color.FromArgb(30, 110, 60) : Color.FromArgb(120, 80, 20);
    }

    private void WatchKeysFolder()
    {
        try
        {
            _keysWatcher = new FileSystemWatcher(KeysFolder.Path) { IncludeSubdirectories = true, EnableRaisingEvents = true };
            FileSystemEventHandler h = (_, _) => { if (IsHandleCreated) BeginInvoke(() => { KeysFolder.SyncKeyFiles(); RefreshKeys(); }); };
            _keysWatcher.Created += h; _keysWatcher.Changed += h; _keysWatcher.Deleted += h;
            _keysWatcher.Renamed += (o, e) => h(o, e);
        }
        catch { }
    }

    private static string KeysSummary(KeysFolder.Status k)
    {
        if (k.IsEmpty) return "There are no decryption keys in the Keys folder.";
        var missing = new List<string>();
        if (!k.HasAacsLib) missing.Add(KeysFolder.AacsLib);
        if (!k.HasKeyDb) missing.Add(KeysFolder.KeyDb);
        return missing.Count == 0
            ? "AACS decryption files found in the Keys folder."
            : "Keys folder is missing: " + string.Join(", ", missing) + ".";
    }

    private void ShowKeysDialog()
    {
        KeysFolder.SyncKeyFiles();
        RefreshKeys();
        using var dlg = new Form
        {
            Text = "Blu-ray decryption keys", Width = 640, Height = 420, BackColor = Bg, ForeColor = Fg,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, Font = Font,
        };
        var text = new Label { Dock = DockStyle.Fill, Padding = new Padding(16), Font = new Font("Consolas", 10f) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8), BackColor = Panel2 };

        void Fill()
        {
            var k = KeysFolder.Check();
            static string Mark(bool ok) => ok ? "\u2714 found" : "\u2716 missing";
            string db = k.HasKeyDb
                ? $"\u2714 found ({k.KeyDbEntries:N0} disc entries, updated {k.KeyDbDate:d})"
                : "\u2716 missing";
            text.Text =
                $"Keys folder:\n{KeysFolder.Path}\n\n" +
                (k.IsEmpty ? "There are no decryption keys in this folder.\n\n" : "") +
                "Needed for encrypted Blu-rays (AACS):\n" +
                $"  {KeysFolder.AacsLib,-15} {Mark(k.HasAacsLib)}\n" +
                $"  {KeysFolder.KeyDb,-15} {db}\n\n" +
                "Optional, only for BD+ discs:\n" +
                $"  {KeysFolder.BdplusLib,-15} {Mark(k.HasBdplusLib)}\n" +
                $"  {KeysFolder.BdplusDir + "\\",-15} {Mark(k.HasBdplusData)}\n\n" +
                (k.AacsReady ? "Status: ready for AACS-encrypted Blu-rays."
                             : "Status: DVDs and unencrypted Blu-rays play.\nEncrypted Blu-rays need the files above.");
            RefreshKeys();
        }
        Fill();

        var close = new Button { Text = "Close", Width = 90, Height = 32, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(54, 54, 62), ForeColor = Color.White, DialogResult = DialogResult.OK };
        var recheck = new Button { Text = "Check again", Width = 110, Height = 32, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(54, 54, 62), ForeColor = Color.White };
        var open = new Button { Text = "Open Keys folder", Width = 140, Height = 32, FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White };
        recheck.Click += (_, _) => { KeysFolder.SyncKeyFiles(); Fill(); };
        open.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{KeysFolder.Path}\"") { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(dlg, ex.Message, "DiscPlayer"); }
        };
        buttons.Controls.Add(close); buttons.Controls.Add(recheck); buttons.Controls.Add(open);
        dlg.Controls.Add(text); dlg.Controls.Add(buttons);
        dlg.AcceptButton = close;
        dlg.ShowDialog(this);
    }

    // =====================================================================
    // Deinterlacing
    // =====================================================================
    private void ApplyDeinterlace()
    {
        if (_mpv == null) return;
        if (_settings.Deinterlace == DeintMode.QtgmcVapourSynth && !QtgmcInstaller.IsInstalled)
        {
            var ask = MessageBox.Show(this, "Real QTGMC is not installed yet.\n\nDownload and install everything it needs now? (about 130 MB)",
                "DiscPlayer", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ask != DialogResult.Yes || !ShowQtgmcInstaller())
            {
                _settings.Deinterlace = DeintMode.QtgmcStyle;
                _deint.SelectedIndex = 0;
                return;
            }
        }
        // Video files start with the deinterlacer on standby: progressive video (most MP4/MKV files)
        // is shown untouched. UiTick switches it on as soon as an interlaced frame is decoded.
        bool standby = _currentKind == DiscKind.Other && !_interlacedSeen && !_settings.ForceDeinterlace;
        if (standby || _settings.Deinterlace == DeintMode.Off)
        {
            _mpv.SetProperty("deinterlace", "no");
            _mpv.SetProperty("vf", "");
            if (standby && _settings.Deinterlace != DeintMode.Off) SetStatus("Deinterlace: standby (turns on automatically for interlaced video)");
            else SetStatus("Deinterlace: off");
            return;
        }
        string chain = Deinterlace.BuildFilterChain(_settings.Deinterlace, _settings.FieldOrder,
            _settings.ForceDeinterlace);
        // turn off mpv's own (yadif) deinterlacer so it never doubles up with ours
        _mpv.SetProperty("deinterlace", "no");
        int r = _mpv.SetProperty("vf", chain);
        if (r < 0 && _settings.Deinterlace == DeintMode.QtgmcVapourSynth)
        {
            MessageBox.Show(this,
                "Real QTGMC could not be started. Open \u2699 \u2192 \"Real QTGMC: Install all\" and press " +
                "\"Reinstall / update all\".\n\nFalling back to QTGMC-style mode.",
                "DiscPlayer", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _settings.Deinterlace = DeintMode.QtgmcStyle;
            _deint.SelectedIndex = 0;
            return;
        }
        if (r < 0)
        {
            // e.g. older FFmpeg without estdif: fall back to bwdif
            _mpv.SetProperty("vf", Deinterlace.BuildFilterChain(DeintMode.QtgmcStyle, _settings.FieldOrder, _settings.ForceDeinterlace));
        }
        SetStatus("Deinterlace: " + Deinterlace.Modes[_deint.SelectedIndex].Name.Split("  [")[0]);
    }

    /// <summary>Opens the one-click installer. Returns true if real QTGMC is installed afterwards.</summary>
    private bool ShowQtgmcInstaller()
    {
        using var dlg = new QtgmcInstallDialog();
        dlg.ShowDialog(this);
        if (dlg.Installed)
        {
            _settings.Deinterlace = DeintMode.QtgmcVapourSynth;
            int idx = Array.FindIndex(Deinterlace.Modes, m => m.Mode == DeintMode.QtgmcVapourSynth);
            if (_deint.SelectedIndex != idx) _deint.SelectedIndex = idx;   // triggers ApplyDeinterlace
            else ApplyDeinterlace();
        }
        return QtgmcInstaller.IsInstalled;
    }

    private void ShowOptionsMenu(Control anchor)
    {
        var menu = new ContextMenuStrip();
        var fo = new ToolStripMenuItem("Field order");
        foreach (FieldOrder f in Enum.GetValues<FieldOrder>())
        {
            var label = f switch { FieldOrder.TopFirst => "Top field first (most DVDs/Blu-ray 1080i)", FieldOrder.BottomFirst => "Bottom field first (DV / some PAL)", _ => "Auto (from disc flags)" };
            var it = new ToolStripMenuItem(label) { Checked = _settings.FieldOrder == f };
            it.Click += (_, _) => { _settings.FieldOrder = f; ApplyDeinterlace(); };
            fo.DropDownItems.Add(it);
        }
        menu.Items.Add(fo);

        var force = new ToolStripMenuItem("Force deinterlace every frame (fixes combing on badly flagged discs)") { Checked = _settings.ForceDeinterlace };
        force.Click += (_, _) => { _settings.ForceDeinterlace = !_settings.ForceDeinterlace; ApplyDeinterlace(); };
        menu.Items.Add(force);

        var qtgmc = new ToolStripMenuItem(QtgmcInstaller.IsInstalled
            ? "Real QTGMC: installed \u2714  (reinstall / remove\u2026)"
            : "Real QTGMC: Install all\u2026  (one click, about 130 MB)");
        qtgmc.Font = new Font(qtgmc.Font, FontStyle.Bold);
        qtgmc.Click += (_, _) => ShowQtgmcInstaller();
        menu.Items.Add(qtgmc);
        menu.Items.Add(new ToolStripSeparator());

        var auto = new ToolStripMenuItem("Auto-play discs when inserted") { Checked = _settings.AutoPlay };
        auto.Click += (_, _) => _settings.AutoPlay = !_settings.AutoPlay;
        menu.Items.Add(auto);

        var aspect = new ToolStripMenuItem("Aspect ratio");
        foreach (var a in new[] { "Auto", "16:9", "4:3", "2.35:1" })
        {
            var it = new ToolStripMenuItem(a);
            it.Click += (_, _) => _mpv?.SetProperty("video-aspect-override", a == "Auto" ? "-1" : a);
            aspect.DropDownItems.Add(it);
        }
        menu.Items.Add(aspect);
        menu.Items.Add(new ToolStripSeparator());
        var help = new ToolStripMenuItem("Keyboard shortcuts…");
        help.Click += (_, _) => MessageBox.Show(this,
            "Space  Play/Pause\nF / Enter / double-click  Fullscreen\nEsc  Exit fullscreen\n← / →  Seek 10 s\n↑ / ↓  Volume\n" +
            "PgUp / PgDn  Previous / next chapter\nN / P  Next / previous file\nCtrl+O  Open video files\nA  Next audio track\nS  Next subtitle track\nD  Cycle deinterlace mode\nM  Mute",
            "Shortcuts");
        menu.Items.Add(help);
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    // =====================================================================
    // Tracks
    // =====================================================================
    private void ShowTrackMenu(Control anchor, string type)
    {
        if (_mpv == null) return;
        var menu = new ContextMenuStrip();
        if (type == "sub")
        {
            menu.Items.Add("Load subtitle file\u2026", null, (_, _) => LoadSubtitleFile());
            menu.Items.Add(new ToolStripSeparator());
            var off = new ToolStripMenuItem("Off") { Checked = _mpv.GetProperty("sid") == "no" };
            off.Click += (_, _) => _mpv.SetProperty("sid", "no");
            menu.Items.Add(off);
        }
        int count = int.TryParse(_mpv.GetProperty("track-list/count"), out var c) ? c : 0;
        for (int i = 0; i < count; i++)
        {
            if (_mpv.GetProperty($"track-list/{i}/type") != type) continue;
            string id = _mpv.GetProperty($"track-list/{i}/id") ?? "";
            string lang = _mpv.GetProperty($"track-list/{i}/lang") ?? "";
            string title = _mpv.GetProperty($"track-list/{i}/title") ?? "";
            string codec = _mpv.GetProperty($"track-list/{i}/codec") ?? "";
            string ch = type == "audio" ? (_mpv.GetProperty($"track-list/{i}/demux-channel-count") ?? "") : "";
            string text = $"#{id}  {(lang == "" ? "unknown" : lang)}  {title}  [{codec}{(ch != "" ? " " + ch + "ch" : "")}]";
            var it = new ToolStripMenuItem(text) { Checked = _mpv.GetProperty($"track-list/{i}/selected") == "yes" };
            string prop = type == "audio" ? "aid" : "sid";
            it.Click += (_, _) => _mpv.SetProperty(prop, id);
            menu.Items.Add(it);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new ToolStripMenuItem("(none)") { Enabled = false });
        menu.Show(anchor, new Point(0, -menu.PreferredSize.Height));
    }

    private void PopulateTitles()
    {
        if (_mpv == null) return;
        _updatingTitles = true;
        _titles.BeginUpdate();
        _titles.Items.Clear();
        if (_currentKind is DiscKind.BluRay or DiscKind.Dvd &&
            int.TryParse(_mpv.GetProperty("disc-titles"), out int n) && n > 0)
        {
            for (int i = 0; i < n; i++) _titles.Items.Add($"Title {i + 1}");
            if (int.TryParse(_mpv.GetProperty("disc-title"), out int cur) && cur >= 0 && cur < n)
                _titles.SelectedIndex = cur;
        }
        _titles.EndUpdate();
        _updatingTitles = false;
    }

    // =====================================================================
    // Playback UI
    // =====================================================================
    private void UiTick()
    {
        if (_mpv == null) return;
        foreach (var (id, err, reason, msg) in _mpv.PollEvents())
        {
            if (id == Mpv.EventStartFile && _currentKind == DiscKind.Other && _interlacedSeen)
            {
                // next file in a playlist: go back to standby until we know it is interlaced
                _interlacedSeen = false;
                ApplyDeinterlace();
            }
            else if (id == Mpv.EventFileLoaded)
            {
                PopulateTitles();
                string res = $"{_mpv.GetProperty("width")}x{_mpv.GetProperty("height")}";
                string deint = _currentKind == DiscKind.Other && !_interlacedSeen && !_settings.ForceDeinterlace
                    ? "progressive (no deinterlacing needed)"
                    : Deinterlace.Modes[_deint.SelectedIndex].Name.Split("  [")[0];
                string codec = _mpv.GetProperty("video-format") ?? "";
                SetStatus($"Playing {res} {codec.ToUpperInvariant()}  \u2022  {deint}");
                if (_currentKind == DiscKind.Other)
                    Text = "DiscPlayer \u2013 " + (_mpv.GetProperty("media-title") ?? _mpv.GetProperty("filename") ?? "");
            }
            else if (id == Mpv.EventEndFile && reason == Mpv.EndReasonError)
            {
                ShowPlaybackError(err);
            }
            else if (id == Mpv.EventClientMessage && msg == "dp-dblclick")
            {
                ToggleFullscreen();
            }
        }

        // Standby check for video files: the decoder marks interlaced frames. While no filter is
        // active, video-frame-info shows those flags, so switch the deinterlacer on when one appears.
        if (_currentKind == DiscKind.Other && !_interlacedSeen && _settings.Deinterlace != DeintMode.Off &&
            _mpv.GetProperty("video-frame-info/interlaced") == "yes")
        {
            _interlacedSeen = true;
            ApplyDeinterlace();
            SetStatus("Interlaced video detected  \u2022  " + Deinterlace.Modes[_deint.SelectedIndex].Name.Split("  [")[0]);
        }

        double pos = _mpv.GetDouble("time-pos") ?? 0;
        double dur = _mpv.GetDouble("duration") ?? 0;
        _time.Text = $"{Fmt(pos)} / {Fmt(dur)}";
        if (!_seekDragging && dur > 0) _seek.Value = Math.Clamp((int)(pos / dur * 1000), 0, 1000);
        _playPause.Text = _mpv.GetProperty("pause") == "yes" ? "▶" : "⏸";
        if (int.TryParse(_mpv.GetProperty("volume")?.Split('.')[0], out int v) && v != _volume.Value && v >= 0 && v <= 130)
            _volume.Value = v;
    }

    private void ShowPlaybackError(int err)
    {
        string extra = _currentKind == DiscKind.BluRay
            ? "\n\n" + KeysSummary(KeysFolder.Check()) +
              "\n\nMost shop-bought Blu-rays are encrypted. Put libaacs.dll and KEYDB.cfg in the Keys folder " +
              "(press the \U0001F511 Keys button to open it). If they are already there, the key database may not " +
              "contain the keys for this disc yet."
            : _currentKind == DiscKind.Dvd
                ? "\n\nIf this is a scratched or region-locked DVD, try another drive or check the drive's region setting."
                : "";
        MessageBox.Show(this, "Playback failed: " + Mpv.ErrorString(err) + extra, "DiscPlayer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _splash.Visible = true;
        SetStatus("");
    }

    private static string Fmt(double s)
    {
        if (double.IsNaN(s) || s < 0) s = 0;
        var t = TimeSpan.FromSeconds(s);
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }

    private void SeekToBar()
    {
        double dur = _mpv?.GetDouble("duration") ?? 0;
        if (dur > 0) _mpv!.Command("seek", (_seek.Value / 1000.0 * dur).ToString("F2", CultureInfo.InvariantCulture), "absolute");
    }

    private void TogglePause() => _mpv?.Command("cycle", "pause");

    private void StopPlayback()
    {
        _mpv?.Command("stop");
        _splash.Visible = true;
        _currentKind = DiscKind.None;
        _titles.Items.Clear();
        Text = "DiscPlayer – Blu-ray & DVD";
        SetStatus("Stopped");
    }

    private void ToggleFullscreen()
    {
        _fullscreen = !_fullscreen;
        SuspendLayout();
        if (_fullscreen)
        {
            _prevState = WindowState;
            _top.Visible = false; _bottom.Visible = false;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal; // required for borderless to cover the taskbar
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = _prevState;
            _top.Visible = true; _bottom.Visible = true;
        }
        ResumeLayout();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (ActiveControl is ComboBox cb && cb.DroppedDown) return base.ProcessCmdKey(ref msg, keyData);
        switch (keyData)
        {
            case Keys.Space: TogglePause(); return true;
            case Keys.F: case Keys.Enter: ToggleFullscreen(); return true;
            case Keys.Escape: if (_fullscreen) ToggleFullscreen(); return true;
            case Keys.Left: _mpv?.Command("seek", "-10"); return true;
            case Keys.Right: _mpv?.Command("seek", "10"); return true;
            case Keys.Up: _volume.Value = Math.Min(130, _volume.Value + 5); return true;
            case Keys.Down: _volume.Value = Math.Max(0, _volume.Value - 5); return true;
            case Keys.PageUp: _mpv?.Command("add", "chapter", "-1"); return true;
            case Keys.PageDown: _mpv?.Command("add", "chapter", "1"); return true;
            case Keys.A: _mpv?.Command("cycle", "audio"); return true;
            case Keys.S: _mpv?.Command("cycle", "sub"); return true;
            case Keys.M: _mpv?.Command("cycle", "mute"); return true;
            case Keys.Control | Keys.O: OpenVideoFiles(); return true;
            case Keys.N: _mpv?.Command("playlist-next"); return true;
            case Keys.P: _mpv?.Command("playlist-prev"); return true;
            case Keys.D: _deint.SelectedIndex = (_deint.SelectedIndex + 1) % _deint.Items.Count; return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // =====================================================================
    // helpers
    // =====================================================================
    private void SetStatus(string s) => _status.Text = s;

    private Label MakeLabel(string text) => new() { Text = text, AutoSize = true, ForeColor = Fg, Margin = new Padding(4, 8, 2, 0) };

    private Button MakeButton(string text, string tip, EventHandler onClick, int width, Color? back = null)
    {
        var b = new Button
        {
            Text = text, Width = width, Height = 30, FlatStyle = FlatStyle.Flat,
            BackColor = back ?? Color.FromArgb(54, 54, 62), ForeColor = Color.White,
            Margin = new Padding(3, 1, 3, 1), Font = new Font("Segoe UI Symbol", 9.5f), TabStop = false,
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += onClick;
        new ToolTip().SetToolTip(b, tip);
        return b;
    }

    private static void StyleCombo(ComboBox c)
    {
        c.FlatStyle = FlatStyle.Flat;
        c.BackColor = Color.FromArgb(54, 54, 62);
        c.ForeColor = Color.White;
        c.Margin = new Padding(3, 3, 3, 0);
    }
}
