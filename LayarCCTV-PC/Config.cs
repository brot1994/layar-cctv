using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LayarCctvPc;

/// <summary>Satu kamera / channel. Format JSON sama dengan app TV (bisa diimpor langsung).</summary>
public class Camera
{
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
    public int Port { get; set; } = 554;
    public int Channel { get; set; } = 1;
    public bool Sub { get; set; } = false;
    public string Quality { get; set; } = "main"; // main | mid | sub
    public string User { get; set; } = "";
    public string Pass { get; set; } = "";
    public string Path { get; set; } = "";
    public string Display { get; set; } = "fit"; // fit | crop | stretch
    public string MaxRes { get; set; } = "1080";  // 1080 | none

    public void Normalize()
    {
        Name ??= ""; Ip = (Ip ?? "").Trim(); User ??= ""; Pass ??= ""; Path = (Path ?? "").Trim();
        if (Port <= 0) Port = 554;
        if (Channel <= 0) Channel = 1;
        if (Quality != "main" && Quality != "mid" && Quality != "sub") Quality = Sub ? "sub" : "main";
        Sub = Quality == "sub";
        if (Display != "crop" && Display != "stretch") Display = "fit";
        if (MaxRes != "none") MaxRes = "1080";
    }

    public string UserFor(Config cfg) => !string.IsNullOrEmpty(User) ? User : cfg.DefaultUser ?? "";
    public string PassFor(Config cfg) => !string.IsNullOrEmpty(Pass) ? Pass : cfg.DefaultPass ?? "";

    /// <summary>
    /// Alamat RTSP. Di PC user/password TIDAK diselipkan di alamat (dikirim lewat opsi :rtsp-user/:rtsp-pwd),
    /// karena VLC Windows salah membaca password yang mengandung karakter khusus seperti @ (%40).
    /// </summary>
    public string UrlFor(Config cfg, string q, bool withAuth = false)
    {
        string u = UserFor(cfg);
        string p = PassFor(cfg);
        string auth = !withAuth || string.IsNullOrEmpty(u) ? "" : Uri.EscapeDataString(u) + ":" + Uri.EscapeDataString(p) + "@";
        string tail;
        if (!string.IsNullOrEmpty(Path)) tail = Path.StartsWith("/") ? Path : "/" + Path;
        else
        {
            int code = Channel * 100 + (q == "sub" ? 2 : q == "mid" ? 3 : 1);
            tail = "/Streaming/Channels/" + code;
        }
        return "rtsp://" + auth + Ip + ":" + Port + tail;
    }

    /// <summary>Urutan stream yang dicoba: kualitas pilihan lalu turun (main -> mid -> sub).</summary>
    public string[] Chain(Config cfg)
    {
        if (!string.IsNullOrEmpty(Path)) return new[] { UrlFor(cfg, Quality) };
        if (Quality == "sub") return new[] { UrlFor(cfg, "sub") };
        if (Quality == "mid") return new[] { UrlFor(cfg, "mid"), UrlFor(cfg, "sub") };
        return new[] { UrlFor(cfg, "main"), UrlFor(cfg, "mid"), UrlFor(cfg, "sub") };
    }

    public static string LevelName(Camera c, int level)
    {
        if (!string.IsNullOrEmpty(c.Path)) return "path";
        string[] all = c.Quality == "sub" ? new[] { "sub" } : c.Quality == "mid" ? new[] { "mid", "sub" } : new[] { "main", "mid", "sub" };
        return level >= 0 && level < all.Length ? all[level] : "?";
    }
}

/// <summary>Satu halaman dalam rotasi: grid CCTV atau halaman web.</summary>
public class Page
{
    public string Type { get; set; } = "cctv";
    public string Name { get; set; } = "";
    public int Duration { get; set; } = 60;
    public bool Enabled { get; set; } = true;
    public string From { get; set; } = "";
    public string To { get; set; } = "";

    // web
    public string Url { get; set; } = "";
    public int Zoom { get; set; } = 0;
    public string CustomJs { get; set; } = "";
    public bool Stretch { get; set; } = true;
    public int ViewWidth { get; set; } = 1920;
    public int RefreshMin { get; set; } = 0;
    public bool IgnoreSsl { get; set; } = false;

    // cctv
    public string Layout { get; set; } = "1+5";
    public List<Camera> Cameras { get; set; } = new();

    [JsonIgnore] public bool IsWeb => Type == "web";

    public string Title() => !string.IsNullOrEmpty(Name) ? Name : (IsWeb ? Url : "CCTV");

    public void Normalize()
    {
        Type = Type == "web" ? "web" : "cctv";
        Name ??= ""; From ??= ""; To ??= ""; Url = (Url ?? "").Trim(); CustomJs ??= "";
        Layout = Layout is "1+3" or "2x2" or "1" ? Layout : "1+5";
        if (Duration < 5) Duration = 5;
        Cameras ??= new();
        foreach (var c in Cameras) c.Normalize();
    }

