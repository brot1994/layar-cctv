namespace RemoteTV;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Satu salinan saja: kalau sudah jalan (mis. otomatis saat Windows menyala), salinan kedua hanya memunculkan yang lama.
        using var mutex = new Mutex(true, "RemoteTV_SingleInstance_AGI", out bool first);
        var showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "RemoteTV_Show_AGI");
        if (!first)
        {
            if (!args.Contains("--pengawas")) showEvt.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        var f = new MainForm();
        if (args.Contains("--pengawas")) f.StartHidden = true;

        var th = new Thread(() =>
        {
            while (showEvt.WaitOne())
            {
                try { f.BeginInvoke(new Action(() => f.GetType().GetMethod("ShowFromTray", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(f, null))); }
                catch { }
            }
        }) { IsBackground = true };
        th.Start();

        Application.Run(f);
    }
}
