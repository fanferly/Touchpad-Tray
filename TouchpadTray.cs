// Touchpad Tray by Lumiera - turn the precision touchpad on/off from the system tray (Windows 10/11, no admin needed)
// One program, two uses, decided by the file name:
//   TouchpadTray.exe        portable, just run it
//   TouchpadTray-Setup.exe  same file, "setup" in the name opens the installer (add /silent for no window)
// License: MIT, see LICENSE. Source: https://github.com/fanferly/lumiera-touchpad-tray
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Touchpad Tray")]
[assembly: AssemblyProduct("Touchpad Tray")]
[assembly: AssemblyCompany("Lumiera")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.1.0.0")]

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)]
    public struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public UNION u; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWDEV { public IntPtr hDevice; public uint type; }

    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern uint GetRawInputDeviceList([Out] RAWDEV[] list, ref uint count, uint size);
    [DllImport("user32.dll")] public static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, byte[] data, ref uint size);
}

static class Touchpad
{
    const string StatusKey = @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status";

    // Read only; changes always go through the built-in Windows hotkey.
    public static bool Enabled
    {
        get
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(StatusKey))
                {
                    object v = k == null ? null : k.GetValue("Enabled");
                    return v == null || Convert.ToInt32(v) != 0;
                }
            }
            catch { return true; }
        }
    }

    // Precision touchpad = HID device with usage page 0x0D, usage 0x05.
    public static bool IsPrecision()
    {
        uint size = (uint)Marshal.SizeOf(typeof(Native.RAWDEV)), count = 0;
        Native.GetRawInputDeviceList(null, ref count, size);
        if (count == 0) return false;
        Native.RAWDEV[] list = new Native.RAWDEV[count];
        uint got = Native.GetRawInputDeviceList(list, ref count, size);
        if (got == uint.MaxValue) return false;
        for (int i = 0; i < got; i++)
        {
            if (list[i].type != 2) continue;
            byte[] info = new byte[32];               // RID_DEVICE_INFO
            BitConverter.GetBytes(32).CopyTo(info, 0);
            uint len = 32;
            uint r = Native.GetRawInputDeviceInfo(list[i].hDevice, 0x2000000b, info, ref len);
            if (r == 0 || r == uint.MaxValue) continue;
            if (BitConverter.ToUInt16(info, 20) == 0x0D && BitConverter.ToUInt16(info, 22) == 0x05) return true;
        }
        return false;
    }

    static Native.INPUT Key(ushort vk, bool up, bool ext)
    {
        Native.INPUT i = new Native.INPUT();
        i.type = 1;
        i.u.ki.vk = vk;
        i.u.ki.scan = (ushort)Native.MapVirtualKey(vk, 0);
        i.u.ki.flags = (up ? 2u : 0u) | (ext ? 1u : 0u);
        return i;
    }

    // Ctrl + Win + F24: the documented Windows toggle for precision touchpads.
    public static bool SendToggle()
    {
        const ushort CTRL = 0xA2, WIN = 0x5B, F24 = 0x87;
        Native.INPUT[] seq = {
            Key(CTRL, false, false), Key(WIN, false, true), Key(F24, false, false),
            Key(F24, true, false), Key(WIN, true, true), Key(CTRL, true, false) };
        return Native.SendInput((uint)seq.Length, seq, Marshal.SizeOf(typeof(Native.INPUT))) == seq.Length;
    }
}

class HotkeyWindow : NativeWindow
{
    public event Action Pressed;
    public string Label;                               // null when every combination is already taken
    const uint CTRL_ALT = 1 | 2, NOREPEAT = 0x4000;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams { Caption = "TouchpadTray" });
        uint[] fkeys = { 9, 10, 11, 8 };
        foreach (uint f in fkeys)
            if (Native.RegisterHotKey(Handle, 1, CTRL_ALT | NOREPEAT, 0x6F + f)) { Label = "Ctrl+Alt+F" + f; break; }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && Pressed != null) Pressed();
        base.WndProc(ref m);
    }
    public void Close() { Native.UnregisterHotKey(Handle, 1); DestroyHandle(); }
}

