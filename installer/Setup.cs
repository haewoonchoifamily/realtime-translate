// PPT 실시간 자막 설치 프로그램 (자체 압축 해제 → install.ps1 실행)
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("PPT 실시간 자막 설치")]
[assembly: AssemblyProduct("PPT 실시간 자막")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Setup
{
    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        string tmp = Path.Combine(Path.GetTempPath(), "PptSubtitleSetup_" + Guid.NewGuid().ToString("N"));
        int code = 1;

        var form = new Form {
            Text = "PPT 실시간 자막 설치", Width = 380, Height = 130, FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen, MaximizeBox = false, MinimizeBox = false, TopMost = true
        };
        var label = new Label { Text = "설치 파일을 준비하는 중입니다…", Left = 20, Top = 18, Width = 330 };
        var bar = new ProgressBar { Left = 20, Top = 45, Width = 325, Style = ProgressBarStyle.Marquee };
        form.Controls.Add(label); form.Controls.Add(bar);

        form.Shown += delegate {
            var t = new Thread(() => {
                try {
                    Directory.CreateDirectory(tmp);
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                    using (var z = new ZipArchive(s, ZipArchiveMode.Read))
                        z.ExtractToDirectory(tmp);
                    form.Invoke((Action)(() => form.Hide()));
                    var psi = new ProcessStartInfo("powershell.exe",
                        "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + Path.Combine(tmp, "install.ps1") + "\"") {
                        UseShellExecute = false, CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi)) { p.WaitForExit(); code = p.ExitCode; }
                } catch (Exception ex) {
                    form.Invoke((Action)(() => MessageBox.Show(form, "설치 중 오류가 발생했습니다.\n\n" + ex.Message,
                        "PPT 실시간 자막", MessageBoxButtons.OK, MessageBoxIcon.Error)));
                } finally {
                    try { Directory.Delete(tmp, true); } catch { }
                    form.Invoke((Action)(() => form.Close()));
                }
            });
            t.IsBackground = true;
            t.Start();
        };
        Application.Run(form);
        return code;
    }
}
