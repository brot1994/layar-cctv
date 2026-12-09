using System.Text;

namespace LayarCctvPc;

/// <summary>Dua log teks: kejadian.log (mulai/putus/sambung ulang) dan kinerja.log (per menit, per kamera).</summary>
public static class AppLog
{
    public const string EventFile = "kejadian.log";
    public const string PerfFile = "kinerja.log";
    static readonly object L = new();

    public static void Event(string s) => Write(EventFile, s);
    public static void Perf(string s) => Write(PerfFile, s);

    static void Write(string file, string s)
    {
        lock (L)
        {
            try
            {
                Directory.CreateDirectory(ConfigStore.Dir);
                string p = Path.Combine(ConfigStore.Dir, file);
                File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine, Encoding.UTF8);
                if (new FileInfo(p).Length > 3_000_000)
                {
                    string t = Tail(p, 1_000_000);
                    File.WriteAllText(p, t, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    public static string Read(string file, int maxBytes)
    {
        lock (L)
        {
            try
            {
                string p = Path.Combine(ConfigStore.Dir, file);
                return File.Exists(p) ? Tail(p, maxBytes) : "(log masih kosong)";
            }
            catch (Exception e) { return "Gagal baca log: " + e.Message; }
        }
    }

    public static void Clear()
    {
        lock (L)
        {
            foreach (var f in new[] { EventFile, PerfFile })
                try { File.Delete(Path.Combine(ConfigStore.Dir, f)); } catch { }
        }
    }

    static string Tail(string p, int max)
    {
        using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long start = Math.Max(0, fs.Length - max);
        fs.Seek(start, SeekOrigin.Begin);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        string s = sr.ReadToEnd();
        if (start > 0)
        {
            int nl = s.IndexOf('\n');
            if (nl >= 0) s = s[(nl + 1)..];
        }
        return s;
    }
}
