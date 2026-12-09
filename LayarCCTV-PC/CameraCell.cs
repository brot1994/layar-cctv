using LibVLCSharp.Shared;
using LibVLCSharp.WinForms;

namespace LayarCctvPc;

/// <summary>
/// Satu kotak kamera: VideoView LibVLC + label status. Sambung ulang otomatis,
/// turun kualitas (main -> mid -> sub) bila stream gagal atau resolusinya di atas 1080p.
/// Semua perintah Play/Stop dijalankan di thread latar (berurutan) supaya UI tidak macet.
/// </summary>
public sealed class CameraCell : Panel
{
    public readonly Camera Cam;
    readonly Config cfg;
    readonly LibVLC lib;
    readonly MediaPlayer mp;
    readonly VideoView vv;
    readonly Label lbl;
    string[] chain;
    string[] names;
    readonly string[] baseChain, baseNames, mainChain, mainNames;
    bool boosted;

    Media media;
    int level;
    bool alive = true;
    bool resChecked;
    bool loggedDown;
    int failStreak;
    public string State { get; private set; } = "mulai";
    DateTime stateSince = DateTime.Now;
    DateTime lastProgress = DateTime.Now;
    int lastDecoded = -1;

    // statistik untuk log kinerja
    public int Reconnects { get; private set; }
    int prevDisp = -1, prevLost = -1;
    DateTime prevStatT = DateTime.Now;

    readonly object qlock = new();
    Task queue = Task.CompletedTask;

    public event EventHandler CellDoubleClick;

    public CameraCell(Camera cam, Config cfg, LibVLC lib)
    {
        Cam = cam;
        this.cfg = cfg;
        this.lib = lib;
        baseChain = cam.Chain(cfg);
        baseNames = baseChain.Select((_, i) => Camera.LevelName(cam, i)).ToArray();
        if (string.IsNullOrEmpty(cam.Path))
        {
            mainChain = new[] { cam.UrlFor(cfg, "main"), cam.UrlFor(cfg, "mid"), cam.UrlFor(cfg, "sub") };
            mainNames = new[] { "main", "mid", "sub" };
        }
        else { mainChain = baseChain; mainNames = baseNames; }
        chain = baseChain;
        names = baseNames;
        BackColor = Color.Black;
        DoubleBuffered = true;

        mp = new MediaPlayer(lib) { EnableMouseInput = false, EnableKeyInput = false, Mute = true };
        vv = new VideoView { Dock = DockStyle.Fill, BackColor = Color.Black, MediaPlayer = mp };
        lbl = new Label
        {
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.Gainsboro,
            BackColor = Color.FromArgb(28, 30, 36),
            Font = new Font("Segoe UI", 10f),
            Size = new Size(280, 56),
        };
        Controls.Add(lbl);
        Controls.Add(vv);
        lbl.BringToFront();
        ShowLabel("menyambung …");

        vv.DoubleClick += (s, e) => CellDoubleClick?.Invoke(this, EventArgs.Empty);
        lbl.DoubleClick += (s, e) => CellDoubleClick?.Invoke(this, EventArgs.Empty);
        DoubleClick += (s, e) => CellDoubleClick?.Invoke(this, EventArgs.Empty);

        mp.Playing += (s, e) => Ui(OnPlaying);
        mp.EncounteredError += (s, e) => Ui(() => Fail("error stream"));
        mp.EndReached += (s, e) => Ui(() => Fail("stream berhenti"));
    }

    string Title => string.IsNullOrWhiteSpace(Cam.Name) ? Cam.Ip + " ch" + Cam.Channel : Cam.Name;

    void Ui(Action a)
    {
        try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { }
    }

    void Bg(Action a)
    {
        lock (qlock)
        {
            queue = queue.ContinueWith(_ =>
            {
                try { a(); } catch (Exception e) { AppLog.Event("[" + Title + "] " + e.Message); }
            }, TaskScheduler.Default);
        }
    }

    void ShowLabel(string text)
    {
        lbl.Text = Title + "\n" + text;
        lbl.Visible = true;
        PlaceLabel();
    }

    void PlaceLabel()
    {
        int w = Math.Min(280, Math.Max(80, Width - 8));
        lbl.Size = new Size(w, 56);
        lbl.Location = new Point((Width - w) / 2, (Height - 56) / 2);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PlaceLabel();
        ApplyDisplay();
    }

    string Lvl(int i) => i >= 0 && i < names.Length ? names[i] : "?";

