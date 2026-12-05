# PPT 실시간 자막 - 설치 스크립트 (관리자 권한 불필요, 현재 사용자에게 설치)
$ErrorActionPreference = 'Stop'
$src  = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:LOCALAPPDATA 'PptSubtitle\app'
$name = 'PPT 실시간 자막'

Add-Type -AssemblyName System.Windows.Forms
try {
  # 실행 중이면 종료
  try { Invoke-RestMethod -Method Post -Uri 'http://127.0.0.1:8765/quit' -Body '{}' -ContentType 'application/json' -TimeoutSec 2 | Out-Null; Start-Sleep 1 } catch {}

  New-Item -ItemType Directory -Force -Path $dest | Out-Null
  foreach ($f in 'server.js','index.html','overlay.ps1','launch.vbs','uninstall.ps1','node.exe') {
    $p = Join-Path $src $f
    if (Test-Path $p) { Copy-Item $p $dest -Force }
  }

  # Node.js 확인 (설치 파일에 포함된 node.exe 우선)
  $hasNode = (Test-Path (Join-Path $dest 'node.exe')) -or (Get-Command node -ErrorAction SilentlyContinue)
  if (-not $hasNode) { throw 'Node.js를 찾을 수 없습니다. https://nodejs.org 에서 설치 후 다시 실행해 주세요.' }

  # 바로가기: 바탕화면 + 시작 메뉴
  $ws = New-Object -ComObject WScript.Shell
  $icon = "$env:WINDIR\System32\imageres.dll,109"
  try {
    $pp = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\powerpnt.exe' -ErrorAction Stop).'(default)'
    if ($pp) { $icon = "$pp,0" }
  } catch {}
  $startDir = Join-Path ([Environment]::GetFolderPath('Programs')) $name
  New-Item -ItemType Directory -Force -Path $startDir | Out-Null
  $links = @(
    @{ Path = Join-Path ([Environment]::GetFolderPath('Desktop')) "$name.lnk"; Args = "`"$dest\launch.vbs`""; Exe = "$env:WINDIR\System32\wscript.exe" },
    @{ Path = Join-Path $startDir "$name.lnk"; Args = "`"$dest\launch.vbs`""; Exe = "$env:WINDIR\System32\wscript.exe" },
    @{ Path = Join-Path $startDir "$name 제거.lnk"; Args = "-NoProfile -ExecutionPolicy Bypass -File `"$dest\uninstall.ps1`""; Exe = "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" }
  )
  foreach ($l in $links) {
    $s = $ws.CreateShortcut($l.Path)
    $s.TargetPath = $l.Exe; $s.Arguments = $l.Args; $s.WorkingDirectory = $dest
    $s.IconLocation = $icon; $s.Description = $name
    $s.Save()
  }

  # '앱 및 기능'(프로그램 제거)에 등록
  $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PptSubtitle'
  New-Item -Path $key -Force | Out-Null
  Set-ItemProperty $key DisplayName $name
  Set-ItemProperty $key DisplayVersion '1.0.0'
  Set-ItemProperty $key Publisher 'PPT Subtitle'
  Set-ItemProperty $key DisplayIcon ($icon -replace ',\d+$','')
  Set-ItemProperty $key InstallLocation $dest
  Set-ItemProperty $key UninstallString "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dest\uninstall.ps1`""
  Set-ItemProperty $key NoModify 1 -Type DWord
  Set-ItemProperty $key NoRepair 1 -Type DWord

  $r = [System.Windows.Forms.MessageBox]::Show(
    "설치가 끝났습니다.`n`n바탕화면의 '$name' 아이콘을 누른 뒤 PowerPoint 슬라이드쇼를 시작하면 자막이 표시됩니다.`n(Chrome 또는 Edge, 인터넷 연결 필요)`n`n지금 실행할까요?",
    $name, 'YesNo', 'Information')
  if ($r -eq 'Yes') { Start-Process "$env:WINDIR\System32\wscript.exe" "`"$dest\launch.vbs`"" }
} catch {
  [System.Windows.Forms.MessageBox]::Show("설치 중 오류가 발생했습니다.`n`n$($_.Exception.Message)", $name, 'OK', 'Error') | Out-Null
  exit 1
}
