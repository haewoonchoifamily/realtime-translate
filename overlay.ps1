param([int]$Port = 8765)
# Transparent, always-on-top, click-through caption overlay.
# Shows captions only while a PowerPoint slide show is running (mode 'ppt'),
# or all the time (mode 'always'). Polls the local server for text.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms, System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class PptOverlayNative {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  // FindWindow cannot see PowerPoint's app-local "screenClass", so enumerate.
  // Returns the largest visible slide show window (the audience screen).
  public static bool FindSlideShow(out RECT best) {
    RECT found = new RECT(); int bestArea = 0;
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      if (!IsWindowVisible(h) || IsIconic(h)) return true;
      var sb = new System.Text.StringBuilder(64);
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
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@

# ---- 설정 창(Chrome 앱 창) 제어 ----
$ControlTitle = 'PPT 실시간 자막'
function Get-ControlWindow { [PptOverlayNative]::FindWindow('Chrome_WidgetWin_1', $ControlTitle) }
function Hide-ControlWindow {
  $h = Get-ControlWindow
  if ($h -ne [IntPtr]::Zero) { [void][PptOverlayNative]::ShowWindow($h, 7) }   # SW_SHOWMINNOACTIVE
}
function Show-ControlWindow {
  $h = Get-ControlWindow
  if ($h -ne [IntPtr]::Zero) { [void][PptOverlayNative]::ShowWindow($h, 9); [void][PptOverlayNative]::SetForegroundWindow($h) }
}
function Invoke-Quit {
  try { (New-Object System.Net.WebClient).UploadString("http://127.0.0.1:$Port/quit", '{}') | Out-Null } catch {}
}

# ---- 작업 표시줄 트레이 아이콘 ----
$tray = New-Object System.Windows.Forms.NotifyIcon
$tray.Icon = [System.Drawing.SystemIcons]::Information
try {
  $pp = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\powerpnt.exe' -ErrorAction Stop
  $tray.Icon = [System.Drawing.Icon]::ExtractAssociatedIcon($pp.'(default)')
} catch {}
$tray.Text = 'PPT 실시간 자막 (실행 중)'
$menu = New-Object System.Windows.Forms.ContextMenuStrip
[void]$menu.Items.Add('설정 창 열기', $null, { Show-ControlWindow })
[void]$menu.Items.Add('종료', $null, { Invoke-Quit })
$tray.ContextMenuStrip = $menu
$tray.Add_DoubleClick({ Show-ControlWindow })
$tray.Visible = $true
$tray.ShowBalloonTip(4000, 'PPT 실시간 자막', '준비되었습니다. 슬라이드쇼를 시작하면 자막이 표시됩니다.', 'Info')

$script:controlHiddenOnce = $false
$script:wasPpt = $false

$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        WindowStyle="None" AllowsTransparency="True" Background="Transparent"
        Topmost="True" ShowInTaskbar="False" ShowActivated="False" ResizeMode="NoResize"
        SizeToContent="Height" Width="1200" Left="0" Top="0" Title="PptSubtitleOverlay">
  <Border Name="Box" CornerRadius="10" Padding="24,10" HorizontalAlignment="Center" Background="#99000000">
    <TextBlock Name="Txt" Foreground="White" FontFamily="Malgun Gothic" FontWeight="Bold"
               FontSize="40" TextWrapping="Wrap" TextAlignment="Center">
      <TextBlock.Effect>
        <DropShadowEffect Color="Black" BlurRadius="6" ShadowDepth="2" Opacity="0.9"/>
      </TextBlock.Effect>
    </TextBlock>
  </Border>
</Window>
"@

$win  = [Windows.Markup.XamlReader]::Parse($xaml)
$box  = $win.FindName('Box')
$txt  = $win.FindName('Txt')

# Click-through + no activation + hidden from Alt-Tab
$win.Add_SourceInitialized({
  $h = (New-Object System.Windows.Interop.WindowInteropHelper($win)).Handle
  $ex = [PptOverlayNative]::GetWindowLong($h, -20)
  $ex = $ex -bor 0x20 -bor 0x80000 -bor 0x80 -bor 0x08000000  # TRANSPARENT|LAYERED|TOOLWINDOW|NOACTIVATE
  [void][PptOverlayNative]::SetWindowLong($h, -20, $ex)
  $script:hwnd = $h
})

$client = New-Object System.Net.WebClient
$client.Encoding = [System.Text.Encoding]::UTF8
$script:failCount = 0
$script:hwnd = [IntPtr]::Zero

function Get-SlideShowRect {
  # PowerPoint slide show window class is "screenClass"
  # (there can be several screenClass windows; use the visible, full-size one = audience screen)
  $r = New-Object PptOverlayNative+RECT
  if ([PptOverlayNative]::FindSlideShow([ref]$r)) { return $r }
  return $null
}

$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(50)
$script:tick = 0
$script:lastSig = ''
$timer.Add_Tick({
  try {
    $rect = Get-SlideShowRect
    $pptFlag = if ($rect) { '1' } else { '0' }

    # 실행 직후 한 번, 그리고 슬라이드쇼가 시작될 때마다 설정 창을 최소화
    if (-not $script:controlHiddenOnce -and (Get-ControlWindow) -ne [IntPtr]::Zero) {
      Start-Sleep -Milliseconds 800; Hide-ControlWindow; $script:controlHiddenOnce = $true
    }
    if ($rect -and -not $script:wasPpt) { Hide-ControlWindow }
    $script:wasPpt = [bool]$rect
    $s = $client.DownloadString("http://127.0.0.1:$Port/overlay?ppt=$pptFlag") | ConvertFrom-Json
    $script:failCount = 0
  } catch {
    $script:failCount++
    if ($script:failCount -gt 60) { $win.Close() }   # server gone (~3s) -> exit
    return
  }

  $show = ($s.mode -eq 'always') -or ($rect -ne $null)
  if (-not $show -or [string]::IsNullOrWhiteSpace($s.text)) {
    if ($win.Visibility -eq 'Visible') { $win.Hide() }
    $script:lastSig = ''
    return
  }

  # Target area: slide show window, otherwise primary screen
  if ($rect) {
    # GetWindowRect returns device pixels; WPF uses DIPs
    $sx = 1.0; $sy = 1.0
    $src = [System.Windows.PresentationSource]::FromVisual($win)
    if ($src) { $m = $src.CompositionTarget.TransformFromDevice; $sx = $m.M11; $sy = $m.M22 }
    $L = $rect.L * $sx; $T = $rect.T * $sy; $W = ($rect.R - $rect.L) * $sx; $H = ($rect.B - $rect.T) * $sy
  } else {
    $wa = [System.Windows.SystemParameters]::WorkArea
    $L = $wa.Left; $T = $wa.Top; $W = $wa.Width; $H = $wa.Height
  }

  # Nothing changed -> skip relayout (keeps the fast poll cheap)
  $sig = "$($s.text)|$($s.fontSize)|$($s.opacity)|$($s.position)|$L,$T,$W,$H"
  $script:tick++
  if ($sig -eq $script:lastSig -and $win.Visibility -eq 'Visible') {
    if (($script:tick % 20) -eq 0 -and $script:hwnd -ne [IntPtr]::Zero) {
      [void][PptOverlayNative]::SetWindowPos($script:hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0010)
    }
    return
  }
  $script:lastSig = $sig

  $txt.Text = $s.text
  $txt.FontSize = [double]$s.fontSize
  $alpha = [byte]([Math]::Round(255 * [double]$s.opacity))
  $box.Background = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.Color]::FromArgb($alpha, 0, 0, 0))

  $win.Width = [Math]::Floor($W * 0.92)
  $win.Left  = $L + ($W - $win.Width) / 2
  if ($win.Visibility -ne 'Visible') { $win.Show() }
  $win.UpdateLayout()
  $margin = [Math]::Floor($H * 0.04)
  if ($s.position -eq 'top') { $win.Top = $T + $margin }
  else { $win.Top = $T + $H - $win.ActualHeight - $margin }

  # Keep above the slide show window
  if ($script:hwnd -ne [IntPtr]::Zero) {
    [void][PptOverlayNative]::SetWindowPos($script:hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0010)
  }
})

$win.Add_Closed({ $timer.Stop(); $tray.Visible = $false; $tray.Dispose(); [System.Windows.Threading.Dispatcher]::CurrentDispatcher.InvokeShutdown() })
$timer.Start()
$win.Show(); $win.Hide()
[System.Windows.Threading.Dispatcher]::Run()