class TrayApp : ApplicationContext
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "TouchpadTray";

    readonly NotifyIcon tray = new NotifyIcon();
    readonly HotkeyWindow hotkey = new HotkeyWindow();
    readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer step = new System.Windows.Forms.Timer();
    readonly ToolStripMenuItem miToggle = new ToolStripMenuItem();
    readonly ToolStripMenuItem miAuto = new ToolStripMenuItem("Start with Windows");
    readonly EventWaitHandle exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Setup.ExitEvent);
    string shown = "";
    bool busy, sent, before, hinted;
    int ticks;

    public TrayApp()
    {
        miToggle.Font = new Font(miToggle.Font, FontStyle.Bold);
        if (hotkey.Label != null) miToggle.ShortcutKeyDisplayString = hotkey.Label;
        miToggle.Click += delegate { Toggle(); };
        miAuto.Click += delegate { SetAutoStart(!AutoStart); };

        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add(miToggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(miAuto);
        menu.Items.Add("Open touchpad settings", null, delegate { OpenSettings(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("About Touchpad Tray", null, delegate { Setup.About(); });
        menu.Items.Add("Exit", null, delegate { Quit(); });
        menu.Opening += delegate { RefreshState(); miAuto.Checked = AutoStart; };

        tray.ContextMenuStrip = menu;
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Toggle(); };
        hotkey.Pressed += Toggle;

        RefreshState();
        tray.Visible = true;

        poll.Interval = 1500;                          // also follows changes made in Settings
        poll.Tick += delegate { if (exitSignal.WaitOne(0)) Quit(); else RefreshState(); };
        poll.Start();
        step.Interval = 50;
        step.Tick += delegate { Step(); };
    }

    void Toggle()
    {
        if (busy) return;
        if (!Touchpad.IsPrecision())
        {
            Notify("No precision touchpad was found on this laptop, so it cannot be controlled from here.", ToolTipIcon.Warning);
            return;
        }
        busy = true; sent = false; ticks = 0;
        before = Touchpad.Enabled;
        step.Start();
    }

    static bool Down(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }

    void Step()
    {
        ticks++;
        if (!sent)
        {
            // Wait until Ctrl/Alt/Shift/Win are released so the combinations do not mix.
            if (Down(0x10) || Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C))
            {
                if (ticks > 100) Finish();
                return;
            }
            sent = true; ticks = 0;
            if (!Touchpad.SendToggle()) { Finish(); Failed(); }
            return;
        }
        bool now = Touchpad.Enabled;
        if (now != before)
        {
            Finish();
            if (!now && !hinted && hotkey.Label != null)
            {
                hinted = true;
                Notify("Touchpad is off. Turn it back on with " + hotkey.Label + ".", ToolTipIcon.Info);
            }
        }
        else if (ticks > 40) { Finish(); Failed(); }
    }

    void Finish() { step.Stop(); busy = false; RefreshState(); }
    void Failed() { Notify("The touchpad state did not change. Try again, or use \"Open touchpad settings\".", ToolTipIcon.Warning); }
    void Notify(string text, ToolTipIcon icon) { tray.ShowBalloonTip(4000, "Touchpad Tray", text, icon); }

    void RefreshState()
    {
        bool on = Touchpad.Enabled, light = LightTaskbar();
        string key = on + "|" + light;
        if (key == shown) return;
        shown = key;
        Icon old = tray.Icon;
        tray.Icon = MakeIcon(on, light, Math.Max(16, SystemInformation.SmallIconSize.Width));
        if (old != null) { IntPtr h = old.Handle; old.Dispose(); Native.DestroyIcon(h); }
        tray.Text = on ? "Touchpad: ON (click to turn off)" : "Touchpad: OFF (click to turn on)";
        miToggle.Text = on ? "Turn touchpad off" : "Turn touchpad on";
    }

    static bool LightTaskbar()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                return v != null && Convert.ToInt32(v) != 0;
            }
        }
        catch { return false; }
    }

    public static Bitmap Draw(bool on, bool light, int size)
    {
        Bitmap bmp = new Bitmap(size, size);
        float u = size / 16f;
        Color ink = light ? Color.FromArgb(32, 32, 32) : Color.White;
        if (!on) ink = Color.FromArgb(150, ink);
        using (Graphics g = Graphics.FromImage(bmp))
        using (Pen p = new Pen(ink, 1.4f * u))
        using (GraphicsPath path = new GraphicsPath())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = 1.2f * u, y = 2.2f * u, w = 13.6f * u, h = 11.6f * u, d = 4 * u;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            g.DrawPath(p, path);
            g.DrawLine(p, x, 10 * u, x + w, 10 * u);
            g.DrawLine(p, 8 * u, 10 * u, 8 * u, y + h);
            if (!on)
                using (Pen r = new Pen(Color.FromArgb(240, 62, 62), 2.2f * u))
                {
                    r.StartCap = r.EndCap = LineCap.Round;
                    g.DrawLine(r, 2 * u, 14.2f * u, 14 * u, 1.8f * u);
                }
        }
        return bmp;
    }

    static Icon MakeIcon(bool on, bool light, int size)
    {
        using (Bitmap b = Draw(on, light, size)) return Icon.FromHandle(b.GetHicon());
    }

    static string ExeCommand { get { return "\"" + Application.ExecutablePath + "\""; } }

    static bool AutoStart
    {
        get
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue(RunName) as string, ExeCommand, StringComparison.OrdinalIgnoreCase);
        }
    }

    void SetAutoStart(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (on) k.SetValue(RunName, ExeCommand); else k.DeleteValue(RunName, false);
        }
        catch (Exception ex) { Notify("Could not change the startup setting: " + ex.Message, ToolTipIcon.Warning); }
    }

    void OpenSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:devices-touchpad") { UseShellExecute = true }); }
        catch (Exception ex) { Notify("Could not open settings: " + ex.Message, ToolTipIcon.Warning); }
    }

    void Quit()
    {
        poll.Stop(); step.Stop();
        tray.Visible = false;
        tray.Dispose();
        hotkey.Close();
        ExitThread();
    }

    [STAThread]
    static void Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (mode == "/makeicon" && args.Length > 1) { Setup.WriteIcon(args[1]); return; }

        Native.SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool silent = Array.IndexOf(args, "/silent") >= 0;
        if (mode == "/uninstall") { Setup.Uninstall(silent); return; }
        if (Path.GetFileName(Application.ExecutablePath).IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            if (silent) Setup.Install(false); else Application.Run(new SetupForm());
            return;
        }

        bool first;
        using (Mutex m = new Mutex(true, @"Local\TouchpadTray_SingleInstance", out first))
        {
            if (!first) { MessageBox.Show("Touchpad Tray is already running. Look for its icon in the system tray (the ^ arrow on the taskbar).", Setup.Name); return; }
            Application.Run(new TrayApp());
        }
    }
}