    /// <summary>Saat kamera dibesarkan: pindah ke main stream (tanpa batas 1080p); saat dikecilkan: kembali ke kualitas asal.</summary>
    public void SetBoost(bool on)
    {
        if (on == boosted || !alive) return;
        boosted = on;
        var target = on ? mainChain : baseChain;
        if (ReferenceEquals(target, chain) || target.SequenceEqual(chain) && level == 0) { chain = target; names = on ? mainNames : baseNames; return; }
        chain = target;
        names = on ? mainNames : baseNames;
        level = 0;
        failStreak = 0;
        if (State == "kosong" || State == "mulai") return;
        AppLog.Event("[" + Title + "] " + (on ? "dibesarkan, pindah ke main" : "dikecilkan, kembali ke " + Lvl(0)));
        PlayLevel();
    }

    public void Start()
    {
        if (chain.Length == 0 || string.IsNullOrWhiteSpace(Cam.Ip) && string.IsNullOrEmpty(Cam.Path))
        {
            State = "kosong";
            ShowLabel("IP belum diisi");
            return;
        }
        string pw = !string.IsNullOrEmpty(Cam.Pass) ? Cam.Pass : cfg.DefaultPass;
        if (string.IsNullOrEmpty(pw) && string.IsNullOrEmpty(Cam.Path))
        {
            // jangan coba login tanpa password: Hikvision bisa mengunci IP PC ini setelah beberapa kali gagal
            State = "kosong";
            ShowLabel("password belum diisi (tab Pengaturan)");
            return;
        }
        level = 0;
        PlayLevel();
    }

    void PlayLevel()
    {
        if (!alive) return;
        State = "menyambung";
        stateSince = DateTime.Now;
        lastDecoded = -1;
        resChecked = false;
        ShowLabel("menyambung (" + Lvl(level) + ") …");
        var opts = new List<string>
        {
            ":network-caching=" + Math.Max(100, cfg.NetworkCaching),
            ":rtsp-tcp",
            ":no-audio",
        };
        string user = Cam.UserFor(cfg), pass = Cam.PassFor(cfg);
        if (!string.IsNullOrEmpty(user))
        {
            opts.Add(":rtsp-user=" + user);
            opts.Add(":rtsp-pwd=" + pass);
        }
        if (cfg.Decoder == "sw") opts.Add(":avcodec-hw=none");
        var m = new Media(lib, chain[level], FromType.FromLocation, opts.ToArray());
        var old = media;
        media = m;
        Bg(() =>
        {
            mp.Play(m);
            old?.Dispose();
        });
    }

    void OnPlaying()
    {
        if (!alive) return;
        if (loggedDown) AppLog.Event("[" + Title + "] tersambung lagi (" + Lvl(level) + ")");
        loggedDown = false;
        failStreak = 0;
        State = "tampil";
        stateSince = DateTime.Now;
        lastProgress = DateTime.Now;
        lbl.Visible = false;
        ApplyDisplay();
    }

    void Fail(string reason)
    {
        if (!alive || State == "tunggu" || State == "kosong") return;
        bool wasPlaying = State == "tampil";
        string lvl = Lvl(level);
        string failedUrl = chain[level];
        int delay;
        if (!wasPlaying && level < chain.Length - 1)
        {
            level++;          // stream ini tidak jalan: coba kualitas di bawahnya
            delay = 1000;
        }
        else
        {
            // sambung ulang di kualitas yang sama; jeda makin panjang bila gagal terus: 5, 10, 20, 40, 60 detik
            delay = Math.Min(60000, 5000 << Math.Min(4, failStreak));
            failStreak++;
        }
        if (!loggedDown)
        {
            AppLog.Event("[" + Title + "] " + reason + " (" + lvl + "), sambung ulang. URL: " + failedUrl + " (user " + Cam.UserFor(cfg) + ", password " + Cam.PassFor(cfg).Length + " karakter)");
            loggedDown = true;
            ProbeNetwork();
        }
        Reconnects++;
        State = "tunggu";
        ShowLabel(reason + ", coba lagi " + (delay / 1000) + " dtk …");
        Task.Delay(delay).ContinueWith(_ => Ui(() =>
        {
            if (alive && State == "tunggu") PlayLevel();
        }));
    }

    static string Masked(string url)
    {
        int at = url.IndexOf('@');
        int c = url.IndexOf(':', 7);
        return at > 0 && c > 0 && c < at ? url[..(c + 1)] + "***" + url[at..] : url;
    }

