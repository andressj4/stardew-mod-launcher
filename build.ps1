# Genera el launcher. En GitHub Actions usa -Deps (componentes oficiales de versions.json, sin el juego).
# En tu PC, sin -Deps, usa el SMAPI instalado en tu Stardew y el WebView2 de Visual Studio. Requiere PowerShell 7 y un SDK de .NET.
# La versión sale de VERSION y el repositorio de las actualizaciones, de REPO (dueño/nombre; vacío = sin actualizaciones).
# Los mods no van aquí: se comparten desde el propio launcher con "Compartir perfil".
param([string]$Version, [string]$Out, [string]$Deps)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = Join-Path $PSScriptRoot 'src'
if (-not $Out) { $Out = Join-Path $PSScriptRoot 'Launcher Stardew.exe' }
if (-not $Version) { $Version = (Get-Content "$PSScriptRoot\VERSION" -Raw).Trim() }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Versión no válida: $Version" }
$repo = if (Test-Path "$PSScriptRoot\REPO") { (Get-Content "$PSScriptRoot\REPO" -Raw).Trim() } else { '' }
if ($repo -and $repo -notmatch '^[\w.-]+/[\w.-]+$') { throw "REPO no válido: $repo" }
$work = Join-Path ([IO.Path]::GetTempPath()) "stardew-build-$PID"

if ($Deps) {
    $smapi = "$Deps\smapi"; $wv = "$Deps\webview2"
    $modRefs = Get-ChildItem "$Deps\ref\*.dll" | ForEach-Object { "/r:$($_.FullName)" }
} else {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam').SteamPath
    $libs = @($steam) + [regex]::Matches([IO.File]::ReadAllText("$steam\steamapps\libraryfolders.vdf"), '"path"\s+"([^"]+)"').ForEach({ $_.Groups[1].Value -replace '\\\\', '\' })
    $smapi = $libs | ForEach-Object { "$_\steamapps\common\Stardew Valley" } | Where-Object { Test-Path "$_\StardewModdingAPI.exe" } | Select-Object -First 1
    if (-not $smapi) { throw 'No encuentro Stardew Valley con SMAPI instalado.' }
    $smapi = (Resolve-Path $smapi).Path
    $wv = Get-ChildItem "$env:ProgramFiles\Microsoft Visual Studio\*\*\Common7\IDE\PrivateAssemblies\Microsoft.Web.WebView2.Wpf.dll" | Select-Object -First 1 -ExpandProperty DirectoryName
    if (-not $wv) { throw 'No encuentro los componentes de WebView2 (vienen con Visual Studio).' }
    $modRefs = 'System.Private.CoreLib', 'System.Runtime', 'System.Runtime.Extensions', 'System.Collections', 'System.Linq', 'netstandard' | ForEach-Object { "/r:$smapi\$_.dll" }
}

try {
    New-Item -ItemType Directory "$work\smapi" | Out-Null
    foreach ($f in 'StardewModdingAPI.exe', 'StardewModdingAPI.exe.config', 'StardewModdingAPI.dll', 'StardewModdingAPI.runtimeconfig.json', 'StardewModdingAPI.xml', 'steam_appid.txt') {
        if (Test-Path "$smapi\$f") { Copy-Item "$smapi\$f" "$work\smapi\" }
    }
    robocopy "$smapi\smapi-internal" "$work\smapi\smapi-internal" /E /XF blacklist-updated.json config.user.json /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy smapi: $LASTEXITCODE" }
    [IO.Compression.ZipFile]::CreateFromDirectory("$work\smapi", "$work\smapi.zip", 'SmallestSize', $false)

    # mod que separa las partidas por perfil (no necesita los archivos del juego)
    $csc = Get-ChildItem "$env:ProgramFiles\dotnet\sdk\*\Roslyn\bincore\csc.dll" | Select-Object -First 1
    $refs = 'StardewModdingAPI', 'smapi-internal\0Harmony', 'smapi-internal\SMAPI.Toolkit.CoreInterfaces' | ForEach-Object { "/r:$smapi\$_.dll" }
    & dotnet $csc.FullName /nologo /noconfig /nostdlib+ /target:library /optimize+ /deterministic "/out:$work\PerfilPartidas.dll" @modRefs @refs "$src\PerfilPartidas.cs"
    if ($LASTEXITCODE) { throw 'Falló la compilación del mod' }

    $ver = { param($f) $v = (Get-Item $f).VersionInfo; "$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart)" }
    [IO.File]::WriteAllText("$work\info.txt", "GAME=$((Get-Content "$PSScriptRoot\versions.json" -Raw | ConvertFrom-Json).game)`nSMAPI=$(& $ver "$smapi\StardewModdingAPI.dll")`nREPO=$repo")
    [IO.File]::WriteAllText("$work\Version.cs", "[assembly: System.Reflection.AssemblyVersion(`"$Version.0`")]")
    Get-Content "$work\info.txt"

    # componentes de WebView2 (redistribuibles, firmados por Microsoft)
    $wvRes = foreach ($f in 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll') {
        $s = Get-AuthenticodeSignature "$wv\$f"
        if ($s.Status -ne 'Valid' -or $s.SignerCertificate.Subject -notlike 'CN=Microsoft Corporation,*') { throw "Firma no válida: $f" }
        "/resource:$wv\$f,$f"
    }

    & "$fw\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ "/out:$work\Launcher.exe" "/win32manifest:$src\app.manifest" "/win32icon:$src\icono.ico" "/resource:$src\icono.ico,icono.ico" `
        "/resource:$src\ui.xaml,ui.xaml" "/resource:$work\smapi.zip,smapi.zip" "/resource:$work\info.txt,info.txt" `
        "/resource:$work\PerfilPartidas.dll,PerfilPartidas.dll" "/resource:$src\PerfilPartidas.manifest.json,PerfilPartidas.json" @wvRes "/r:$wv\Microsoft.Web.WebView2.Core.dll" "/r:$wv\Microsoft.Web.WebView2.Wpf.dll" "/lib:$fw,$fw\WPF" `
        /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll `
        /r:System.Web.Extensions.dll /r:System.Xml.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
        "$src\Lang.cs" "$src\SteamLocator.cs" "$src\Core.cs" "$src\Smapi.cs" "$src\Steam.cs" "$src\Package.cs" "$src\Mods.cs" "$src\Active.cs" "$src\Store.cs" "$src\Saves.cs" "$src\Vanilla.cs" "$src\Menus.cs" "$src\Code.cs" "$src\Nexus.cs" "$src\Browser.cs" "$src\Update.cs" "$src\App.cs" "$work\Version.cs"
    if ($LASTEXITCODE) { throw 'Falló la compilación' }
    try { Copy-Item "$work\Launcher.exe" $out -Force }
    catch { Move-Item $out "$out.viejo" -Force; Copy-Item "$work\Launcher.exe" $out } # está abierto: Windows deja renombrarlo
    "Creado: $Out $Version ($([math]::Round((Get-Item $out).Length/1MB,1)) MB)"
} finally { Remove-Item $work -Recurse -Force -ErrorAction Ignore }
