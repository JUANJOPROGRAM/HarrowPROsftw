# Publica la app (autocontenida, x64) y genera artifacts\HarrowStudioSetup.exe con Inno Setup 6.
# La versión sale de HarrowStudio.Desktop.csproj.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\HarrowStudio.Desktop\HarrowStudio.Desktop.csproj'
$publish = Join-Path $root 'artifacts\publish'
$installer = Join-Path $root 'artifacts\HarrowStudioSetup.exe'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'No se encuentra Inno Setup 6. Se instala con: winget install JRSoftware.InnoSetup' }

$version = ([xml](Get-Content -LiteralPath $project -Raw)).SelectSingleNode('//Version').InnerText
if (-not $version) { throw 'El proyecto no indica su Version.' }

& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'generate-icon.ps1')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo generar el icono.' }

Write-Host "1/2 Publicando Harrow Studio $version..."
if (Test-Path $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
& dotnet publish $project -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:DebugType=none -o $publish
if ($LASTEXITCODE -ne 0) { throw 'No se pudo publicar la app.' }
foreach ($file in 'HarrowStudio.Desktop.exe', 'HarrowStudio.Desktop.pri', 'Assets\harrow-studio.ico') {
    if (-not (Test-Path (Join-Path $publish $file))) { throw "Falta $file en la publicación." }
}

Write-Host '2/2 Generando el instalador...'
& $iscc /Q "/DAppVersion=$version" "/DPublishDir=$publish" (Join-Path $root 'installer\HarrowStudio.iss')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo generar el instalador.' }
Write-Host ("Instalador listo: {0} ({1:N0} MB)" -f $installer, ((Get-Item $installer).Length / 1MB))