    public bool IsActiveNow()
    {
        if (!Enabled) return false;
        int f = ParseMin(From), t = ParseMin(To);
        if (f < 0 || t < 0 || f == t) return true;
        var n = DateTime.Now;
        int now = n.Hour * 60 + n.Minute;
        if (f < t) return now >= f && now < t;
        return now >= f || now < t;
    }

    static int ParseMin(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return -1;
        var p = s.Trim().Split(':');
        if (!int.TryParse(p[0], out int h)) return -1;
        int m = 0;
        if (p.Length > 1 && !int.TryParse(p[1], out m)) return -1;
        if (h < 0 || h > 23 || m < 0 || m > 59) return -1;
        return h * 60 + m;
    }
}

public class Config
{
    public string DefaultUser { get; set; } = "admin";
    public string DefaultPass { get; set; } = "";
    public int NetworkCaching { get; set; } = 600;
    public int RestartHours { get; set; } = 6;     // sambung ulang semua kamera tiap N jam (0 = mati)
    public string Decoder { get; set; } = "hw";    // hw | sw
    public bool KeepCctv { get; set; } = true;     // CCTV tetap tersambung saat halaman web tampil
    public List<Page> Pages { get; set; } = new();

    static readonly JsonSerializerOptions Opts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    public static Config FromJson(string json)
    {
        var node = JsonNode.Parse(json) as JsonObject ?? throw new Exception("bukan JSON objek");
        // format lama app TV (sebelum ada rotasi): layout + cameras -> satu halaman CCTV
        if (node["pages"] == null && node["cameras"] != null)
        {
            var p = new JsonObject
            {
                ["type"] = "cctv",
                ["name"] = "CCTV",
                ["layout"] = node["layout"]?.GetValue<string>() ?? "1+5",
                ["cameras"] = node["cameras"]!.DeepClone(),
            };
            node["pages"] = new JsonArray(p);
        }
        // TV menyimpan "decoder" khusus TV; di PC kita pakai sendiri, jadi biarkan bila valid
        var c = node.Deserialize<Config>(Opts) ?? new Config();
        c.Normalize();
        return c;
    }

    public void Normalize()
    {
        DefaultUser ??= ""; DefaultPass ??= "";
        if (NetworkCaching <= 0) NetworkCaching = 600;
        if (RestartHours < 0) RestartHours = 0;
        Decoder = Decoder == "sw" ? "sw" : "hw";
        Pages ??= new();
        foreach (var p in Pages) p.Normalize();
    }

    public string ToJson() => JsonSerializer.Serialize(this, Opts);

    public static Config Default()
    {
        var c = new Config();
        var p = new Page { Type = "cctv", Name = "CCTV", Layout = "1+5" };
        p.Cameras.Add(Cam("PTZ Produksi", "10.46.10.65", 1, "main"));
        p.Cameras.Add(Cam("Kamera 100", "10.46.10.100", 1, "sub"));
        p.Cameras.Add(Cam("DVR Cam 1", "10.46.10.50", 1, "sub"));
        p.Cameras.Add(Cam("DVR Cam 2", "10.46.10.50", 2, "sub"));
        p.Cameras.Add(Cam("DVR Cam 3", "10.46.10.50", 3, "sub"));
        p.Cameras.Add(Cam("DVR Cam 4", "10.46.10.50", 4, "sub"));
        c.Pages.Add(p);
        c.Normalize();
        return c;
    }

    static Camera Cam(string n, string ip, int ch, string q) => new() { Name = n, Ip = ip, Channel = ch, Quality = q, Sub = q == "sub" };
}

public static class ConfigStore
{
    public static string Dir => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LayarCCTV-PC");
    static string FilePath => System.IO.Path.Combine(Dir, "config.json");
    static readonly object L = new();

    public static Config Load()
    {
        lock (L)
        {
            try
            {
                if (File.Exists(FilePath)) return Config.FromJson(File.ReadAllText(FilePath));
            }
            catch (Exception e) { AppLog.Event("config rusak, pakai bawaan: " + e.Message); }
            return Config.Default();
        }
    }

    public static void Save(Config c)
    {
        lock (L)
        {
            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, c.ToJson());
            File.Move(tmp, FilePath, true);
        }
    }
}

/// <summary>Ukuran & posisi jendela terakhir.</summary>
public class WinState
{
    public int X { get; set; } = -1;
    public int Y { get; set; } = -1;
    public int W { get; set; } = 1280;
    public int H { get; set; } = 760;
    public bool Max { get; set; } = false;

    static string FilePath => System.IO.Path.Combine(ConfigStore.Dir, "jendela.json");

    public static WinState Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<WinState>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new WinState();
    }

    public void Save()
    {
        try { Directory.CreateDirectory(ConfigStore.Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); }
        catch { }
    }
}
