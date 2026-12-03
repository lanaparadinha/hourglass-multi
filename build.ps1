# Compila o Hourglass Multi e o instalador usando o compilador C# que já vem no Windows
# (.NET Framework 4.x). Não precisa instalar nada. Uso:
#   powershell -ExecutionPolicy Bypass -File build.ps1
# Saída:
#   bin\Hourglass.exe        o programa (pode rodar direto, sem instalar)
#   dist\HourglassSetup.exe  o instalador para distribuir
param([string]$OutDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$icon = Join-Path $root 'assets\hourglass.ico'
$base = if ($OutDir) { $OutDir } else { $root }
$bin = Join-Path $base 'bin'
$dist = Join-Path $base 'dist'
if (Get-Process Hourglass -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$bin\Hourglass.exe" }) {
    throw "Feche o Hourglass que está rodando de $bin antes de compilar (ou use -OutDir outra_pasta)."
}
New-Item -ItemType Directory -Force $bin, $dist | Out-Null
$refs = '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll'
$common = '/nologo', '/codepage:65001', '/target:winexe', '/optimize+', "/win32icon:$icon", "/resource:$icon,app.ico"

# 1) programa
$app = "$bin\Hourglass.exe"
$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc @common @refs "/out:$app" $sources
if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar o programa" }

# 2) instalador, com o programa embutido
$setup = "$dist\HourglassSetup.exe"
& $csc @common @refs "/out:$setup" "/resource:$app,Hourglass.exe" `
    (Join-Path $root 'installer\Setup.cs') (Join-Path $root 'src\AppInfo.cs')
if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar o instalador" }

Write-Host "OK -> $app"
Write-Host "OK -> $setup"
