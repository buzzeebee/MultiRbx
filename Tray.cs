// Background running: close-to-tray, "Quit" in the tray menu, start with Windows, and the signal a newly opened MultiRbx uses to replace this one.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

partial class Program
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static bool quitting, startHidden, pendingAfter, trayHint; static EventWaitHandle quitEvent;
    static string QuitEventName { get { return "Local\\MultiRbxQuit-" + Environment.UserName; } }

    static string AutoStartCmd { get { return "\"" + Application.ExecutablePath + "\" --minimized"; } }
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    // Task Manager > Startup keeps the Run value but flags it disabled (odd first byte); that counts as off
    static bool AutoStartOn
    {
        get
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) if (k == null || k.GetValue("MultiRbx") == null) return false;
                using (RegistryKey a = Registry.CurrentUser.OpenSubKey(ApprovedKey)) { byte[] v = a != null ? a.GetValue("MultiRbx") as byte[] : null; return v == null || v.Length == 0 || (v[0] & 1) == 0; }
            }
            catch { return false; }
        }
    }
    // only the real MultiRbx.exe may own the startup entry; a renamed dev/test build never takes it over
    static bool OwnsAutoStart { get { return Environment.GetEnvironmentVariable("MULTIRBX_TEST") != "1" && string.Equals(Path.GetFileName(Application.ExecutablePath), "MultiRbx.exe", StringComparison.OrdinalIgnoreCase); } }
    static void SetAutoStart(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue("MultiRbx", AutoStartCmd); else k.DeleteValue("MultiRbx", false);
            }
            if (on) using (RegistryKey a = Registry.CurrentUser.OpenSubKey(ApprovedKey, true)) if (a != null) a.DeleteValue("MultiRbx", false);   // clears a Task Manager disable
        }
        catch (Exception e) { ToastShow("Could not change startup", Redact(e.Message), Theme.Red); }
    }
    // Start with Windows is on by default: turned on once, then the user's switch in Settings is respected
    static void DefaultAutoStart()
    {
        if (S.AutoStartAsked || !OwnsAutoStart) return;
        try { using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue("MultiRbx", AutoStartCmd); S.AutoStartAsked = true; SaveSettings(); } catch { }
    }
    // the app may have been moved or updated into another folder: keep the startup entry pointing at the exe that is running
    static void RepairAutoStart()
    {
        if (!OwnsAutoStart) return;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (k != null) { object v = k.GetValue("MultiRbx"); if (v != null && !string.Equals(Convert.ToString(v), AutoStartCmd, StringComparison.OrdinalIgnoreCase)) k.SetValue("MultiRbx", AutoStartCmd); }
        }
        catch { }
    }

    static void ShowFromTray()
    {
        if (form == null || form.IsDisposed) return;
        form.Show(); if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        form.Activate(); form.BringToFront();
        if (pendingAfter) { pendingAfter = false; form.BeginInvoke((Action)AfterStart); }
    }

    static void HideToTray()
    {
        try { SaveSettings(); SavePlays(); Music.Stop(); } catch (Exception e) { if (Environment.GetEnvironmentVariable("MULTIRBX_TEST") == "1") System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mrx_tray.log"), e.ToString()); }
        form.Hide();
        if (!trayHint) { trayHint = true; tray.BalloonTipTitle = "MultiRbx is still running"; tray.BalloonTipText = "Playtime keeps counting. Click the tray icon to open it, or right-click > Quit to exit."; tray.BalloonTipIcon = ToolTipIcon.Info; tray.ShowBalloonTip(5000); }
    }

    static void TLog(string m) { if (Environment.GetEnvironmentVariable("MULTIRBX_TEST") == "1") System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mrx_tray.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + m + Environment.NewLine); }
    static void QuitApp() { TLog("QuitApp"); quitting = true; form.Close(); }

    static void SetupTray()
    {
        ContextMenuStrip tm = new ContextMenuStrip { ForeColor = Theme.Text };
        ToolStripMenuItem open = new ToolStripMenuItem("Open MultiRbx"); open.Click += delegate { ShowFromTray(); };
        ToolStripMenuItem quit = new ToolStripMenuItem("Quit MultiRbx"); quit.Click += delegate { QuitApp(); };
        tm.Items.Add(open); tm.Items.Add(new ToolStripSeparator()); tm.Items.Add(quit);
        tray.ContextMenuStrip = tm;
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        // a MultiRbx opened later asks this one to quit (a plain window close would only hide it)
        quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        Thread t = new Thread(delegate() { while (true) { quitEvent.WaitOne(); RunUi(delegate { QuitApp(); }); } }) { IsBackground = true };
        t.Start();
    }
}