    /// <summary>Cek apakah port RTSP kamera bisa dijangkau dari PC ini (beda masalah jaringan vs pemutar).</summary>
    void ProbeNetwork()
    {
        string host = Cam.Ip, t = Title;
        int port = Cam.Port;
        if (string.IsNullOrWhiteSpace(host)) return;
        Task.Run(async () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var tc = new System.Net.Sockets.TcpClient();
                using var cts = new CancellationTokenSource(3000);
                await tc.ConnectAsync(host, port, cts.Token);
                AppLog.Event("[" + t + "] cek jaringan: " + host + ":" + port + " TERJANGKAU (" + sw.ElapsedMilliseconds + " ms)");
            }
            catch (Exception e)
            {
                AppLog.Event("[" + t + "] cek jaringan: " + host + ":" + port + " TIDAK terjangkau ("
                    + (e is OperationCanceledException ? "waktu habis 3 detik" : e.Message) + ")");
            }
        });
    }

    /// <summary>Dipanggil tiap 2 detik oleh jendela utama.</summary>
    public void Watch()
    {
        if (!alive) return;
        var now = DateTime.Now;
        if (State == "menyambung" && (now - stateSince).TotalSeconds > 20)
        {
            Fail("tidak ada gambar");
            return;
        }
        if (State != "tampil" || media == null) return;

        int dec;
        try { dec = media.Statistics.DecodedVideo; } catch { return; }
        if (dec != lastDecoded) { lastDecoded = dec; lastProgress = now; }
        else if ((now - lastProgress).TotalSeconds > 20) { Fail("gambar macet"); return; }

        if (!resChecked && (now - stateSince).TotalSeconds > 2)
        {
            uint w = 0, h = 0;
            try
            {
                if (mp.Size(0, ref w, ref h) && w > 0)
                {
                    resChecked = true;
                    if (!boosted && Cam.MaxRes == "1080" && (w > 1920 || h > 1088) && level < chain.Length - 1)
                    {
                        AppLog.Event("[" + Title + "] resolusi " + w + "x" + h + " > 1080p, turun ke " + Lvl(level + 1));
                        level++;
                        PlayLevel();
                    }
                }
            }
            catch { }
        }
    }

    void ApplyDisplay()
    {
        if (State != "tampil" || Width <= 0 || Height <= 0) return;
        try
        {
            switch (Cam.Display)
            {
                case "stretch":
                    mp.CropGeometry = null;
                    mp.AspectRatio = Width + ":" + Height;
                    break;
                case "crop":
                    mp.AspectRatio = null;
                    mp.CropGeometry = Width + ":" + Height;
                    break;
                default:
                    mp.AspectRatio = null;
                    mp.CropGeometry = null;
                    break;
            }
        }
        catch { }
    }

    /// <summary>Satu baris ringkas untuk log kinerja.</summary>
    public string StatsLine()
    {
        var now = DateTime.Now;
        double sec = Math.Max(1, (now - prevStatT).TotalSeconds);
        string s = Title + ": " + State + " " + Lvl(level);
        try
        {
            if (State == "tampil" && media != null)
            {
                var st = media.Statistics;
                uint w = 0, h = 0;
                mp.Size(0, ref w, ref h);
                double fps = prevDisp >= 0 ? (st.DisplayedPictures - prevDisp) / sec : 0;
                int lost = prevLost >= 0 ? st.LostPictures - prevLost : 0;
                s += " " + w + "x" + h + " " + fps.ToString("0.0") + "fps buang=" + Math.Max(0, lost)
                     + " " + (st.InputBitrate * 8000).ToString("0") + "kbps";
                prevDisp = st.DisplayedPictures;
                prevLost = st.LostPictures;
            }
            else { prevDisp = -1; prevLost = -1; }
        }
        catch { }
        prevStatT = now;
        s += " putus=" + Reconnects;
        return s;
    }

    /// <summary>Hentikan stream di latar, lalu panggil done di thread UI.</summary>
    public void Shutdown(Action done)
    {
        alive = false;
        var m = media;
        media = null;
        Bg(() => mp.Stop());
        lock (qlock)
        {
            queue = queue.ContinueWith(_ =>
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        try { vv.MediaPlayer = null; } catch { }
                        Task.Run(() => { try { mp.Dispose(); m?.Dispose(); } catch { } });
                        done?.Invoke();
                    }));
                }
                catch { done?.Invoke(); }
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Hentikan langsung (dipakai saat aplikasi ditutup).</summary>
    public void StopNow()
    {
        alive = false;
        try { mp.Stop(); } catch { }
    }
}