static class Setup
{
    public const string Name = "Touchpad Tray", ExitEvent = @"Local\TouchpadTray_Exit";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TouchpadTray";

    public static string Dir
    {
        get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"), "TouchpadTray"); }
    }
    public static string Exe { get { return Path.Combine(Dir, "TouchpadTray.exe"); } }
    static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

    public static void About()
    {
        MessageBox.Show(Name + " " + Version + "\nby Lumiera\n\nOpen source, MIT License\ngithub.com/fanferly/lumiera-touchpad-tray", "About " + Name);
    }

    static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"); } }

    // Ask the running copy to exit; close it only if it does not respond (version 1.0 does not listen).
    static void StopRunning()
    {
        try { using (EventWaitHandle e = EventWaitHandle.OpenExisting(ExitEvent)) e.Set(); }
        catch (WaitHandleCannotBeOpenedException) { }
        Process me = Process.GetCurrentProcess();
        foreach (Process p in Process.GetProcessesByName("TouchpadTray"))
        {
            if (p.Id == me.Id || p.SessionId != me.SessionId) continue;
            try { if (!p.WaitForExit(3000)) { p.Kill(); p.WaitForExit(3000); } }
            catch (InvalidOperationException) { }      // already gone
        }
    }

    // Returns false when only the Start menu shortcut could not be created.
    public static bool Install(bool autoStart)
    {
        StopRunning();
        Directory.CreateDirectory(Dir);
        File.Copy(Application.ExecutablePath, Exe, true);
        bool shortcut = true;
        try { CreateShortcut(); } catch (Exception) { shortcut = false; }
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(TrayApp.RunKey))
            if (autoStart) k.SetValue(TrayApp.RunName, "\"" + Exe + "\""); else k.DeleteValue(TrayApp.RunName, false);
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", Name);
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "Lumiera");
            k.SetValue("DisplayIcon", Exe);
            k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", "\"" + Exe + "\" /uninstall");
            k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024));
            k.SetValue("NoModify", 1);
            k.SetValue("NoRepair", 1);
        }
        return shortcut;
    }

    static void CreateShortcut()
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        if (t == null) throw new NotSupportedException("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        object link = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Shortcut });
        Type lt = link.GetType();
        lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { Exe });
        lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Dir });
        lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
    }

    public static void RemoveEntries()
    {
        if (File.Exists(Shortcut)) File.Delete(Shortcut);
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(TrayApp.RunKey))
            if (string.Equals(k.GetValue(TrayApp.RunName) as string, "\"" + Exe + "\"", StringComparison.OrdinalIgnoreCase))
                k.DeleteValue(TrayApp.RunName, false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
    }

    public static void Uninstall(bool silent)
    {
        if (!silent && MessageBox.Show("Remove Touchpad Tray from this computer?", Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            StopRunning();
            if (!Touchpad.Enabled && Touchpad.IsPrecision()) { Thread.Sleep(300); Touchpad.SendToggle(); }   // never leave the touchpad off
            RemoveEntries();
            if (!silent) MessageBox.Show("Touchpad Tray has been removed.", Name);
            // A running exe cannot delete itself, so let cmd do it a moment later. rmdir only removes an empty folder.
            if (string.Equals(Application.ExecutablePath, Exe, StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + Exe + "\" & rmdir \"" + Dir + "\"")
                    { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }
        catch (Exception ex) { if (silent) throw; MessageBox.Show("Uninstall failed: " + ex.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // Used only while building: writes the application icon (.ico with PNG images).
    public static void WriteIcon(string path)
    {
        int[] sizes = { 16, 24, 32, 48, 256 };
        using (BinaryWriter w = new BinaryWriter(File.Create(path)))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            byte[][] png = new byte[sizes.Length][];
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap b = AppIcon(sizes[i]))
                using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); png[i] = ms.ToArray(); }
                w.Write((byte)sizes[i]); w.Write((byte)sizes[i]);      // 256 is stored as 0
                w.Write((short)0); w.Write((short)1); w.Write((short)32);
                w.Write(png[i].Length); w.Write(offset);
                offset += png[i].Length;
            }
            foreach (byte[] p in png) w.Write(p);
        }
    }

    public static Bitmap AppIcon(int size)
    {
        Bitmap b = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(b))
        using (GraphicsPath path = new GraphicsPath())
        using (Brush tile = new SolidBrush(Theme.Tile))
        using (Brush spark = new SolidBrush(Theme.Spark))
        using (Brush halo = new SolidBrush(Color.FromArgb(71, Theme.Spark)))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = size * 0.4474f, e = size - 0.5f;
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(e - d, 0, d, d, 270, 90);
            path.AddArc(e - d, e - d, d, d, 0, 90);
            path.AddArc(0, e - d, d, d, 90, 90);
            path.CloseFigure();
            g.FillPath(tile, path);
            int inner = (int)Math.Round(size * 0.68);
            using (Bitmap pad = TrayApp.Draw(true, false, inner)) g.DrawImage(pad, (size - inner) / 2, (size - inner) / 2, inner, inner);
            // The Lumiera spark: a fingertip on the pad.
            float u = inner / 16f, cx = (size - inner) / 2 + 10.2f * u, cy = (size - inner) / 2 + 6.1f * u;
            g.FillEllipse(halo, cx - 3f * u, cy - 3f * u, 6f * u, 6f * u);
            g.FillEllipse(spark, cx - 2.1f * u, cy - 2.1f * u, 4.2f * u, 4.2f * u);
        }
        return b;
    }
}

