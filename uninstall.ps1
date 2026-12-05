# PPT 실시간 자막 - 제거
Add-Type -AssemblyName System.Windows.Forms
$name = 'PPT 실시간 자막'
$r = [System.Windows.Forms.MessageBox]::Show("$name 을(를) 제거할까요?", $name, 'YesNo', 'Question')
if ($r -ne 'Yes') { exit 0 }

try { Invoke-RestMethod -Method Post -Uri 'http://127.0.0.1:8765/quit' -Body '{}' -ContentType 'application/json' -TimeoutSec 2 | Out-Null; Start-Sleep 1 } catch {}
Get-CimInstance Win32_Process -Filter "Name='chrome.exe' OR Name='msedge.exe'" -ErrorAction SilentlyContinue |
  Where-Object { $_.CommandLine -like '*PptSubtitle*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep 1

Remove-Item (Join-Path ([Environment]::GetFolderPath('Desktop')) "$name.lnk") -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) $name) -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PptSubtitle' -Recurse -Force -ErrorAction SilentlyContinue

# 이 스크립트가 들어 있는 폴더를 포함해 프로그램 폴더 전체 삭제 (잠시 후 실행)
$root = Join-Path $env:LOCALAPPDATA 'PptSubtitle'
Start-Process cmd.exe "/c timeout /t 2 >nul & rmdir /s /q `"$root`"" -WindowStyle Hidden
[System.Windows.Forms.MessageBox]::Show("제거가 끝났습니다.", $name, 'OK', 'Information') | Out-Null
