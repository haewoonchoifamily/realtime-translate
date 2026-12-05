// PPT 실시간 자막 - 앱 실행 파일 (PowerShell/VBScript 없이 동작)
//   PptSubtitle.exe              : 자막 서버(node server.js)를 창 없이 실행
//   PptSubtitle.exe --overlay N  : 슬라이드쇼 위 투명 자막 오버레이 + 트레이 아이콘 (서버가 실행)
//   PptSubtitle.exe --uninstall  : 프로그램 제거
// .NET Framework 4 기본 csc(C# 5)로 빌드되므로 최신 문법을 쓰지 않는다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

[assembly: AssemblyTitle("PPT 실시간 자막")]
[assembly: AssemblyProduct("PPT 실시간 자막")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

static class App
{
    public const string Name = "PPT 실시간 자막";
    public static string Dir { get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); } }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            if (args.Length > 0 && args[0] == "--overlay") {
                int port = 8765;
                if (args.Length > 1) int.TryParse(args[1], out port);
                return new Overlay(port).Run();
            }
            if (args.Length > 0 && args[0] == "--uninstall") return Uninstaller.Run();
            return Launch();
        } catch (Exception ex) {
            WinForms.MessageBox.Show("오류가 발생했습니다.\n\n" + ex.Message, Name,
                WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
            return 1;
        }
    }

    // 자막 서버 실행 (이미 실행 중이면 서버가 설정 창만 다시 연다)
    static int Launch()
    {
        string node = Path.Combine(Dir, "node.exe");
        if (!File.Exists(node)) node = "node";
        var psi = new ProcessStartInfo(node, "\"" + Path.Combine(Dir, "server.js") + "\"");
        psi.WorkingDirectory = Dir;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        try { Process.Start(psi); }
        catch (Exception ex) {
            throw new Exception("Node.js를 실행할 수 없습니다. 프로그램을 다시 설치해 주세요. (" + ex.Message + ")");
        }
        return 0;
    }

    public static void PostQuit(int port)
    {
        try {
            using (var wc = new WebClient()) {
                wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                wc.UploadString("http://127.0.0.1:" + port + "/quit", "{}");
            }
        } catch { }
    }

    // PowerPoint 아이콘 (없으면 기본 정보 아이콘)
    public static System.Drawing.Icon PowerPointIcon()
    {
        try {
            var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\powerpnt.exe");
            string p = k == null ? null : k.GetValue("") as string;
            if (!string.IsNullOrEmpty(p) && File.Exists(p)) return System.Drawing.Icon.ExtractAssociatedIcon(p);
        } catch { }
        return System.Drawing.SystemIcons.Information;
    }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);

    // PowerPoint 슬라이드쇼 창(screenClass) 중 가장 큰 것 = 청중 화면
    public static bool FindSlideShow(out RECT best)
    {
        RECT found = new RECT(); int bestArea = 0;
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            var sb = new StringBuilder(64);
            GetClassName(h, sb, 64);
            if (sb.ToString() != "screenClass") return true;
            RECT r; GetWindowRect(h, out r);
            int area = (r.R - r.L) * (r.B - r.T);
            if ((r.R - r.L) >= 300 && area > bestArea) { bestArea = area; found = r; }
            return true;
        }, IntPtr.Zero);
        best = found;
        return bestArea > 0;
    }
}

// ---- 자막 오버레이: 투명·항상 위·클릭 통과 창 ----
class Overlay
{
    readonly int port;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    Window win; Border box; TextBlock txt;
    IntPtr hwnd = IntPtr.Zero;
    WinForms.NotifyIcon tray;
    DispatcherTimer timer;
    int failCount = 0, tick = 0;
    string lastSig = "";
    bool wasPpt = false, controlHiddenOnce = false;
    DateTime controlSeenAt = DateTime.MinValue;

    public Overlay(int port) { this.port = port; }

