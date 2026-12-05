# 설치 파일(PPT자막_설치.exe) 빌드 스크립트
# 사용법: powershell -ExecutionPolicy Bypass -File installer\build.ps1
# 1) 앱 실행 파일 PptSubtitle.exe 컴파일 (소스 폴더에도 복사: 개발 중 start.bat 실행용)
# 2) server.js·index.html·node.exe·PptSubtitle.exe를 payload.zip으로 묶어 설치 파일에 내장
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$app  = Split-Path -Parent $here
$work = Join-Path $env:TEMP ('pptsub_build_' + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'payload'
New-Item -ItemType Directory -Force $stage | Out-Null

$fw  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$wpf = Join-Path $fw 'WPF'

# 1) 앱 실행 파일
$appExe = Join-Path $stage 'PptSubtitle.exe'
& $csc /nologo /target:winexe /codepage:65001 /optimize+ "/out:$appExe" `
  "/reference:$wpf\PresentationFramework.dll" "/reference:$wpf\PresentationCore.dll" "/reference:$wpf\WindowsBase.dll" `
  "/reference:$fw\System.Xaml.dll" "/reference:$fw\System.Web.Extensions.dll" "/reference:$fw\System.Management.dll" `
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
  (Join-Path $app 'PptSubtitle.cs')
if ($LASTEXITCODE -ne 0) { throw "PptSubtitle.exe 빌드 실패 ($LASTEXITCODE)" }
Copy-Item $appExe (Join-Path $app 'PptSubtitle.exe') -Force

# 2) payload
foreach ($f in 'server.js','index.html') { Copy-Item (Join-Path $app $f) $stage }
$node = (Get-Command node -ErrorAction Stop).Source
Copy-Item $node (Join-Path $stage 'node.exe')

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $work 'payload.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

# 3) 설치 파일
$dist = Join-Path $app 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$exe = Join-Path $work 'PptSubtitleSetup.exe'
& $csc /nologo /target:winexe /codepage:65001 /optimize+ "/out:$exe" `
  "/reference:$fw\System.IO.Compression.dll" "/reference:$fw\System.IO.Compression.FileSystem.dll" `
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
  "/resource:$zip,payload.zip" (Join-Path $here 'Setup.cs')
if ($LASTEXITCODE -ne 0) { throw "설치 파일 빌드 실패 ($LASTEXITCODE)" }

$final = Join-Path $dist 'PPT자막_설치.exe'
Copy-Item $exe $final -Force
Remove-Item $work -Recurse -Force
Get-Item $final | ForEach-Object { '{0}  {1:N1} MB' -f $_.FullName, ($_.Length / 1MB) }
