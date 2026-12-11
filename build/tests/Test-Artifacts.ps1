<#
.SYNOPSIS
  Distribution tests that inspect the build output without running the app.

.DESCRIPTION
  Run after build/publish.ps1 has built the distributions into -ArtifactsDir.
    TC-PKG-10-01  6 builds exist; Velopack only in the installer
    TC-PKG-10-02  an invalid HexDistro fails the build
    TC-PKG-04-01  the Store package declares runFullTrust, not allowElevation, and has no elevated helper process
    TC-UI-46-03   a stable build contains no pseudo-locale resources (only with -Stable)
    TC-AUTO-03-01 no Roslyn (C# script component) in the distributions
    TC-UI-59-08   the user manual is bundled in every distribution
  Also checks the portable zip layout (PKG-05 spec 1) and the generated MSIX version (PKG-03 spec 4).
#>
[CmdletBinding()]
param(
    [string]$ArtifactsDir,
    [string]$Version = '0.0.0-local',
    [switch]$Stable,
    [switch]$SkipInvalidDistro
)

$ErrorActionPreference = 'Stop'
if (-not $ArtifactsDir) { $ArtifactsDir = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'artifacts' }
. "$PSScriptRoot/TestCase.ps1"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$Version = $Version.TrimStart('v')

function Get-ZipEntries([string]$Path) {
    $zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
    try { @($zip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') }) } finally { $zip.Dispose() }
}

function Test-ZipContains([string]$Path, [string]$Pattern) {
    $zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
    try {
        foreach ($e in $zip.Entries) {
            if ($e.FullName -like '*.pri') {
                $s = $e.Open(); $m = New-Object System.IO.MemoryStream
                try { $s.CopyTo($m) } finally { $s.Dispose() }
                $bytes = $m.ToArray()
                $ascii = [System.Text.Encoding]::ASCII.GetString($bytes)
                $utf16 = [System.Text.Encoding]::Unicode.GetString($bytes)
                if ($ascii -match $Pattern -or $utf16 -match $Pattern) { return $true }
            }
            if ($e.FullName -match $Pattern) { return $true }
        }
        return $false
    } finally { $zip.Dispose() }
}

Invoke-TestCase 'TC-PKG-10-01' '6 builds and Velopack DLL' {
    foreach ($arch in 'x64', 'arm64') {
        $zip = Join-Path $ArtifactsDir "Portable/$arch/HexEditor-$Version-$arch-portable.zip"
        $setup = Join-Path $ArtifactsDir "Installer/$arch/HexEditor-$Version-$arch-Setup.exe"
        $msix = Join-Path $ArtifactsDir "Msix/$arch/HexEditor-$Version-$arch.msix"
        foreach ($f in $zip, $setup, $msix) { Assert-True (Test-Path $f) "missing $f" }
        $entries = Get-ZipEntries $zip
        Assert-True (-not ($entries | Where-Object { $_ -match '/Velopack[^/]*\.dll$' })) "Velopack DLL in $zip"
        $full = Get-ChildItem (Join-Path $ArtifactsDir "Installer/$arch") -Filter '*-full.nupkg' | Select-Object -First 1
        Assert-True ($null -ne $full) "no full package for $arch"
        Assert-True (@((Get-ZipEntries $full.FullName) -match 'Velopack\.dll$').Count -gt 0) "Velopack.dll not in $($full.Name)"
    }
}

Invoke-TestCase 'PKG-05-1' 'portable zip layout' {
    foreach ($arch in 'x64', 'arm64') {
        $entries = Get-ZipEntries (Join-Path $ArtifactsDir "Portable/$arch/HexEditor-$Version-$arch-portable.zip")
        foreach ($required in 'HexEditor/HexEditor.exe', 'HexEditor/hexed.exe', 'HexEditor/hexed.dll', 'HexEditor/hexed.runtimeconfig.json', 'HexEditor/portable.marker', 'HexEditor/README.txt', 'HexEditor/THIRD-PARTY-NOTICES.txt') {
            Assert-True ($entries -contains $required) "$required missing ($arch)"
        }
        Assert-True (-not ($entries | Where-Object { -not $_.StartsWith('HexEditor/') })) "entries outside the HexEditor/ root folder ($arch)"
    }
}

Invoke-TestCase 'PKG-03-4' 'MSIX version generated from HexVersion' {
    $expected = ((& dotnet msbuild (Join-Path $root 'src/HexEditor.Platform/HexEditor.Platform.csproj') -nologo "-p:HexVersion=$Version" -getProperty:HexMsixVersion) | Out-String).Trim()
    foreach ($arch in 'x64', 'arm64') {
        $zip = [System.IO.Compression.ZipFile]::OpenRead((Join-Path $ArtifactsDir "Msix/$arch/HexEditor-$Version-$arch.msix"))
        try {
            $s = $zip.GetEntry('AppxManifest.xml').Open(); $r = New-Object System.IO.StreamReader($s)
            try { [xml]$manifest = $r.ReadToEnd() } finally { $r.Dispose() }
        } finally { $zip.Dispose() }
        Assert-True ($manifest.Package.Identity.Version -eq $expected) "$arch msix version $($manifest.Package.Identity.Version), expected $expected"
        Assert-True ($manifest.Package.Identity.Name -eq '9B6C9F60.TekuTekuHexEditor') "Identity Name is $($manifest.Package.Identity.Name)"
    }
}

Invoke-TestCase 'TC-PKG-04-01' 'Store package: runFullTrust, no allowElevation, no elevated helper' {
    foreach ($arch in 'x64', 'arm64') {
        $path = Join-Path $ArtifactsDir "Msix/$arch/HexEditor-$Version-$arch.msix"
        $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
        try {
            $s = $zip.GetEntry('AppxManifest.xml').Open(); $r = New-Object System.IO.StreamReader($s)
            try { $text = $r.ReadToEnd() } finally { $r.Dispose() }
            $names = @($zip.Entries | ForEach-Object { $_.FullName })
        } finally { $zip.Dispose() }
        [xml]$manifest = $text
        $capabilities = @($manifest.Package.Capabilities.ChildNodes | ForEach-Object { $_.GetAttribute('Name') })
        Assert-True ($capabilities -contains 'runFullTrust') "$arch msix has no runFullTrust ($($capabilities -join ', '))"
        Assert-True ($capabilities -notcontains 'allowElevation') "$arch msix declares allowElevation"
        Assert-True ($text -notmatch 'allowElevation') "$arch AppxManifest.xml mentions allowElevation"
        # The Store version does not include the elevated helper process (PKG-04 spec 1, PKG-14).
        Assert-True (-not ($names | Where-Object { $_ -match '(^|/)HexEditor\.Elevated\.exe$' })) "$arch msix contains HexEditor.Elevated.exe"
    }
}

Invoke-TestCase 'TC-AUTO-03-01' 'no Roslyn (C# script component) in the distributions' {
    foreach ($arch in 'x64', 'arm64') {
        $full = Get-ChildItem (Join-Path $ArtifactsDir "Installer/$arch") -Filter '*-full.nupkg' | Select-Object -First 1
        foreach ($f in (Join-Path $ArtifactsDir "Portable/$arch/HexEditor-$Version-$arch-portable.zip"), (Join-Path $ArtifactsDir "Msix/$arch/HexEditor-$Version-$arch.msix"), $full.FullName) {
            $roslyn = @((Get-ZipEntries $f) | Where-Object { $_ -match '(^|/)Microsoft\.CodeAnalysis[^/]*\.dll$' -or $_ -match '(^|/)HexEditor\.Scripting\.CSharp\.dll$' })
            Assert-True ($roslyn.Count -eq 0) "C# script component files in ${f}: $($roslyn -join ', ')"
            Assert-True (-not (@(Get-ZipEntries $f) | Where-Object { $_ -match '(^|/)components/csharp/' })) "components/csharp/ in $f"
        }
    }
}

Invoke-TestCase 'PKG-03-5' 'MSIX: hexed.exe is packaged and declared as an App Execution Alias (console) of the only application' {
    foreach ($arch in 'x64', 'arm64') {
        $path = Join-Path $ArtifactsDir "Msix/$arch/HexEditor-$Version-$arch.msix"
        $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
        try {
            $s = $zip.GetEntry('AppxManifest.xml').Open(); $r = New-Object System.IO.StreamReader($s)
            try { $text = $r.ReadToEnd() } finally { $r.Dispose() }
            $names = @($zip.Entries | ForEach-Object { $_.FullName })
        } finally { $zip.Dispose() }
        foreach ($file in 'hexed.exe', 'hexed.dll', 'hexed.deps.json', 'hexed.runtimeconfig.json') {
            Assert-True ($names -contains $file) "$arch msix does not contain $file"
        }
        [xml]$manifest = $text
        $aliases = @($manifest.SelectNodes("//*[local-name()='ExecutionAlias']") | ForEach-Object { $_.GetAttribute('Alias') })
        Assert-True ($aliases -contains 'hexed.exe') "$arch msix has no alias hexed.exe ($($aliases -join ', '))"
        # The Store accepts only one Application without AppListEntry="none" (no headless app), and an Application can have
        # only one execution alias extension: hexeditor.exe is not declared in the release build (PKG-03 spec 5).
        $applications = @($manifest.SelectNodes("//*[local-name()='Application']"))
        Assert-True ($applications.Count -eq 1) "$arch msix has $($applications.Count) applications"
        Assert-True ($text -notmatch 'AppListEntry=') "$arch msix declares AppListEntry (a headless app)"
        Assert-True ($aliases -notcontains 'hexeditor.exe') "$arch msix declares the alias hexeditor.exe (only test builds have it)"
        Assert-True ($text -match 'Subsystem="console"') "$arch msix does not declare the console subsystem for hexed.exe"
    }
}

Invoke-TestCase 'TC-UI-59-08' 'the user manual (en, ja) is bundled in every distribution' {
    foreach ($arch in 'x64', 'arm64') {
        $full = Get-ChildItem (Join-Path $ArtifactsDir "Installer/$arch") -Filter '*-full.nupkg' | Select-Object -First 1
        foreach ($f in (Join-Path $ArtifactsDir "Portable/$arch/HexEditor-$Version-$arch-portable.zip"), (Join-Path $ArtifactsDir "Msix/$arch/HexEditor-$Version-$arch.msix"), $full.FullName) {
            $entries = @(Get-ZipEntries $f)
            foreach ($required in 'manual/en/index.html', 'manual/ja/index.html', 'manual/en/scripting.html', 'manual/assets/manual.css', 'manual/manual-index.json') {
                Assert-True (@($entries | Where-Object { $_ -match ('(^|/)' + [regex]::Escape($required) + '$') }).Count -eq 1) "$required missing in $f"
            }
        }
    }
}

if (-not $SkipInvalidDistro) {
    Invoke-TestCase 'TC-PKG-10-02' 'invalid HexDistro' {
        $log = & dotnet build (Join-Path $root 'src/HexEditor.App/HexEditor.App.csproj') -p:HexDistro=Foo -p:Platform=x64 -r win-x64 -nologo 2>&1 | Out-String
        Assert-True ($LASTEXITCODE -ne 0) 'the build with HexDistro=Foo succeeded'
        Assert-True ($log -match 'HexDistro') 'the error does not mention HexDistro'
    }
}

if ($Stable) {
    Invoke-TestCase 'TC-UI-46-03' 'no pseudo-locales in a stable build' {
        foreach ($arch in 'x64', 'arm64') {
            foreach ($f in (Join-Path $ArtifactsDir "Portable/$arch/HexEditor-$Version-$arch-portable.zip"), (Join-Path $ArtifactsDir "Msix/$arch/HexEditor-$Version-$arch.msix")) {
                Assert-True (-not (Test-ZipContains $f 'qps-ploc')) "pseudo-locale resources in $f"
            }
            $full = Get-ChildItem (Join-Path $ArtifactsDir "Installer/$arch") -Filter '*-full.nupkg' | Select-Object -First 1
            Assert-True (-not (Test-ZipContains $full.FullName 'qps-ploc')) "pseudo-locale resources in $($full.Name)"
        }
    }
}

Complete-TestRun 'Artifact tests'