    static IntPtr ControlWindow() { return Native.FindWindow("Chrome_WidgetWin_1", App.Name); }
    static void HideControl() { IntPtr h = ControlWindow(); if (h != IntPtr.Zero) Native.ShowWindow(h, 7); }   // SW_SHOWMINNOACTIVE
    static void ShowControl() { IntPtr h = ControlWindow(); if (h != IntPtr.Zero) { Native.ShowWindow(h, 9); Native.SetForegroundWindow(h); } }

    public int Run()
    {
        // 트레이 아이콘
        tray = new WinForms.NotifyIcon();
        tray.Icon = App.PowerPointIcon();
        tray.Text = App.Name + " (실행 중)";
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("설정 창 열기", null, delegate { ShowControl(); });
        menu.Items.Add("종료", null, delegate { App.PostQuit(port); });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { ShowControl(); };
        tray.Visible = true;
        tray.ShowBalloonTip(4000, App.Name, "준비되었습니다. 슬라이드쇼를 시작하면 자막이 표시됩니다.", WinForms.ToolTipIcon.Info);

        // 자막 창
        txt = new TextBlock();
        txt.Foreground = Brushes.White;
        txt.FontFamily = new FontFamily("Malgun Gothic");
        txt.FontWeight = FontWeights.Bold;
        txt.FontSize = 40;
        txt.TextWrapping = TextWrapping.Wrap;
        txt.TextAlignment = TextAlignment.Center;
        txt.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 6, ShadowDepth = 2, Opacity = 0.9 };
        box = new Border();
        box.CornerRadius = new CornerRadius(10);
        box.Padding = new Thickness(24, 10, 24, 10);
        box.HorizontalAlignment = HorizontalAlignment.Center;
        box.Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0));
        box.Child = txt;
        win = new Window();
        win.WindowStyle = WindowStyle.None;
        win.AllowsTransparency = true;
        win.Background = Brushes.Transparent;
        win.Topmost = true;
        win.ShowInTaskbar = false;
        win.ShowActivated = false;
        win.ResizeMode = ResizeMode.NoResize;
        win.SizeToContent = SizeToContent.Height;
        win.Width = 1200; win.Left = 0; win.Top = 0;
        win.Title = "PptSubtitleOverlay";
        win.Content = box;
        win.SourceInitialized += delegate {
            hwnd = new WindowInteropHelper(win).Handle;
            int ex = Native.GetWindowLong(hwnd, -20);
            ex |= 0x20 | 0x80000 | 0x80 | 0x08000000;     // TRANSPARENT | LAYERED | TOOLWINDOW | NOACTIVATE
            Native.SetWindowLong(hwnd, -20, ex);
        };
        win.Closed += delegate {
            timer.Stop();
            tray.Visible = false; tray.Dispose();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        };

        timer = new DispatcherTimer();
        timer.Interval = TimeSpan.FromMilliseconds(50);
        timer.Tick += delegate { Tick(); };
        timer.Start();
        win.Show(); win.Hide();
        Dispatcher.Run();
        return 0;
    }

    Dictionary<string, object> Poll(bool ppt)
    {
        var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/overlay?ppt=" + (ppt ? "1" : "0"));
        req.Timeout = 1500; req.ReadWriteTimeout = 1500; req.Proxy = null;
        using (var res = req.GetResponse())
        using (var sr = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
            return json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
    }

    static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }
    static double Num(Dictionary<string, object> d, string k, double def)
    {
        object v; if (!d.TryGetValue(k, out v) || v == null) return def;
        try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return def; }
    }

    void Tick()
    {
        Native.RECT rect;
        bool ppt;
        Dictionary<string, object> s;
        try {
            ppt = Native.FindSlideShow(out rect);
            // 실행 직후 한 번, 그리고 슬라이드쇼가 시작될 때마다 설정 창을 최소화
            if (!controlHiddenOnce && ControlWindow() != IntPtr.Zero) {
                if (controlSeenAt == DateTime.MinValue) controlSeenAt = DateTime.Now;
                else if ((DateTime.Now - controlSeenAt).TotalMilliseconds > 800) { HideControl(); controlHiddenOnce = true; }
            }
            if (ppt && !wasPpt) HideControl();
            wasPpt = ppt;
            s = Poll(ppt);
            failCount = 0;
        } catch {
            if (++failCount > 60) win.Close();           // 서버 종료(약 3초) → 오버레이도 종료
            return;
        }

        string text = Str(s, "text");
        bool show = Str(s, "mode") == "always" || ppt;
        if (!show || string.IsNullOrWhiteSpace(text)) {
            if (win.Visibility == Visibility.Visible) win.Hide();
            lastSig = "";
            return;
        }

        // 표시 영역: 슬라이드쇼 창, 없으면 주 화면 작업 영역 (WPF 단위로 환산)
        double L, T, W, H;
        if (ppt) {
            double sx = 1, sy = 1;
            var src = PresentationSource.FromVisual(win);
            if (src != null && src.CompositionTarget != null) {
                var m = src.CompositionTarget.TransformFromDevice; sx = m.M11; sy = m.M22;
            }
            L = rect.L * sx; T = rect.T * sy; W = (rect.R - rect.L) * sx; H = (rect.B - rect.T) * sy;
        } else {
            var wa = SystemParameters.WorkArea;
            L = wa.Left; T = wa.Top; W = wa.Width; H = wa.Height;
        }

        double fontSize = Num(s, "fontSize", 40), opacity = Num(s, "opacity", 0.6);
        string position = Str(s, "position");
        string sig = text + "|" + fontSize + "|" + opacity + "|" + position + "|" + L + "," + T + "," + W + "," + H;
        tick++;
        if (sig == lastSig && win.Visibility == Visibility.Visible) {
            if (tick % 20 == 0 && hwnd != IntPtr.Zero) Native.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            return;
        }
        lastSig = sig;

        txt.Text = text;
        txt.FontSize = fontSize;
        box.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * Math.Max(0, Math.Min(1, opacity))), 0, 0, 0));
        win.Width = Math.Floor(W * 0.92);
        win.Left = L + (W - win.Width) / 2;
        if (win.Visibility != Visibility.Visible) win.Show();
        win.UpdateLayout();
        double margin = Math.Floor(H * 0.04);
        win.Top = position == "top" ? T + margin : T + H - win.ActualHeight - margin;
        if (hwnd != IntPtr.Zero) Native.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // 슬라이드쇼 창보다 위
    }
}

