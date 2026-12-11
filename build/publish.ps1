<#
.SYNOPSIS
  Build one HexEditor distribution (PKG-10). CI and local builds use this same script.

.EXAMPLE
  ./build/publish.ps1 -Distro Portable -Arch x64
  ./build/publish.ps1 -Distro Installer -Arch arm64 -Version 1.2.0
  ./build/publish.ps1 -Distro Msix -Arch x64 -Version 1.2.0-preview.1

  Output goes to artifacts/<Distro>/<Arch>/ (file names follow PKG-26):
    Portable  : HexEditor-<ver>-<arch>-portable.zip
                (root folder HexEditor\ with HexEditor.exe, portable.marker, README.txt,
                 THIRD-PARTY-NOTICES.txt, LICENSE. PKG-05)
    Installer : HexEditor-<ver>-<arch>-Setup.exe, full/delta packages and release files (Velopack. PKG-07)
    Msix      : unsigned .msix for Microsoft Store submission (PKG-02, PKG-04).
                build/bundle-msix.ps1 combines the x64 and arm64 packages into one .msixbundle.

  -Version is the SemVer of the release (PKG-28). Without it the build is 0.0.0-local.
  -PreviousReleaseDir is a folder with the previous Velopack release (vpk download github),
  so that vpk pack can make a delta package (PKG-24 step 5).
  -RequireShellExtension makes the Msix build fail when the Windows 11 context menu DLL (HexEditor.ShellExtension,
  NativeAOT) cannot be built because the Visual C++ build tools are missing. It is on by default in GitHub Actions
  (the windows runners have the tools). Elsewhere the DLL is left out with a warning.
  -TestHooks makes a test build (-p:HexTestHooks=true: the test channel and the Test menu, test strategy 7.2)
  for the distribution tests in build/tests/. Never release a test build.
  -CSharpComponentManifest is the csharp-component.json written by build/Build-CSharpComponent.ps1 (AUTO-03 spec 3).
  The app embeds it so that it can verify and add the C# script component. Without it the script looks for
  artifacts/CSharpComponent/<arch>/csharp-component.json (or artifacts/CSharpComponent/csharp-component.json); when that is missing too, the app is built without the manifest
  (C# scripts cannot be added) and a warning is printed.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Msix', 'Installer', 'Portable')][string]$Distro,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Arch,
    [string]$Version = '0.0.0-local',
    [string]$Commit,
    [string]$Configuration = 'Release',
    [string]$PreviousReleaseDir,
    [switch]$TestHooks,
    [switch]$RequireShellExtension,
    [string]$CSharpComponentManifest
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/HexEditor.App/HexEditor.App.csproj'
$rid = "win-$Arch"
$platform = if ($Arch -eq 'x64') { 'x64' } else { 'ARM64' }
$Version = $Version.TrimStart('v')

$out = Join-Path $root "artifacts/$Distro/$Arch"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
$staging = Join-Path $root "artifacts/staging/$Distro-$Arch"
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
$publishDir = Join-Path $staging 'HexEditor'

function Invoke-Checked([string]$exe, [string[]]$arguments) {
    Write-Host "> $exe $($arguments -join ' ')"
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$exe failed with exit code $LASTEXITCODE" }
}

$common = @(
    $project, '-c', $Configuration, '-r', $rid,
    "-p:Platform=$platform", "-p:HexDistro=$Distro", "-p:HexVersion=$Version", '-nologo'
)
if ($Commit) { $common += "-p:HexCommit=$Commit" }
if ($TestHooks) { $common += '-p:HexTestHooks=true' }
# C# script component manifest (AUTO-03 spec 3): embedded into the app so that it can verify the component it adds.
if (-not $CSharpComponentManifest) {
    foreach ($candidate in "artifacts/CSharpComponent/$Arch/csharp-component.json", 'artifacts/CSharpComponent/csharp-component.json') {
        $defaultManifest = Join-Path (Split-Path -Parent $PSScriptRoot) $candidate
        if (Test-Path $defaultManifest) { $CSharpComponentManifest = $defaultManifest; break }
    }
}
if ($CSharpComponentManifest) {
    if (-not (Test-Path $CSharpComponentManifest)) { throw "The C# component manifest does not exist: $CSharpComponentManifest" }
    # The component is paired with the app version (AUTO-03 spec 3); the app downloads the zip named in the manifest from the same release.
    $componentManifest = Get-Content -Raw -Encoding utf8 $CSharpComponentManifest | ConvertFrom-Json
    if ($componentManifest.version -ne $Version) { throw "The C# component manifest is for version $($componentManifest.version), not $Version." }
    if ($componentManifest.packageName -ne "HexEditor-$Version-$Arch-csharp.zip") { Write-Warning "The C# component zip is named $($componentManifest.packageName), not HexEditor-$Version-$Arch-csharp.zip (PKG-26)." }
    $common += "-p:HexCSharpComponentManifest=$((Resolve-Path $CSharpComponentManifest).Path)"
} else {
    Write-Warning 'No C# script component manifest (run build/Build-CSharpComponent.ps1 or pass -CSharpComponentManifest). C# scripts cannot be added in this build.'
}
# Pseudo-locales (qps-ploc, qps-plocm) ship only in preview and local builds, not in stable releases (UI-46 spec 3).
$isStable = $Version -notmatch '-'
if ($isStable) { $common += '-p:HexPseudoLocales=false' }
# Velopack channel (PKG-21 spec 3). The app checks the same name (VelopackChannels in HexEditor.Platform).
$channel = "win-$Arch-" + $(if ($isStable) { 'stable' } else { 'preview' })

# The elevated helper (ENG-28, PKG-14): installer and portable bundle HexEditor.Elevated.exe. It is published self-contained
# for the same runtime identifier as the app, and only its own files (exe, dll, deps.json, runtimeconfig.json) are copied
# next to HexEditor.exe: the .NET runtime files in the app folder are the same ones (the app is self-contained too), so the
# helper runs on PCs without an installed .NET runtime. The helper is signed first (PKG-25), then the SHA-256 of its files
# (concatenated in the order of $HelperFiles, missing ones skipped; HelperIntegrity in Core computes the same) is embedded
# in the app body (PKG-24 step 2), and the exact same files are copied after the app folder has been signed.
# The Store (Msix) build does not bundle it (PKG-14 spec 6).
$HelperFiles = @('HexEditor.Elevated.exe', 'HexEditor.Elevated.dll', 'HexEditor.Elevated.deps.json', 'HexEditor.Elevated.runtimeconfig.json')

function Build-ElevatedHelper {
    $helperStaging = Join-Path $staging 'Elevated'
    $helperArgs = @('publish', (Join-Path $root 'src/HexEditor.Elevated/HexEditor.Elevated.csproj'),
        '-c', $Configuration, '-r', $rid, "-p:HexVersion=$Version", '--self-contained', 'true', '-nologo', '-o', $helperStaging)
    if ($TestHooks) { $helperArgs += '-p:HexTestHooks=true' }
    Invoke-Checked 'dotnet' $helperArgs
    $helperExe = Join-Path $helperStaging 'HexEditor.Elevated.exe'
    if (-not (Test-Path $helperExe)) { throw 'HexEditor.Elevated.exe was not produced (PKG-14).' }
    foreach ($name in $HelperFiles) {
        $file = Join-Path $helperStaging $name
        if (Test-Path $file) { & $sign -Path $file }
    }

    $buffer = New-Object System.IO.MemoryStream
    $paths = @()
    foreach ($name in $HelperFiles) {
        $file = Join-Path $helperStaging $name
        if (Test-Path $file) {
            $bytes = [System.IO.File]::ReadAllBytes($file)
            $buffer.Write($bytes, 0, $bytes.Length)
            $paths += $file
        }
    }

    $buffer.Position = 0
    $hash = (Get-FileHash -Algorithm SHA256 -InputStream $buffer).Hash
    return [pscustomobject]@{ Path = $helperExe; Files = $paths; Hash = $hash }
}

function Copy-ElevatedHelper($helper, $destination) {
    foreach ($file in $helper.Files) { Copy-Item $file (Join-Path $destination (Split-Path -Leaf $file)) -Force }
}

# Code signing (PKG-25): a no-op unless HEX_SIGNING_ENABLED is true.
$sign = Join-Path $PSScriptRoot 'sign.ps1'

# The command line hexed.exe (AUTO-36, PKG-03, PKG-05, PKG-08): a small console program that uses HexEditor.Core and
# HexEditor.Platform only (no WinUI). Like the elevated helper it is published self-contained for the same runtime identifier,
# signed, and only its own four files are copied next to HexEditor.exe (the runtime files and HexEditor.Core.dll / HexEditor.Platform.dll
# in the app folder are the same ones). The Msix build gets the files through -p:HexCliDir (the manifest declares the alias hexed.exe).
$CliFiles = @('hexed.exe', 'hexed.dll', 'hexed.deps.json', 'hexed.runtimeconfig.json')

function Build-Cli {
    $cliStaging = Join-Path $staging 'Cli'
    $cliArgs = @('publish', (Join-Path $root 'src/HexEditor.Cli/HexEditor.Cli.csproj'),
        '-c', $Configuration, '-r', $rid, "-p:HexDistro=$Distro", "-p:HexVersion=$Version", '--self-contained', 'true', '-nologo', '-o', $cliStaging)
    if ($Commit) { $cliArgs += "-p:HexCommit=$Commit" }
    if ($TestHooks) { $cliArgs += '-p:HexTestHooks=true' }
    Invoke-Checked 'dotnet' $cliArgs
    if (-not (Test-Path (Join-Path $cliStaging 'hexed.exe'))) { throw 'hexed.exe was not produced (AUTO-36).' }
    foreach ($name in $CliFiles) {
        $file = Join-Path $cliStaging $name
        if (Test-Path $file) { & $sign -Path $file }
    }
    $script:CliDir = $cliStaging
}

function Copy-Cli($cliDir, $destination) {
    foreach ($name in $CliFiles) { Copy-Item (Join-Path $cliDir $name) (Join-Path $destination $name) -Force }
}

# The self-applying patch applier (EDIT-44): a small NativeAOT exe for x64 and ARM64 (both are bundled, so that either kind of patch
# can be made on any PC). The app appends a .hexpatch to it. It needs the Visual C++ build tools (x64 and ARM64); without them the
# applier is left out with a warning (local builds only; GitHub Actions requires it). The files are copied as PatchApplier\<arch>\HexPatchApply.stub
# AFTER the app folder has been signed: the applier is never signed (EDIT-44 spec 3; a signature would also be broken by the appended patch).
function Build-PatchApplier {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $components = @('Microsoft.VisualStudio.Component.VC.Tools.x86.x64', 'Microsoft.VisualStudio.Component.VC.Tools.ARM64')
    $hasVc = (Test-Path $vswhere) -and @($components | Where-Object { -not [bool](& $vswhere -products * -requires $_ -property installationPath) }).Count -eq 0
    if (-not $hasVc) {
        if ($env:GITHUB_ACTIONS -eq 'true') { throw 'The Visual C++ build tools (x64 and ARM64) are required to build the patch applier (EDIT-44).' }
        Write-Warning 'The Visual C++ build tools (x64 and ARM64) are not installed: the build has no self-applying patch applier (EDIT-44).'
        return $null
    }
    $applierStaging = Join-Path $staging 'PatchApplier'
    foreach ($a in 'x64', 'arm64') {
        $dir = Join-Path $applierStaging "publish-$a"
        # send dotnet output to the host so it does not become part of the return value
        Invoke-Checked 'dotnet' @('publish', (Join-Path $root 'src/HexEditor.PatchApplier/HexEditor.PatchApplier.csproj'),
            '-c', $Configuration, '-r', "win-$a", "-p:HexVersion=$Version", '-nologo', '-o', $dir) | Out-Host
        $exe = Join-Path $dir 'HexPatchApply.exe'
        if (-not (Test-Path $exe)) { throw "HexPatchApply.exe ($a) was not produced (EDIT-44)." }
        New-Item -ItemType Directory -Force (Join-Path $applierStaging $a) | Out-Null
        Copy-Item $exe (Join-Path $applierStaging "$a/HexPatchApply.stub")
    }
    return $applierStaging
}

function Copy-PatchApplier($applierDir, $destination) {
    if (-not $applierDir) { return }
    foreach ($a in 'x64', 'arm64') {
        $target = Join-Path $destination "PatchApplier/$a"
        New-Item -ItemType Directory -Force $target | Out-Null
        Copy-Item (Join-Path $applierDir "$a/HexPatchApply.stub") $target -Force
    }
}

# The code editor (AUTO-20, TPL-31) bundles Monaco: every distribution must contain these files (the app never loads them from the internet).
$MonacoFiles = @('Assets/Monaco/vs/loader.js', 'Assets/Monaco/vs/editor/editor.main.js', 'Assets/Monaco/host/index.html', 'Assets/Monaco/host/host.js',
    'Assets/Monaco/host/hexeditor.d.ts', 'Assets/Monaco/LICENSE.txt', 'Assets/Monaco/ThirdPartyNotices.txt',
    'Assets/Monaco/vs/nls/lang/ja.js', 'Assets/Monaco/vs/nls/lang/de.js', 'Assets/Monaco/vs/nls/lang/zh-cn.js', 'Assets/Monaco/vs/nls/lang/pt-br.js')

function Assert-Monaco($folder) {
    foreach ($name in $MonacoFiles) {
        if (-not (Test-Path (Join-Path $folder $name))) { throw "The output is missing $name (Monaco, AUTO-20)." }
    }
}

function Assert-MonacoInPackage($package) {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($package)
    try {
        $names = @($archive.Entries | ForEach-Object { [System.Uri]::UnescapeDataString($_.FullName).Replace('\', '/') })
        foreach ($name in $MonacoFiles) {
            if ($names -notcontains $name) { throw "The package is missing $name (Monaco, AUTO-20)." }
        }
    }
    finally { $archive.Dispose() }
}

switch ($Distro) {
    'Portable' {
        $helper = Build-ElevatedHelper
        Invoke-Checked 'dotnet' (@('publish') + $common + @("-p:HexHelperSha256=$($helper.Hash)", '-o', $publishDir))
        if (Get-ChildItem $publishDir -Filter 'Velopack*.dll') { throw 'Portable output must not contain Velopack (PKG-10).' }
        & $sign -Path $publishDir
        Copy-ElevatedHelper $helper $publishDir
        Build-Cli | Out-Null
        Copy-Cli $script:CliDir $publishDir
        Copy-PatchApplier (Build-PatchApplier) $publishDir
        Assert-Monaco $publishDir

        # The marker tells the app to keep its data next to the exe (PKG-05, PKG-12, PKG-13).
        Set-Content -Path (Join-Path $publishDir 'portable.marker') -Value '' -Encoding ascii -NoNewline
        Copy-Item (Join-Path $PSScriptRoot 'portable/README.txt') $publishDir
        Copy-Item (Join-Path $root 'LICENSE') (Join-Path $publishDir 'LICENSE.txt')
        foreach ($required in 'HexEditor.exe', 'HexEditor.Elevated.exe', 'hexed.exe', 'hexed.dll', 'portable.marker', 'README.txt', 'THIRD-PARTY-NOTICES.txt', 'manual\en\index.html', 'manual\ja\index.html') {
            if (-not (Test-Path (Join-Path $publishDir $required))) { throw "Portable output is missing $required (PKG-05, PKG-14, AUTO-36, UI-59)." }
        }

        $zip = Join-Path $out "HexEditor-$Version-$Arch-portable.zip"
        # The zip has one root folder HexEditor\ (PKG-05 spec 1).
        # Entries are written one by one with '/' separators (Windows PowerShell 5.1 would write '\').
        Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
        $archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            $base = Split-Path -Parent $publishDir
            foreach ($file in Get-ChildItem $publishDir -Recurse -File) {
                $entry = $file.FullName.Substring($base.Length + 1).Replace('\', '/')
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal)
            }
        }
        finally { $archive.Dispose() }
        Write-Host "Created $zip"
    }
    'Installer' {
        $helper = Build-ElevatedHelper
        Invoke-Checked 'dotnet' (@('publish') + $common + @("-p:HexHelperSha256=$($helper.Hash)", '-o', $publishDir))
        if (-not (Get-ChildItem $publishDir -Filter 'Velopack*.dll')) { throw 'Installer output must contain Velopack (PKG-10).' }
        # The user manual (UI-59) is built by HexEditor.App.csproj (HexBuildManual) into manual\.
        if (-not (Test-Path (Join-Path $publishDir 'manual/en/index.html'))) { throw 'Installer output is missing the user manual (UI-59).' }
        & $sign -Path $publishDir
        Copy-ElevatedHelper $helper $publishDir
        Build-Cli | Out-Null
        Copy-Cli $script:CliDir $publishDir
        Copy-PatchApplier (Build-PatchApplier) $publishDir
        Assert-Monaco $publishDir
        Push-Location $root
        try {
            Invoke-Checked 'dotnet' @('tool', 'restore')
            $pack = @(
                'vpk', 'pack',
                '--packId', 'HexEditor',
                # Velopack needs a version >= 0.0.1, so a local build (0.0.0-local) is packed as 0.0.1-local (PKG-28 spec 2).
                '--packVersion', $(if ($Version -eq '0.0.0-local') { '0.0.1-local' } else { $Version }),
                '--packDir', $publishDir,
                '--mainExe', 'HexEditor.exe',
                '--packTitle', 'TekuTeku Hex Editor',
                '--packAuthors', 'Hiroyura',
                '--icon', (Join-Path $root 'src/HexEditor.App/Assets/AppIcon.ico'),
                '--shortcuts', 'StartMenuRoot',
                '--noPortable',
                '--runtime', $rid,
                # Channels (PKG-21 spec 3): win-<arch>-stable for stable versions, win-<arch>-preview otherwise.
                '--channel', $channel,
                '--outputDir', $out)
            if ($PreviousReleaseDir -and (Test-Path $PreviousReleaseDir)) {
                # vpk pack makes a delta package against the newest full package in the output folder.
                Get-ChildItem $PreviousReleaseDir -File | Copy-Item -Destination $out
            }
            if ($env:HEX_SIGNING_ENABLED -eq 'true') {
                # Setup.exe and Update.exe are signed through the same script (PKG-25 spec 5).
                $pack += @('--signTemplate', "pwsh -NoProfile -File `"$sign`" -Path {{file}}")
            }
            Invoke-Checked 'dotnet' $pack
        }
        finally { Pop-Location }
        # File name required by PKG-07 and PKG-26: HexEditor-<ver>-<arch>-Setup.exe. The Velopack name stays
        # as well, because vpk upload reads it from the release files.
        Copy-Item (Join-Path $out "HexEditor-$channel-Setup.exe") (Join-Path $out "HexEditor-$Version-$Arch-Setup.exe")
    }
    'Msix' {
        # The COM server of the Windows 11 context menu "Open with TekuTeku Hex Editor" (UI-55, PKG-03 spec 1): a NativeAOT DLL
        # (needs the C++ build tools of Visual Studio). HexEditor.App.csproj puts it into the package.
        # Without the Visual C++ tools for the target architecture the DLL is left out (local builds only).
        $vcComponent = if ($Arch -eq 'x64') { 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64' } else { 'Microsoft.VisualStudio.Component.VC.Tools.ARM64' }
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        $hasVc = (Test-Path $vswhere) -and [bool](& $vswhere -products * -requires $vcComponent -property installationPath)
        $requireShell = $RequireShellExtension -or $env:GITHUB_ACTIONS -eq 'true'
        $shellExtension = $null
        if ($hasVc) {
            $shellExtension = Join-Path $staging 'ShellExtension'
            Invoke-Checked 'dotnet' @('publish', (Join-Path $root 'src/HexEditor.ShellExtension/HexEditor.ShellExtension.csproj'),
                '-c', $Configuration, '-r', $rid, "-p:HexVersion=$Version", '-nologo', '-o', $shellExtension)
            if (-not (Test-Path (Join-Path $shellExtension 'HexEditor.ShellExtension.dll'))) { throw 'HexEditor.ShellExtension.dll was not produced (UI-55).' }
        }
        elseif ($requireShell) {
            throw "The Visual C++ build tools ($vcComponent) are required to build HexEditor.ShellExtension (UI-55)."
        }
        else {
            Write-Warning "The Visual C++ build tools ($vcComponent) are not installed: the package has no Windows 11 context menu (UI-55)."
        }
        # Store-only and unsigned: the Store signs it on submission (PKG-02, PKG-04).
        $msixExtra = @(if ($shellExtension) { "-p:HexShellExtensionDir=$shellExtension" })
        # hexed.exe (AUTO-36): the manifest declares the execution alias hexed.exe in the extensions of the only application (PKG-03 spec 5).
        Build-Cli | Out-Null
        $msixExtra += "-p:HexCliDir=$script:CliDir"
        $applierDir = Build-PatchApplier
        if ($applierDir) { $msixExtra += "-p:HexPatchApplierDir=$applierDir" }
        Invoke-Checked 'dotnet' (@('publish') + $common + $msixExtra + @(
            '-p:GenerateAppxPackageOnBuild=true',
            '-p:AppxPackageSigningEnabled=false',
            '-p:AppxBundle=Never',
            "-p:AppxPackageDir=$staging\AppPackages\"))
        $msix = Get-ChildItem (Join-Path $staging 'AppPackages') -Recurse -Filter '*.msix' |
            Where-Object { $_.FullName -notmatch '\\Dependencies\\' } | Select-Object -First 1
        if (-not $msix) { throw 'No .msix was produced.' }
        Assert-MonacoInPackage $msix.FullName
        Copy-Item $msix.FullName (Join-Path $out "HexEditor-$Version-$Arch.msix")
    }
}

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
Get-ChildItem $out -Recurse -File | Where-Object { $_.Extension -in '.zip', '.exe', '.msix', '.nupkg' } |
    ForEach-Object { '{0,12:N0}  {1}' -f $_.Length, $_.FullName }
