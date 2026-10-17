param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
$sdk = Get-Command dotnet -ErrorAction SilentlyContinue
$dotnetExe = if ($sdk) { $sdk.Source } else { Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }
if (-not (Test-Path -LiteralPath $dotnetExe)) { throw '.NET 10 SDK를 먼저 설치해주세요.' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:MSBuildEnableWorkloadResolver = 'false'
$out = [IO.Path]::GetFullPath($OutputDirectory)
& $dotnetExe build (Join-Path $PSScriptRoot 'UsageMonitor.slnx') -c Release --nologo --disable-build-servers -m:1 /p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw '빌드 실패' }
& $dotnetExe (Join-Path $PSScriptRoot 'tests\UsageMonitor.Checks\bin\Release\net10.0\UsageMonitor.Checks.dll')
if ($LASTEXITCODE -ne 0) { throw '검사 실패' }
& $dotnetExe publish (Join-Path $PSScriptRoot 'src\UsageMonitor.App\UsageMonitor.App.csproj') -c Release --no-restore --self-contained false -o $out /p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw '앱 내보내기 실패' }
& $dotnetExe publish (Join-Path $PSScriptRoot 'src\UsageMonitor.Bridge\UsageMonitor.Bridge.csproj') -c Release --no-restore --self-contained false -o (Join-Path $out 'bridge') /p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw '연결 도구 내보내기 실패' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'browser-extension') -Destination $out -Recurse -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination (Join-Path $out '사용설명서.md') -Force
Write-Output ('완료: ' + (Join-Path $out 'UsageMonitor.exe'))
