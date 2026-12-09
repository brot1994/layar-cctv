using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LibVLCSharp.Shared;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LayarCctvPc;

public sealed class MainForm : Form
{
    static readonly int[] Ports = { 8090, 8080, 8081, 8888, 9090 };
    static readonly Color BarBg = Color.FromArgb(22, 24, 30);
    static readonly Color BtnBg = Color.FromArgb(43, 50, 64);
    static readonly Color BtnOn = Color.FromArgb(37, 99, 235);

    // ---- UI ----
    readonly Panel top;
    readonly Panel host;      // area tampilan (CCTV / web)
    readonly Label lblMsg;
    readonly Label lblNow;
    readonly Label lblAddr;
    readonly Label webErr;
    readonly Button btnView, btnSet, btnPrev, btnPause, btnNext, btnFull;
    readonly WebView2 web;    // halaman web dalam rotasi
    readonly WebView2 setWeb; // tab Pengaturan
    bool webReady, setReady, showingSettings;

    // ---- data ----
    Config cfg;
    List<Page> pages = new();
    LibVLC lib;
    readonly Dictionary<int, CctvView> cctv = new();
    int cur = -1;
    bool paused;
    Page curWeb;
    int webSeq;
    string webScripts = "";
    DateTime nextRestart = DateTime.MaxValue;

