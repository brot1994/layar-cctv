using LibVLCSharp.Shared;

namespace LayarCctvPc;

/// <summary>Satu halaman CCTV: kumpulan kotak kamera dengan layout 1+5, 1+3, 2x2 atau 1.</summary>
public sealed class CctvView : Panel
{
    public readonly Page Page;
    public readonly List<CameraCell> Cells = new();
    public int Full { get; private set; } = -1;
    const int Gap = 2;

    public event EventHandler FullChanged;

    public CctvView(Page page, Config cfg, LibVLC lib)
    {
        Page = page;
        BackColor = Color.Black;
        int cap = page.Layout switch { "1" => 1, "2x2" => 4, "1+3" => 4, _ => 6 };
        for (int i = 0; i < page.Cameras.Count && i < cap; i++)
        {
            var c = new CameraCell(page.Cameras[i], cfg, lib);
            int idx = i;
            c.CellDoubleClick += (s, e) => { if (Full >= 0) ExitFull(); else EnterFull(idx); };
            Cells.Add(c);
            Controls.Add(c);
        }
        DoLayout();
    }

    public void StartAll()
    {
        foreach (var c in Cells) c.Start();
    }

    public void EnterFull(int i)
    {
        if (i < 0 || i >= Cells.Count) return;
        if (Full >= 0 && Full != i) Cells[Full].SetBoost(false);
        Full = i;
        DoLayout();
        Cells[i].SetBoost(true);
        FullChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ExitFull()
    {
        if (Full < 0) return;
        Cells[Full].SetBoost(false);
        Full = -1;
        DoLayout();
        FullChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        DoLayout();
    }

    void DoLayout()
    {
        int W = ClientSize.Width, H = ClientSize.Height;
        if (W <= 0 || H <= 0 || Cells.Count == 0) return;
        SuspendLayout();
        if (Full >= 0)
        {
            for (int i = 0; i < Cells.Count; i++)
            {
                if (i == Full) { Cells[i].Bounds = new Rectangle(0, 0, W, H); Cells[i].Visible = true; }
                else Cells[i].Visible = false;
            }
            ResumeLayout();
            return;
        }

        var rects = new List<Rectangle>();
        switch (Page.Layout)
        {
            case "1":
                rects.Add(new Rectangle(0, 0, W, H));
                break;
            case "2x2":
                for (int r = 0; r < 2; r++)
                    for (int c = 0; c < 2; c++)
                        rects.Add(Cell(W, H, 2, 2, r, c, 1, 1));
                break;
            case "1+3":
            {
                int bw = W * 2 / 3;
                rects.Add(new Rectangle(0, 0, bw, H));
                int n = Math.Max(1, Math.Min(3, Cells.Count - 1));
                for (int i = 0; i < n; i++)
                {
                    int y0 = H * i / n, y1 = H * (i + 1) / n;
                    rects.Add(new Rectangle(bw, y0, W - bw, y1 - y0));
                }
                break;
            }
            default: // 1 besar (2x2) + 5 kecil dalam grid 3x3
                rects.Add(Cell(W, H, 3, 3, 0, 0, 2, 2));
                int[][] pos = { new[] { 0, 2 }, new[] { 1, 2 }, new[] { 2, 0 }, new[] { 2, 1 }, new[] { 2, 2 } };
                foreach (var p in pos) rects.Add(Cell(W, H, 3, 3, p[0], p[1], 1, 1));
                break;
        }
        for (int i = 0; i < Cells.Count; i++)
        {
            var r = i < rects.Count ? rects[i] : Rectangle.Empty;
            r.Inflate(-Gap, -Gap);
            Cells[i].Bounds = r;
            Cells[i].Visible = r.Width > 0;
        }
        ResumeLayout();
    }

    static Rectangle Cell(int W, int H, int rows, int cols, int r, int c, int rs, int cs)
    {
        int x0 = W * c / cols, x1 = W * (c + cs) / cols;
        int y0 = H * r / rows, y1 = H * (r + rs) / rows;
        return new Rectangle(x0, y0, x1 - x0, y1 - y0);
    }

    public void Watch()
    {
        foreach (var c in Cells) c.Watch();
    }

    /// <summary>Hentikan semua kamera di latar lalu buang panel ini.</summary>
    public void Shutdown()
    {
        Visible = false;
        int left = Cells.Count;
        if (left == 0) { Parent?.Controls.Remove(this); Dispose(); return; }
        foreach (var c in Cells)
        {
            c.Shutdown(() =>
            {
                if (--left == 0)
                {
                    try { Parent?.Controls.Remove(this); Dispose(); } catch { }
                }
            });
        }
    }
}
