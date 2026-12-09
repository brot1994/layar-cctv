using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LayarCctvPc;

/// <summary>
/// Server HTTP kecil di atas TcpListener (tanpa HttpListener, jadi tidak butuh hak admin / urlacl).
/// Mendengar di semua alamat supaya halaman setting juga bisa dibuka dari laptop.
/// </summary>
public sealed class HttpServer
{
    public sealed record Req(string Method, string Path, Dictionary<string, string> Query, string Body);

    public sealed class Resp
    {
        public int Status = 200;
        public string Type = "text/plain; charset=utf-8";
        public byte[] Body = Array.Empty<byte>();
        public Dictionary<string, string> Headers = new();

        public static Resp Text(string s, string type = "text/plain; charset=utf-8", int status = 200)
            => new() { Status = status, Type = type, Body = Encoding.UTF8.GetBytes(s ?? "") };
        public static Resp Json(string s, int status = 200) => Text(s, "application/json; charset=utf-8", status);
        public static Resp Html(string s, int status = 200) => Text(s, "text/html; charset=utf-8", status);
    }

    readonly Func<Req, Task<Resp>> handler;
    TcpListener listener;
    public int Port { get; private set; }

    public HttpServer(Func<Req, Task<Resp>> handler) { this.handler = handler; }

    /// <summary>Pakai port bebas pertama dari daftar.</summary>
    public bool Start(params int[] ports)
    {
        foreach (int p in ports)
        {
            try
            {
                var l = new TcpListener(IPAddress.Any, p);
                l.Start();
                listener = l;
                Port = p;
                _ = Loop();
                return true;
            }
            catch { }
        }
        return false;
    }

    async Task Loop()
    {
        while (true)
        {
            TcpClient c;
            try { c = await listener.AcceptTcpClientAsync(); }
            catch { return; }
            _ = Task.Run(() => Handle(c));
        }
    }

    static int FindHeaderEnd(byte[] b, int len)
    {
        for (int i = 3; i < len; i++)
            if (b[i - 3] == 13 && b[i - 2] == 10 && b[i - 1] == 13 && b[i] == 10) return i - 3;
        return -1;
    }

    async Task Handle(TcpClient c)
    {
        using (c)
        {
            try
            {
                c.ReceiveTimeout = 10000;
                c.SendTimeout = 10000;
                var s = c.GetStream();
                var buf = new MemoryStream();
                var tmp = new byte[8192];
                int headerEnd = -1;
                using var cts = new CancellationTokenSource(15000);
                while (headerEnd < 0)
                {
                    int n = await s.ReadAsync(tmp.AsMemory(0, tmp.Length), cts.Token);
                    if (n <= 0) return;
                    buf.Write(tmp, 0, n);
                    headerEnd = FindHeaderEnd(buf.GetBuffer(), (int)buf.Length);
                    if (headerEnd < 0 && buf.Length > 65536) return;
                }
                byte[] all = buf.ToArray();
                string head = Encoding.ASCII.GetString(all, 0, headerEnd);
                string[] lines = head.Split("\r\n");
                string[] first = lines[0].Split(' ');
                string method = first[0].ToUpperInvariant();
                string target = first.Length > 1 ? first[1] : "/";
                int len = 0;
                foreach (var h in lines.Skip(1))
                {
                    int ci = h.IndexOf(':');
                    if (ci > 0 && h[..ci].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(h[(ci + 1)..].Trim(), out len);
                }
                if (len < 0 || len > 5_000_000) return;
                var body = new MemoryStream();
                body.Write(all, headerEnd + 4, all.Length - headerEnd - 4);
                while (body.Length < len)
                {
                    int n = await s.ReadAsync(tmp.AsMemory(0, tmp.Length), cts.Token);
                    if (n <= 0) break;
                    body.Write(tmp, 0, n);
                }

                string path = target, qs = "";
                int qi = target.IndexOf('?');
                if (qi >= 0) { path = target[..qi]; qs = target[(qi + 1)..]; }

                Resp r;
                try { r = await handler(new Req(method, path, ParseQuery(qs), Encoding.UTF8.GetString(body.ToArray()))); }
                catch (Exception e) { r = Resp.Text("error: " + e.Message, status: 500); }

                var sb = new StringBuilder();
                sb.Append("HTTP/1.1 ").Append(r.Status).Append(r.Status == 200 ? " OK" : " Error").Append("\r\n");
                sb.Append("Content-Type: ").Append(r.Type).Append("\r\n");
                sb.Append("Content-Length: ").Append(r.Body.Length).Append("\r\n");
                sb.Append("Cache-Control: no-store\r\nConnection: close\r\n");
                foreach (var kv in r.Headers) sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
                sb.Append("\r\n");
                byte[] hb = Encoding.ASCII.GetBytes(sb.ToString());
                await s.WriteAsync(hb);
                if (method != "HEAD") await s.WriteAsync(r.Body);
                await s.FlushAsync();
            }
            catch { }
        }
    }

    static Dictionary<string, string> ParseQuery(string qs)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int e = part.IndexOf('=');
            string k = e >= 0 ? part[..e] : part;
            string v = e >= 0 ? part[(e + 1)..] : "";
            try
            {
                d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
            }
            catch { }
        }
        return d;
    }
}