    readonly System.Windows.Forms.Timer rotTimer = new();
    readonly System.Windows.Forms.Timer refreshTimer = new();
    readonly System.Windows.Forms.Timer watchTimer = new() { Interval = 2000 };
    readonly System.Windows.Forms.Timer perfTimer = new() { Interval = 60000 };
    HttpServer server;
    static readonly HttpClient http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(4) };

    // ---- layar penuh ----
    bool fullscreen;
    FormWindowState prevState;
    Rectangle prevBounds;

    public MainForm()
    {
        Text = "Layar CCTV";
        BackColor = Color.Black;
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(480, 320);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var ws = WinState.Load();
        var b = new Rectangle(ws.X, ws.Y, Math.Max(480, ws.W), Math.Max(320, ws.H));
        if (ws.X == -1 || !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(b)))
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            b = new Rectangle(wa.X + (wa.Width - 1280) / 2, wa.Y + (wa.Height - 760) / 2, 1280, 760);
            b.Intersect(wa);
        }
        Bounds = b;
        if (ws.Max) WindowState = FormWindowState.Maximized;

        // ---- bar atas ----
        top = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = BarBg };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = BarBg,
            Padding = new Padding(4, 4, 0, 0), AutoScroll = false,
        };
        btnView = Btn("Tampilan", (s, e) => ShowDisplay());
        btnSet = Btn("Pengaturan", (s, e) => ShowSettings());
        btnPrev = Btn("◀", (s, e) => DoControl("prev", -1));
        btnPause = Btn("❚❚ Jeda", (s, e) => DoControl(paused ? "resume" : "pause", -1));
        btnNext = Btn("▶", (s, e) => DoControl("next", -1));
        btnFull = Btn("Layar penuh (F11)", (s, e) => ToggleFullscreen());
        lblNow = new Label
        {
            AutoSize = true, ForeColor = Color.Gainsboro, BackColor = BarBg,
            Font = new Font("Segoe UI", 9.5f), Margin = new Padding(10, 6, 0, 0), Text = "-",
        };
        flow.Controls.AddRange(new Control[] { btnView, btnSet, Sep(), btnPrev, btnPause, btnNext, btnFull, lblNow });
        lblAddr = new Label
        {
            Dock = DockStyle.Right, AutoSize = true, ForeColor = Color.FromArgb(138, 180, 248), BackColor = BarBg,
            Font = new Font("Segoe UI", 9f), Padding = new Padding(0, 10, 10, 0), Cursor = Cursors.Hand,
        };
        lblAddr.Click += (s, e) => ShowSettings();
        top.Controls.Add(flow);
        top.Controls.Add(lblAddr);

        // ---- area tampilan ----
        host = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
        lblMsg = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Silver,
            BackColor = Color.Black, Font = new Font("Segoe UI", 14f), Visible = false,
        };
        web = new WebView2 { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = Color.Black };
        webErr = new Label
        {
            Dock = DockStyle.Bottom, Height = 34, TextAlign = ContentAlignment.MiddleCenter, Visible = false,
            ForeColor = Color.White, BackColor = Color.FromArgb(127, 29, 29), Font = new Font("Segoe UI", 10f),
        };
        host.Controls.Add(lblMsg);
        host.Controls.Add(web);
        host.Controls.Add(webErr);
        web.Resize += (s, e) => ApplyZoom();

        setWeb = new WebView2 { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = Color.FromArgb(15, 17, 21) };

        Controls.Add(host);
        Controls.Add(setWeb);
        Controls.Add(top);

        rotTimer.Tick += (s, e) => { rotTimer.Stop(); Advance(1); };
        refreshTimer.Tick += (s, e) => { if (curWeb != null && webReady) { try { web.CoreWebView2.Reload(); } catch { } } };
        watchTimer.Tick += (s, e) => OnWatch();
        perfTimer.Tick += (s, e) => WritePerf();

        Load += OnLoadAsync;
        FormClosing += OnClosing;
        UpdateButtons();
    }

    static Button Btn(string text, EventHandler click)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = BtnBg, ForeColor = Color.White,
            Font = new Font("Segoe UI", 9f), Height = 27, Margin = new Padding(2, 0, 2, 0), Cursor = Cursors.Hand,
            TabStop = false,
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += click;
        return b;
    }

    static Control Sep() => new Panel { Width = 12, Height = 20, BackColor = BarBg, Margin = new Padding(0) };

    // ============================== mulai & tutup ==============================

    async void OnLoadAsync(object sender, EventArgs e)
    {
        AppLog.Event("=== Layar CCTV PC mulai (versi " + Application.ProductVersion + ") ===");
        try
        {
            Core.Initialize();
            lib = new LibVLC("--no-osd", "--no-video-title-show", "--no-snapshot-preview");
            lib.Log += OnVlcLog;
            AppLog.Event("LibVLC " + lib.Version + ", dekoder " + ConfigStore.Load().Decoder);
        }
        catch (Exception ex)
        {
            AppLog.Event("LibVLC gagal dimuat: " + ex.Message);
            MessageBox.Show(this, "Pemutar video (LibVLC) gagal dimuat:\n" + ex.Message, "Layar CCTV");
        }

        server = new HttpServer(HandleHttp);
        if (server.Start(Ports))
        {
            AppLog.Event("Halaman setting di port " + server.Port);
            UpdateAddr();
        }
        else
        {
            lblAddr.Text = "Port 8090/8080/8081/8888/9090 terpakai semua";
            AppLog.Event("server setting gagal: semua port terpakai");
        }

        StartRotation(-1);
        watchTimer.Start();
        perfTimer.Start();

        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(ConfigStore.Dir, "WebView2"),
                new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
            await web.EnsureCoreWebView2Async(env);
            SetupWeb();
            webReady = true;
            if (curWeb != null) NavigateWeb();
            await setWeb.EnsureCoreWebView2Async(env);
            SetupSettingsWeb();
            setReady = true;
            if (showingSettings) OpenSettingsPage();
        }
        catch (Exception ex)
        {
            AppLog.Event("WebView2 gagal: " + ex.Message);
            lblMsg.Text = "WebView2 (Microsoft Edge) tidak tersedia:\n" + ex.Message;
        }
    }

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        try
        {
            var ws = new WinState();
            var r = fullscreen ? prevBounds : (WindowState == FormWindowState.Normal ? Bounds : RestoreBounds);
            ws.X = r.X; ws.Y = r.Y; ws.W = r.Width; ws.H = r.Height;
            ws.Max = fullscreen ? prevState == FormWindowState.Maximized : WindowState == FormWindowState.Maximized;
            ws.Save();
        }
        catch { }
        AppLog.Event("Layar CCTV PC ditutup");
        watchTimer.Stop();
        rotTimer.Stop();
        Hide();
        var cells = cctv.Values.SelectMany(v => v.Cells).ToList();
        try { Task.WaitAll(cells.Select(c => Task.Run(c.StopNow)).ToArray(), 3000); } catch { }
    }

    void UpdateAddr()
    {
        if (server == null || server.Port == 0) return;
        var ips = LocalIps();
        lblAddr.Text = ips.Count > 0 ? "Setting dari laptop: http://" + ips[0] + ":" + server.Port : "Setting: http://localhost:" + server.Port;
    }

    static List<string> LocalIps()
    {
        var list = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.Description.Contains("Tailscale", StringComparison.OrdinalIgnoreCase)
                    || ni.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                    || ni.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
                        list.Add(a.Address.ToString());
            }
        }
        catch { }
        return list;
    }

    // ============================== tab Tampilan / Pengaturan ==============================

    void ShowDisplay()
    {
        showingSettings = false;
        setWeb.Visible = false;
        host.Visible = true;
        UpdateButtons();
    }

    void ShowSettings()
    {
        if (fullscreen) ToggleFullscreen();
        showingSettings = true;
        host.Visible = false;
        setWeb.Visible = true;
        setWeb.BringToFront();
        UpdateButtons();
        if (setReady) OpenSettingsPage();
    }

    void OpenSettingsPage()
    {
        if (server == null || server.Port == 0) return;
        try { setWeb.CoreWebView2.Navigate("http://localhost:" + server.Port + "/"); } catch { }
    }

    void SetupSettingsWeb()
    {
        var c = setWeb.CoreWebView2;
        c.Settings.IsStatusBarEnabled = false;
        c.NewWindowRequested += (s, e) =>
        {
            e.Handled = true;
            try { Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true }); } catch { }
        };
    }

    void UpdateButtons()
    {
        btnView.BackColor = showingSettings ? BtnBg : BtnOn;
        btnSet.BackColor = showingSettings ? BtnOn : BtnBg;
        btnPause.Text = paused ? "▶ Lanjut" : "❚❚ Jeda";
    }

    // ============================== layar penuh ==============================

    void ToggleFullscreen()
    {
        if (!fullscreen)
        {
            if (showingSettings) ShowDisplay();
            prevState = WindowState;
            prevBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            top.Visible = false;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = Screen.FromControl(this).Bounds;
            fullscreen = true;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            top.Visible = true;
            Bounds = prevBounds;
            WindowState = prevState;
            fullscreen = false;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F11:
                ToggleFullscreen();
                return true;
            case Keys.Escape when fullscreen:
                ToggleFullscreen();
                return true;
            case Keys.Right when !showingSettings:
                DoControl("next", -1);
                return true;
            case Keys.Left when !showingSettings:
                DoControl("prev", -1);
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ============================== rotasi ==============================

    /// <summary>Muat ulang config, buang semua stream, mulai rotasi (keep = halaman yang dipertahankan, -1 = dari awal).</summary>
    void StartRotation(int keep)
    {
        rotTimer.Stop();
        cfg = ConfigStore.Load();
        pages = cfg.Pages;
        foreach (var v in cctv.Values) v.Shutdown();
        cctv.Clear();
        lock (vlcSeen) vlcSeen.Clear();
        paused = false;
        nextRestart = cfg.RestartHours > 0 ? DateTime.Now.AddHours(cfg.RestartHours) : DateTime.MaxValue;
        UpdateButtons();
        if (keep >= 0 && keep < pages.Count && pages[keep].IsActiveNow())
        {
            cur = keep;
            ShowPage(cur);
            ScheduleNext();
            return;
        }
        cur = -1;
        Advance(1);
    }

    void Advance(int dir)
    {
        rotTimer.Stop();
        CurrentCctv()?.ExitFull();
        int n = pages.Count;
        if (n == 0)
        {
            cur = -1;
            ShowMessage("Belum ada halaman.\n\nBuka tab Pengaturan untuk menambah kamera / halaman web,\natau impor pengaturan dari TV.");
            return;
        }
        int active = pages.Count(p => p.IsActiveNow());
        int found = -1;
        for (int i = 1; i <= n && found < 0; i++)
        {
            int idx = (((cur + dir * i) % n) + n) % n;
            if (pages[idx].IsActiveNow()) found = idx;
        }
        if (found < 0)
        {
            cur = -1;
            ShowMessage("Tidak ada halaman yang aktif saat ini (di luar jam tayang).");
            if (!paused) { rotTimer.Interval = 30000; rotTimer.Start(); }
            return;
        }
        if (found == cur && active == 1 && !lblMsg.Visible)
        {
            ScheduleNext();
            return;
        }
        cur = found;
        ShowPage(cur);
        ScheduleNext();
    }

    void ScheduleNext()
    {
        rotTimer.Stop();
        if (paused || cur < 0 || cur >= pages.Count) return;
        if (CurrentCctv()?.Full >= 0) return;
        int active = pages.Count(p => p.IsActiveNow());
        int d = Math.Max(5, pages[cur].Duration) * 1000;
        if (active <= 1) d = Math.Max(d, 30000);
        rotTimer.Interval = d;
        rotTimer.Start();
    }

    CctvView CurrentCctv() => cur >= 0 && cctv.TryGetValue(cur, out var v) && v.Visible ? v : null;

    void ShowMessage(string text)
    {
        HideWeb();
        foreach (var v in cctv.Values) v.Visible = false;
        lblMsg.Text = text;
        lblMsg.Visible = true;
        lblMsg.BringToFront();
        lblNow.Text = "-";
    }

    void ShowPage(int i)
    {
        var p = pages[i];
        lblMsg.Visible = false;
        lblNow.Text = "Halaman " + (i + 1) + " dari " + pages.Count + " — " + p.Title();
        if (p.IsWeb)
        {
            foreach (var kv in cctv.ToList())
            {
                kv.Value.Visible = false;
                if (!cfg.KeepCctv) { kv.Value.Shutdown(); cctv.Remove(kv.Key); }
            }
            ShowWeb(p);
            return;
        }

        HideWeb();
        foreach (var kv in cctv.ToList())
        {
            if (kv.Key == i) continue;
            kv.Value.Visible = false;
            if (!cfg.KeepCctv) { kv.Value.Shutdown(); cctv.Remove(kv.Key); }
        }
        if (!cctv.TryGetValue(i, out var view))
        {
            if (lib == null) { ShowMessage("Pemutar video (LibVLC) tidak tersedia."); return; }
            view = new CctvView(p, cfg, lib) { Dock = DockStyle.Fill };
            view.FullChanged += (s, e) => { if (view.Full >= 0) rotTimer.Stop(); else ScheduleNext(); };
            cctv[i] = view;
            host.Controls.Add(view);
            view.BringToFront();
            view.StartAll();
        }
        view.Visible = true;
        view.BringToFront();
        if (p.Cameras.Count == 0) ShowMessage("Halaman CCTV ini belum punya kamera. Tambahkan di tab Pengaturan.");
    }

    void DoControl(string cmd, int idx)
    {
        switch (cmd)
        {
            case "next": Advance(1); break;
            case "prev": Advance(-1); break;
            case "pause": paused = true; rotTimer.Stop(); break;
            case "resume": paused = false; ScheduleNext(); break;
            case "unfull": CurrentCctv()?.ExitFull(); break;
            case "fullcam":
            {
                int pi = idx / 100, ci = idx % 100;
                if (pi >= 0 && pi < pages.Count && !pages[pi].IsWeb && ci < pages[pi].Cameras.Count)
                {
                    rotTimer.Stop();
                    if (pi != cur || CurrentCctv() == null) { cur = pi; ShowPage(cur); }
                    CurrentCctv()?.EnterFull(ci);
                }
                break;
            }
            case "show":
                if (idx >= 0 && idx < pages.Count)
                {
                    CurrentCctv()?.ExitFull();
                    cur = idx;
                    ShowPage(cur);
                    ScheduleNext();
                }
                break;
        }
        UpdateButtons();
    }

    string StatusJson()
    {
        var full = CurrentCctv()?.Full ?? -1;
        return JsonSerializer.Serialize(new
        {
            current = cur,
            count = pages.Count,
            title = cur >= 0 && cur < pages.Count ? pages[cur].Title() : "",
            paused,
            full,
        });
    }

    // ============================== halaman web ==============================

    const string StretchJs =
        "(function(){if(window.__agiStretch)return;window.__agiStretch=1;var busy=false;" +
        "function f(){if(busy)return;busy=true;try{var H=window.innerHeight,best=null,ba=0;" +
        "var ts=document.getElementsByTagName('table');" +
        "for(var i=0;i<ts.length;i++){if(ts[i].getElementsByTagName('table').length)continue;var r=ts[i].getBoundingClientRect();var a=r.width*r.height;" +
        "if(a>ba){ba=a;best=ts[i];}}" +
        "if(best){var r=best.getBoundingClientRect();var top=r.top+window.pageYOffset;var want=H-top-10;" +
        "if(want>r.height+4||(best.__agiH&&Math.abs(r.height-best.__agiH)>3&&want>0)){" +
        "best.style.setProperty('height',want+'px','important');best.__agiH=want;}}" +
        "}catch(e){}busy=false;}" +
        "f();setInterval(f,250);" +
        "try{new MutationObserver(function(){setTimeout(f,0);}).observe(document.documentElement," +
        "{childList:true,subtree:true,attributes:true,attributeFilter:['style','class']});}catch(e){}" +
        "window.addEventListener('resize',f);})();";

    void SetupWeb()
    {
        var c = web.CoreWebView2;
        c.Settings.IsStatusBarEnabled = false;
        c.Settings.IsZoomControlEnabled = false;
        c.ServerCertificateErrorDetected += (s, e) =>
        {
            if (curWeb != null && curWeb.IgnoreSsl) e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
        };
        c.NewWindowRequested += (s, e) =>
        {
            e.Handled = true;
            try { c.Navigate(e.Uri); } catch { }
        };
        c.DOMContentLoaded += (s, e) => RunWebScripts();
        c.ProcessFailed += (s, e) =>
        {
            AppLog.Event("WebView2 proses gagal: " + e.ProcessFailedKind + ", muat ulang");
            BeginInvoke(new Action(() => { if (curWeb != null) NavigateWeb(); }));
        };
        web.NavigationCompleted += (s, e) =>
        {
            if (curWeb == null) return;
            if (e.IsSuccess)
            {
                webErr.Visible = false;
                ApplyZoom();
                RunWebScripts();
                return;
            }
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
            bool cert = e.WebErrorStatus.ToString().StartsWith("Certificate");
            webErr.Text = cert
                ? "Sertifikat tidak valid. Centang \"Abaikan error sertifikat\" di pengaturan bila ini situs internal."
                : "Gagal memuat halaman (" + e.WebErrorStatus + "). Mencoba lagi …";
            webErr.Visible = true;
            webErr.BringToFront();
            int seq = webSeq;
            Task.Delay(15000).ContinueWith(_ =>
            {
                try { BeginInvoke(new Action(() => { if (seq == webSeq && curWeb != null) NavigateWeb(); })); } catch { }
            });
        };
    }

    void ShowWeb(Page p)
    {
        curWeb = p;
        webSeq++;
        string custom = string.IsNullOrWhiteSpace(p.CustomJs) ? "" : "(function(){try{\n" + p.CustomJs + "\n}catch(e){}})();";
        webScripts = custom + (p.Stretch ? StretchJs : "");
        web.Visible = true;
        web.BringToFront();
        refreshTimer.Stop();
        if (p.RefreshMin > 0) { refreshTimer.Interval = p.RefreshMin * 60000; refreshTimer.Start(); }
        if (webReady) NavigateWeb();
    }

    void NavigateWeb()
    {
        if (curWeb == null || !webReady) return;
        webErr.Visible = false;
        ApplyZoom();
        string u = curWeb.Url.Trim();
        if (u.Length > 0 && !Regex.IsMatch(u, @"^[a-zA-Z][a-zA-Z0-9+.\-]*:")) u = "http://" + u;
        try { web.CoreWebView2.Navigate(u.Length > 0 ? u : "about:blank"); }
        catch (Exception ex) { webErr.Text = "Alamat tidak valid: " + ex.Message; webErr.Visible = true; webErr.BringToFront(); }
    }

    void HideWeb()
    {
        refreshTimer.Stop();
        webErr.Visible = false;
        if (curWeb == null) return;
        curWeb = null;
        webSeq++;
        web.Visible = false;
        if (webReady) { try { web.CoreWebView2.Navigate("about:blank"); } catch { } }
    }

    async void RunWebScripts()
    {
        if (curWeb == null || !webReady || string.IsNullOrEmpty(webScripts)) return;
        try { await web.CoreWebView2.ExecuteScriptAsync(webScripts); } catch { }
    }

    void ApplyZoom()
    {
        if (curWeb == null || !webReady || web.Width <= 0) return;
        double dipW = web.Width * 96.0 / Math.Max(96, DeviceDpi);
        double z = curWeb.ViewWidth > 0 ? dipW / curWeb.ViewWidth : 1.0;
        if (curWeb.Zoom > 0) z *= curWeb.Zoom / 100.0;
        z = Math.Clamp(z, 0.25, 5.0);
        try { if (Math.Abs(web.ZoomFactor - z) > 0.001) web.ZoomFactor = z; } catch { }
    }

    // ============================== pesan LibVLC ==============================

    readonly Dictionary<string, DateTime> vlcSeen = new();
    static readonly Regex SecretRx = new(@"(://[^:/@\s]*:)[^@\s]*@", RegexOptions.Compiled);
    int vlcCount;
    DateTime vlcHour = DateTime.Now;

    /// <summary>Catat pesan error / peringatan penting dari LibVLC ke riwayat kejadian (tanpa banjir).</summary>
    void OnVlcLog(object sender, LogEventArgs e)
    {
        try
        {
            string mod = e.Module ?? "";
            string m = e.Message ?? "";
            bool rtspMod = mod == "live555" || mod == "satip";
            if (e.Level < LogLevel.Warning && !rtspMod) return;
            if (e.Level == LogLevel.Warning && !rtspMod)
            {
                string low = (mod + " " + m).ToLowerInvariant();
                if (!(low.Contains("live555") || low.Contains("rtsp") || low.Contains("auth") || low.Contains("connect")
                      || low.Contains("d3d11") || low.Contains("dxva") || low.Contains("hw") || low.Contains("timeout")
                      || low.Contains("access") || low.Contains("tcp"))) return;
            }
            string key = mod + "|" + m;
            lock (vlcSeen)
            {
                var now = DateTime.Now;
                if ((now - vlcHour).TotalHours >= 1) { vlcHour = now; vlcCount = 0; }
                if (vlcCount > 300) return;
                if (vlcSeen.TryGetValue(key, out var t) && (now - t).TotalMinutes < 2) return;
                vlcSeen[key] = now;
                vlcCount++;
            }
            m = SecretRx.Replace(m, "$1***@");
            if (m.Length > 300) m = m[..300];
            string lv = e.Level == LogLevel.Error ? "ERROR" : e.Level == LogLevel.Warning ? "warn" : "info";
            AppLog.Event("[vlc " + lv + " " + mod + "] " + m);
        }
        catch { }
    }

    // ============================== pengawas & log ==============================

    void OnWatch()
    {
        foreach (var v in cctv.Values) v.Watch();
        if (DateTime.Now >= nextRestart)
        {
            AppLog.Event("Sambung ulang terjadwal (tiap " + cfg.RestartHours + " jam)");
            StartRotation(cur);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FILETIME { public uint Low, High; public ulong V => ((ulong)High << 32) | Low; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    TimeSpan prevProc = TimeSpan.Zero;
    DateTime prevPerfT = DateTime.MinValue;
    ulong prevIdle, prevTotal;

    void WritePerf()
    {
        try
        {
            var now = DateTime.Now;
            var proc = Process.GetCurrentProcess();
            var cpuT = proc.TotalProcessorTime;
            string appCpu = "-", sysCpu = "-";
            if (prevPerfT != DateTime.MinValue)
            {
                double el = (now - prevPerfT).TotalMilliseconds * Environment.ProcessorCount;
                appCpu = (100.0 * (cpuT - prevProc).TotalMilliseconds / el).ToString("0.0") + "%";
            }
            if (GetSystemTimes(out var idle, out var k, out var u))
            {
                ulong total = k.V + u.V;
                if (prevTotal > 0 && total > prevTotal)
                    sysCpu = (100.0 * (1.0 - (double)(idle.V - prevIdle) / (total - prevTotal))).ToString("0.0") + "%";
                prevIdle = idle.V; prevTotal = total;
            }
            prevProc = cpuT;
            prevPerfT = now;
            var parts = new List<string>
            {
                "cpu app=" + appCpu + " pc=" + sysCpu + " mem=" + (proc.WorkingSet64 / 1048576) + "MB",
                "halaman=" + (cur + 1) + "/" + pages.Count + (paused ? " (jeda)" : ""),
            };
            foreach (var kv in cctv.OrderBy(k => k.Key))
                foreach (var c in kv.Value.Cells) parts.Add(c.StatsLine());
            AppLog.Perf(string.Join(" | ", parts));
        }
        catch (Exception ex) { AppLog.Perf("log gagal: " + ex.Message); }
    }

    // ============================== server pengaturan ==============================

    T OnUi<T>(Func<T> f) => InvokeRequired ? (T)Invoke(f) : f();

    async Task<HttpServer.Resp> HandleHttp(HttpServer.Req r)
    {
        switch (r.Path)
        {
            case "/config":
            {
                var resp = HttpServer.Resp.Json(ConfigStore.Load().ToJson());
                if (r.Query.ContainsKey("download"))
                    resp.Headers["Content-Disposition"] = "attachment; filename=\"layar-cctv-pc-" + DateTime.Now.ToString("yyyyMMdd") + ".json\"";
                return resp;
            }
            case "/save" when r.Method == "POST":
                try
                {
                    var c = Config.FromJson(r.Body);
                    ConfigStore.Save(c);
                    AppLog.Event("Pengaturan disimpan (" + c.Pages.Count + " halaman)");
                    BeginInvoke(new Action(() => StartRotation(-1)));
                    return HttpServer.Resp.Json("{\"ok\":true}");
                }
                catch (Exception e)
                {
                    return HttpServer.Resp.Json(JsonSerializer.Serialize(new { ok = false, error = e.Message }), 400);
                }
            case "/status":
                return HttpServer.Resp.Json(OnUi(StatusJson));
            case "/ctl":
            {
                r.Query.TryGetValue("cmd", out var cmd);
                int idx = -1;
                if (r.Query.TryGetValue("i", out var si)) int.TryParse(si, out idx);
                return HttpServer.Resp.Json(OnUi(() => { DoControl(cmd ?? "", idx); return StatusJson(); }));
            }
            case "/log":
            {
                if (r.Query.ContainsKey("clear")) { AppLog.Clear(); AppLog.Event("Log dihapus"); }
                bool ev = r.Query.TryGetValue("events", out var e1) && e1 == "1";
                var resp = HttpServer.Resp.Text(ev ? AppLog.Read(AppLog.EventFile, 300 * 1024) : AppLog.Read(AppLog.PerfFile, 900 * 1024));
                resp.Headers["Content-Disposition"] = "inline; filename=\"" + (ev ? "kejadian" : "kinerja") + "-layar-pc.txt\"";
                return resp;
            }
            case "/info":
                return HttpServer.Resp.Json(JsonSerializer.Serialize(new
                {
                    port = server?.Port ?? 0,
                    addr = LocalIps(),
                    version = Application.ProductVersion,
                }));
            case "/import":
            {
                r.Query.TryGetValue("ip", out var ip);
                r.Query.TryGetValue("port", out var port);
                return await ImportFromTv((ip ?? "").Trim(), (port ?? "").Trim());
            }
            case "/":
            case "/index.html":
                return HttpServer.Resp.Html(SettingHtml());
            default:
                return HttpServer.Resp.Text("tidak ditemukan", status: 404);
        }
    }

    static string settingCache;
    static string SettingHtml()
    {
        if (settingCache != null) return settingCache;
        using var s = typeof(MainForm).Assembly.GetManifestResourceStream("setting.html");
        if (s == null) return "<html><body>setting.html tidak ditemukan</body></html>";
        using var sr = new StreamReader(s);
        return settingCache = sr.ReadToEnd();
    }

    static async Task<HttpServer.Resp> ImportFromTv(string ip, string port)
    {
        if (!Regex.IsMatch(ip, @"^[A-Za-z0-9.\-]+$"))
            return HttpServer.Resp.Json(JsonSerializer.Serialize(new { ok = false, error = "IP TV tidak valid" }));
        int[] ports = int.TryParse(port, out int p0) && p0 > 0 ? new[] { p0 } : Ports;
        string last = "";
        foreach (int p in ports)
        {
            try
            {
                string s = await http.GetStringAsync("http://" + ip + ":" + p + "/config");
                if (!s.TrimStart().StartsWith("{") || !(s.Contains("\"pages\"") || s.Contains("\"cameras\"")))
                {
                    last = "port " + p + " menjawab, tapi bukan app Layar CCTV";
                    continue;
                }
                var c = Config.FromJson(s);
                AppLog.Event("Impor dari TV " + ip + ":" + p + " (" + c.Pages.Count + " halaman, belum disimpan)");
                return HttpServer.Resp.Json(JsonSerializer.Serialize(new { ok = true, port = p, config = JsonNode.Parse(c.ToJson()) }));
            }
            catch (Exception e)
            {
                last = "port " + p + ": " + (e is TaskCanceledException ? "tidak menjawab" : e.Message);
            }
        }
        return HttpServer.Resp.Json(JsonSerializer.Serialize(new
        {
            ok = false,
            error = "Tidak bisa mengambil dari TV " + ip + " (" + last + "). Pastikan PC ini satu jaringan dengan TV dan app Layar CCTV di TV sedang jalan. Bisa juga pakai impor dari file.",
        }));
    }
}
