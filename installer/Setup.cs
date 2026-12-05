// PPT 실시간 자막 설치 프로그램
// 내장된 payload.zip을 %LOCALAPPDATA%\PptSubtitle\app 에 풀고 바로가기·제거 항목을 만든다.
// (PowerShell을 쓰지 않음: 백신의 'PowerShell 숨김 실행' 차단을 피하기 위해)
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("PPT 실시간 자막 설치")]
[assembly: AssemblyProduct("PPT 실시간 자막")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

static class Setup
{
    const string Name = "PPT 실시간 자막";
    // 이전 버전(PowerShell 방식)이 남긴 파일: 새 버전에서는 쓰지 않으므로 지움
    static readonly string[] Obsolete = { "overlay.ps1", "launch.vbs", "uninstall.ps1", "install.ps1" };

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        int code = 1;
        string dest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PptSubtitle", "app");
        string exe = Path.Combine(dest, "PptSubtitle.exe");

        var form = new Form {
            Text = Name + " 설치", Width = 380, Height = 130, FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen, MaximizeBox = false, MinimizeBox = false, TopMost = true
        };
        var label = new Label { Text = "설치하는 중입니다…", Left = 20, Top = 18, Width = 330 };
        var bar = new ProgressBar { Left = 20, Top = 45, Width = 325, Style = ProgressBarStyle.Marquee };
        form.Controls.Add(label); form.Controls.Add(bar);

        form.Shown += delegate {
            var t = new Thread(() => {
                string error = null;
                try {
                    Install(dest, exe);
                    code = 0;
                } catch (Exception ex) { error = ex.Message; }
                form.Invoke((Action)(() => {
                    form.Hide();
                    if (error != null) {
                        MessageBox.Show("설치 중 오류가 발생했습니다.\n\n" + error, Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    } else {
                        var r = MessageBox.Show("설치가 끝났습니다.\n\n바탕화면의 '" + Name + "' 아이콘을 누른 뒤 PowerPoint 슬라이드쇼를 시작하면 자막이 표시됩니다.\n(Chrome 또는 Edge 필요)\n\n지금 실행할까요?",
                            Name, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                        if (r == DialogResult.Yes) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dest });
                    }
                    form.Close();
                }));
            });
            t.IsBackground = true;
            t.Start();
        };
        Application.Run(form);
        return code;
    }

    static void Install(string dest, string exe)
    {
        // 실행 중이면 종료 (파일 교체를 위해)
        try {
            using (var wc = new WebClient()) {
                wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                wc.UploadString("http://127.0.0.1:8765/quit", "{}");
            }
            Thread.Sleep(1500);
        } catch { }

        Directory.CreateDirectory(dest);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var z = new ZipArchive(s, ZipArchiveMode.Read)) {
            foreach (var e in z.Entries) {
                if (string.IsNullOrEmpty(e.Name)) continue;
                string target = Path.Combine(dest, e.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                CopyWithRetry(e, target);
            }
        }
        foreach (var f in Obsolete) { try { File.Delete(Path.Combine(dest, f)); } catch { } }

        // 바로가기: 바탕화면 + 시작 메뉴
        string icon = exe + ",0";
        try {
            var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\powerpnt.exe");
            string pp = k == null ? null : k.GetValue("") as string;
            if (!string.IsNullOrEmpty(pp) && File.Exists(pp)) icon = pp + ",0";
        } catch { }
        string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name);
        Directory.CreateDirectory(startDir);
        Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"), exe, "", dest, icon);
        Shortcut(Path.Combine(startDir, Name + ".lnk"), exe, "", dest, icon);
        Shortcut(Path.Combine(startDir, Name + " 제거.lnk"), exe, "--uninstall", dest, icon);

        // '앱 및 기능'(프로그램 제거)에 등록
        using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PptSubtitle")) {
            key.SetValue("DisplayName", Name);
            key.SetValue("DisplayVersion", "1.1.0");
            key.SetValue("Publisher", "PPT Subtitle");
            key.SetValue("DisplayIcon", icon.Substring(0, icon.LastIndexOf(',')));
            key.SetValue("InstallLocation", dest);
            key.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    // 방금 종료한 프로그램이 파일을 아직 잡고 있을 수 있어 몇 번 다시 시도
    static void CopyWithRetry(ZipArchiveEntry e, string target)
    {
        for (int i = 0; ; i++) {
            try { e.ExtractToFile(target, true); return; }
            catch (IOException) { if (i >= 10) throw; Thread.Sleep(500); }
            catch (UnauthorizedAccessException) { if (i >= 10) throw; Thread.Sleep(500); }
        }
    }

    // WScript.Shell COM으로 .lnk 생성 (스크립트 실행 아님)
    static void Shortcut(string path, string target, string args, string workDir, string icon)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
        Type lt = lnk.GetType();
        lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
        lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { args });
        lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workDir });
        lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { icon });
        lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { Name });
        lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        Marshal.ReleaseComObject(lnk); Marshal.ReleaseComObject(shell);
    }
}
