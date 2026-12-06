param(
    [string]$InnoCompiler = (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
)
$ErrorActionPreference = 'Stop'
$windowsRoot = $PSScriptRoot
$publishFolder = Join-Path $windowsRoot 'out\publish'
$distributionFolder = Join-Path $windowsRoot 'out\distribution'
if (-not (Test-Path -LiteralPath $InnoCompiler)) { throw 'Inno Setup is missing. Pass -InnoCompiler with the path to ISCC.exe.' }
New-Item -ItemType Directory -Path $distributionFolder -Force | Out-Null
dotnet publish (Join-Path $windowsRoot 'PCNemuNemu\PCNemuNemu.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $publishFolder
if ($LASTEXITCODE -ne 0) { throw 'Application publishing failed.' }
& $InnoCompiler /Qp ("/DPublishDir=$publishFolder") ("/O$distributionFolder") (Join-Path $windowsRoot 'installer\PCNemu-kun.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
$installer = Join-Path $distributionFolder 'PCNemu-kun_Setup_win-x64.exe'
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $distributionFolder 'SHA256SUMS.txt'), "$hash  PCNemu-kun_Setup_win-x64.exe`n", [Text.UTF8Encoding]::new($false))
Get-Item -LiteralPath $installer | Select-Object FullName, Length
