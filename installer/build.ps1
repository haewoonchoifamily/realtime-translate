# 설치 파일(PPT자막_설치.exe) 빌드 스크립트
# 사용법: powershell -ExecutionPolicy Bypass -File installer\build.ps1
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$app  = Split-Path -Parent $here
$work = Join-Path $env:TEMP ('pptsub_build_' + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'payload'
New-Item -ItemType Directory -Force $stage | Out-Null

foreach ($f in 'server.js','index.html','overlay.ps1','launch.vbs','install.ps1','uninstall.ps1') {
  Copy-Item (Join-Path $app $f) $stage
}
$node = (Get-Command node -ErrorAction Stop).Source
Copy-Item $node (Join-Path $stage 'node.exe')

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $work 'payload.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

$fw  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$dist = Join-Path $app 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$exe = Join-Path $work 'PptSubtitleSetup.exe'
& $csc /nologo /target:winexe /codepage:65001 /optimize+ "/out:$exe" `
  "/reference:$fw\System.IO.Compression.dll" "/reference:$fw\System.IO.Compression.FileSystem.dll" `
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
  "/resource:$zip,payload.zip" (Join-Path $here 'Setup.cs')
if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }

$final = Join-Path $dist 'PPT자막_설치.exe'
Copy-Item $exe $final -Force
Remove-Item $work -Recurse -Force
Get-Item $final | ForEach-Object { '{0}  {1:N1} MB' -f $_.FullName, ($_.Length / 1MB) }
