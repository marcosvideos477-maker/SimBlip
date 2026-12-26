# Compila SimBlip.exe con el compilador C# que trae Windows (.NET Framework 4.x). No hace falta instalar nada.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$out = Join-Path $root 'SimBlip.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "No se encuentra csc.exe de .NET Framework 4 en $csc" }

$icon = Join-Path $src 'app.ico'
if (-not (Test-Path $icon)) { & (Join-Path $root 'make_icon.ps1') -OutPath $icon }

$files = Get-ChildItem -Path $src -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /warn:4 `
    "/out:$out" "/win32icon:$icon" "/win32manifest:$(Join-Path $src 'app.manifest')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll $files
if ($LASTEXITCODE -ne 0) { throw "La compilación falló" }
Write-Host "OK: $out"