static class Theme
{
    public static readonly Color Tile = Color.FromArgb(0x14, 0x16, 0x1A), Surface = Color.FromArgb(0x17, 0x19, 0x1E),
        Ink = Color.FromArgb(0xF4, 0xF5, 0xF7), Muted = Color.FromArgb(0x9A, 0xA0, 0xAB),
        Line = Color.FromArgb(0x3A, 0x3E, 0x46), Spark = Color.FromArgb(0x38, 0xB6, 0xE0);
}

class SetupForm : Form
{
    readonly CheckBox auto = new CheckBox();

    public SetupForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = Setup.Name + " Setup";
        Font = new Font("Segoe UI", 9f);
        BackColor = Theme.Surface;
        ForeColor = Theme.Ink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(420, 196);

        PictureBox pic = new PictureBox { Image = Setup.AppIcon(96), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(20, 20, 48, 48) };
        Label title = new Label { Text = "Install Touchpad Tray", Font = new Font("Segoe UI", 13f, FontStyle.Bold), Bounds = new Rectangle(82, 16, 320, 28) };
        Label info = new Label { Text = "Turn your touchpad on or off from the system tray. Installs for your account only, no admin rights needed.", ForeColor = Theme.Muted, Bounds = new Rectangle(84, 46, 316, 40) };
        auto.Text = "Start with Windows";
        auto.Checked = true;
        auto.Bounds = new Rectangle(86, 96, 300, 24);
        Button ok = new Button { Text = "Install", Bounds = new Rectangle(216, 148, 90, 30) };
        Button cancel = new Button { Text = "Cancel", Bounds = new Rectangle(312, 148, 90, 30), DialogResult = DialogResult.Cancel };
        ok.FlatStyle = cancel.FlatStyle = FlatStyle.Flat;
        ok.BackColor = ok.FlatAppearance.BorderColor = Theme.Spark;
        ok.ForeColor = Theme.Tile;
        cancel.FlatAppearance.BorderColor = Theme.Line;
        Label brand = new Label { Text = "by Lumiera", ForeColor = Theme.Muted, Bounds = new Rectangle(20, 154, 160, 20) };
        ok.Click += delegate { Run(); };
        cancel.Click += delegate { Close(); };
        Controls.AddRange(new Control[] { pic, title, info, auto, brand, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
        ResumeLayout(false);
    }

    void Run()
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            bool shortcut = Setup.Install(auto.Checked);
            Process.Start(Setup.Exe);
            MessageBox.Show(this, "Touchpad Tray is installed and running in the system tray.\n\nTo remove it, open Settings > Apps > Installed apps."
                + (shortcut ? "" : "\n\nNote: the Start menu shortcut could not be created."), Setup.Name);
            Close();
        }
        catch (Exception ex) { MessageBox.Show(this, "Installation failed: " + ex.Message, Setup.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { Cursor = Cursors.Default; }
    }
}
