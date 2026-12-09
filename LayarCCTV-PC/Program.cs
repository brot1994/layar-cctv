namespace LayarCctvPc;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Satu salinan saja: salinan kedua hanya memunculkan jendela yang sudah jalan.
        using var mutex = new Mutex(true, "LayarCCTV_PC_SingleInstance_AGI", out bool first);
        var showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "LayarCCTV_PC_Show_AGI");
        if (!first)
        {
            showEvt.Set();
            return;
        }

        Application.ThreadException += (s, e) => AppLog.Event("ERROR (UI): " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (s, e) => AppLog.Event("ERROR: " + e.ExceptionObject);

        ApplicationConfiguration.Initialize();
        var f = new MainForm();

        var th = new Thread(() =>
        {
            while (showEvt.WaitOne())
            {
                try
                {
                    f.BeginInvoke(new Action(() =>
                    {
                        if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal;
                        f.Show();
                        f.Activate();
                    }));
                }
                catch { }
            }
        }) { IsBackground = true };
        th.Start();

        Application.Run(f);
    }
}