// ---- 제거 ----
static class Uninstaller
{
    public static int Run()
    {
        var r = WinForms.MessageBox.Show(App.Name + " 을(를) 제거할까요?", App.Name,
            WinForms.MessageBoxButtons.YesNo, WinForms.MessageBoxIcon.Question);
        if (r != WinForms.DialogResult.Yes) return 0;

        App.PostQuit(8765);
        System.Threading.Thread.Sleep(1000);
        // 자막 전용 브라우저 창(별도 프로필) 종료
        try {
            using (var q = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='chrome.exe' OR Name='msedge.exe'"))
                foreach (ManagementObject o in q.Get()) {
                    string cl = Convert.ToString(o["CommandLine"]);
                    if (cl.IndexOf("PptSubtitle", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); } catch { }
                }
        } catch { }

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        try { File.Delete(Path.Combine(desktop, App.Name + ".lnk")); } catch { }
        try { Directory.Delete(Path.Combine(programs, App.Name), true); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PptSubtitle", false); } catch { }

        // 이 실행 파일이 들어 있는 폴더까지 지우기 위해, 끝난 뒤 잠시 후 삭제
        string root = Path.GetDirectoryName(App.Dir);       // ...\PptSubtitle
        var psi = new ProcessStartInfo("cmd.exe", "/c timeout /t 2 >nul & rmdir /s /q \"" + root + "\"");
        psi.CreateNoWindow = true; psi.UseShellExecute = false;
        try { Process.Start(psi); } catch { }
        WinForms.MessageBox.Show("제거가 끝났습니다.", App.Name, WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
        return 0;
    }
}
