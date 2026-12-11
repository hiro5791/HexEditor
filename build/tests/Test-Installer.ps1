<#
.SYNOPSIS
  Distribution tests of the installer version (CI runners only: this installs and uninstalls HexEditor).

.DESCRIPTION
    TC-PKG-07-01  installs without UAC: Setup.exe exits 0 and current\HexEditor.exe exists and starts
    TC-PKG-07-02  Start menu shortcut, no desktop shortcut
    TC-PKG-07-03  "Apps" entry (Uninstall key) and uninstall from it
    TC-PKG-07-04  App Paths: ShellExecute "HexEditor" starts current\HexEditor.exe
    TC-PKG-07-06  a new command prompt (environment read again from the registry) runs "hexed --version": the version of
                  the build, exit code 0
    TC-PKG-11-02  the Velopack hook arguments exit within 5 s without a window
    TC-PKG-09-01  data is kept by a default uninstall
    TC-PKG-09-02  uninstall.removeUserData = true removes the data folder
    TC-PKG-08-01  after the installation: the context menu key and every key of ShellRegistration exist; the user
                  PATH has %LocalAppData%\HexEditor\current\ once at its end and its other entries are unchanged
    TC-PKG-08-02  after the uninstallation: no key or value of ShellRegistration remains; the user PATH is as before
    TC-PKG-08-04  no writes to HKLM by Setup.exe, Update.exe and HexEditor.exe during all of the above
                  (Process Monitor records from the first install to the last uninstall; the values that Windows
                  itself keeps, see Test-WindowsManagedRegistryPath in ProcessMonitor.ps1, are not counted)
    TC-UI-54-01   the classic context menu "Open with HexEditor" is registered in HKCU with the app icon
    TC-UI-54-04   three files opened with the menu end up in one process (the tabs are checked with a test build)
    TC-UI-55-02   signed (HEX_SIGNING_ENABLED): the sparse package is registered and the new context menu has "Open with HexEditor"
                  (skipped as out of scope while code signing is off: PKG-25)
    TC-UI-55-03   unsigned: the classic menu "Open with HexEditor" (Shell API) opens the file; no sparse package
    TC-UI-56-01   .hexproj is associated with HexEditor and opens it
    TC-UI-56-02   the default app of .iso does not change; HexEditor is added to "Open with"
  The UAC part of TC-PKG-07-01 (consent.exe) needs a dedicated runner account and is not checked here.
  The update step of TC-PKG-08-04 waits for the updater (PKG-18, phase 1).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Setup
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/TestCase.ps1"
. "$PSScriptRoot/ProcessMonitor.ps1"
. "$PSScriptRoot/Explorer.ps1"
. "$PSScriptRoot/AppDriver.ps1"
if (-not $env:GITHUB_ACTIONS) { throw 'This script installs HexEditor; run it only on CI runners.' }

# TC-PKG-08-04: record every registry access from the first installation to the last uninstallation.
$procmon = $null
$procmonError = $null
$backing = Join-Path $env:RUNNER_TEMP 'installer-events.pml'
try {
    $procmon = Get-ProcessMonitor (Join-Path $env:RUNNER_TEMP 'procmon')
    Start-ProcessMonitor $procmon $backing
} catch {
    $procmon = $null
    $procmonError = "$_"
}

$installRoot = Join-Path $env:LOCALAPPDATA 'HexEditor'
$exe = Join-Path $installRoot 'current/HexEditor.exe'
$dataRoot = Join-Path $env:LOCALAPPDATA 'HexEditorData'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HexEditor'
$appPathsKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\HexEditor.exe'

function Stop-HexEditor { Get-Process HexEditor -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 500 }

# -Interactive runs Setup.exe as a person does (it asks nothing); only then it starts the app after the installation
# (PKG-07 spec 3). --silent installs without the start.
function Install-HexEditor([switch]$Interactive) {
    $arguments = if ($Interactive) { @() } else { @('--silent') }
    $p = if ($arguments) { Start-Process $Setup -ArgumentList $arguments -PassThru } else { Start-Process $Setup -PassThru }
    # WaitForExit, not -Wait: -Wait can also wait for the app that Setup.exe starts.
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { throw "Setup.exe exit code $($p.ExitCode)" }
    Start-Sleep -Seconds 3
}

function Uninstall-HexEditor {
    Stop-HexEditor
    $command = (Get-ItemProperty $uninstallKey).UninstallString
    $exePart = if ($command -match '^"([^"]+)"\s*(.*)$') { $Matches[1] } else { ($command -split ' ', 2)[0] }
    $argPart = if ($command -match '^"([^"]+)"\s*(.*)$') { $Matches[2] } else { ($command -split ' ', 2)[1] }
    $p = Start-Process $exePart -ArgumentList "$argPart --silent" -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "uninstall exit code $($p.ExitCode)" }
    Start-Sleep -Seconds 3
}

if (Test-Path $dataRoot) { Remove-Item $dataRoot -Recurse -Force }

# The default app of a file type (AssocQueryString ASSOCSTR_EXECUTABLE) for TC-UI-56-02.
Add-Type -Namespace HexTest -Name Assoc -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern int AssocQueryStringW(int flags, int str, string assoc, string extra, System.Text.StringBuilder output, ref int length);
'@
function Get-DefaultApp([string]$Extension) {
    $length = 1024
    $sb = New-Object System.Text.StringBuilder $length
    $hr = [HexTest.Assoc]::AssocQueryStringW(0, 2, $Extension, 'open', $sb, [ref]$length)
    if ($hr -ne 0) { return '' }
    # No default app: "Open with" (OpenWith.exe) is reported once the extension key exists (for example after
    # HexEditor is added to its OpenWithProgids). Both mean the same and are returned as ''.
    if ((Split-Path -Leaf $sb.ToString()) -ieq 'OpenWith.exe') { return '' }
    $sb.ToString()
}
$isoDefaultBefore = Get-DefaultApp '.iso'

# The registration list of ShellRegistration (src/HexEditor.Platform/Shell/ShellRegistration.cs; the Platform test
# InstallerScriptListsEveryShellRegistrationKey keeps this copy equal to it): keys that the hooks own, and the
# value HexEditor.Binary in OpenWithProgids of the "Open with" extensions.
$shellRegistrationKeys = @(
    'Software\Microsoft\Windows\CurrentVersion\App Paths\HexEditor.exe',
    'Software\Classes\*\shell\HexEditor',
    'Software\Classes\HexEditor.Project',
    'Software\Classes\HexEditor.Workspace',
    'Software\Classes\HexEditor.Binary',
    'Software\Classes\.hexproj',
    'Software\Classes\.hexworkspace'
)
$openWithExtensions = @('.bin', '.dat', '.img', '.rom', '.dmp', '.raw', '.iso')

# The user PATH (HKCU\Environment, not expanded) as its entries.
function Get-UserPathEntries {
    $value = (Get-Item 'HKCU:\Environment').GetValue('Path', '', 'DoNotExpandEnvironmentNames')
    @("$value" -split ';' | Where-Object { $_ })
}
$userPathBefore = Get-UserPathEntries
$commandLineFolder = (Join-Path $installRoot 'current') + '\'
$contextMenuKey = 'HKCU:\Software\Classes\*\shell\HexEditor'

# Waits until HexEditor runs for the file (its command line has the file name).
function Wait-HexEditorFor([string]$FileName, [int]$Seconds = 30) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $found = @(Get-HexEditorFor $FileName)
        if ($found.Count -gt 0) { return $found[0] }
        Start-Sleep -Milliseconds 250
    }
    throw "HexEditor did not start for $FileName within $Seconds s."
}

Invoke-TestCase 'TC-PKG-07-01' 'install as a normal user' {
    Install-HexEditor -Interactive
    Assert-True (Test-Path $exe) "$exe missing"
    $deadline = (Get-Date).AddSeconds(30)
    $running = $null
    while (-not $running -and (Get-Date) -lt $deadline) {
        $running = Get-Process HexEditor -ErrorAction SilentlyContinue | Where-Object { $_.Path -ieq $exe } | Select-Object -First 1
        if (-not $running) { Start-Sleep -Milliseconds 500 }
    }
    Assert-True ($null -ne $running) 'the app did not start after installation'
    Assert-True (Wait-MainWindow $running) 'the app started after installation has no window'
    Stop-HexEditor
}

Invoke-TestCase 'TC-PKG-07-02' 'Start menu shortcut only' {
    $start = Get-ChildItem (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs') -Recurse -Filter 'TekuTeku Hex Editor*.lnk'
    Assert-True ($start.Count -ge 1) 'no Start menu shortcut'
    $shell = New-Object -ComObject WScript.Shell
    Assert-True ($shell.CreateShortcut($start[0].FullName).TargetPath -ieq $exe) 'the shortcut does not point to current\HexEditor.exe'
    foreach ($desktop in [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory')) {
        Assert-True (-not (Get-ChildItem $desktop -Filter 'TekuTeku Hex Editor*.lnk' -ErrorAction SilentlyContinue)) "desktop shortcut in $desktop"
    }
}

Invoke-TestCase 'TC-PKG-08-01' 'registration and PATH after the installation' {
    # 2. The context menu and the keys of ShellRegistration.
    Assert-True (Test-Path -LiteralPath $contextMenuKey) "$contextMenuKey does not exist"
    foreach ($key in $shellRegistrationKeys) { Assert-True (Test-Path -LiteralPath "HKCU:\$key") "HKCU\$key does not exist" }
    foreach ($ext in $openWithExtensions) {
        $values = Get-ItemProperty -LiteralPath "HKCU:\Software\Classes\$ext\OpenWithProgids" -ErrorAction SilentlyContinue
        Assert-True ($null -ne $values -and $values.PSObject.Properties.Name -contains 'HexEditor.Binary') "HexEditor.Binary is not in $ext\OpenWithProgids"
    }
    # 3. The user PATH: the folder once at the end, the other entries unchanged.
    $after = Get-UserPathEntries
    $ours = @($after | Where-Object { $_.TrimEnd('\') -ieq $commandLineFolder.TrimEnd('\') })
    Assert-True ($ours.Count -eq 1) "$commandLineFolder is $($ours.Count) times in the user PATH: $($after -join ';')"
    Assert-True ($after[-1].TrimEnd('\') -ieq $commandLineFolder.TrimEnd('\')) "the last PATH entry is $($after[-1])"
    $others = @($after | Where-Object { $_.TrimEnd('\') -ine $commandLineFolder.TrimEnd('\') })
    Assert-True (($others -join ';') -eq ($userPathBefore -join ';')) "the other PATH entries changed: '$($userPathBefore -join ';')' -> '$($others -join ';')'"
}

Invoke-TestCase 'TC-PKG-07-04' 'App Paths' {
    Assert-True ((Get-ItemProperty $appPathsKey).'(default)' -ieq $exe) 'App Paths does not point to current\HexEditor.exe'
    # A control entry first: on the GitHub runners (an elevated administrator session) ShellExecute does not find
    # App Paths in HKCU even for an entry to whoami.exe. Then only the registration above can be checked.
    $control = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\hexeditor-apppaths-control.exe'
    New-Item -Force $control -Value (Join-Path $env:SystemRoot 'System32\whoami.exe') | Out-Null
    try {
        $shellFindsAppPaths = $true
        try { Start-Process 'hexeditor-apppaths-control' -WindowStyle Hidden -ErrorAction Stop } catch { $shellFindsAppPaths = $false }
    } finally { Remove-Item $control -Force }
    if (-not $shellFindsAppPaths) {
        Add-TestNote 'TC-PKG-07-04: ShellExecute on this runner does not use App Paths in HKCU (even for a control entry); only the App Paths value was checked.'
        return
    }
    $p = Start-Process 'HexEditor' -PassThru
    try {
        Assert-True (Wait-MainWindow $p) 'no window'
        Assert-True ($p.Path -ieq $exe) "started $($p.Path)"
    } finally { Stop-HexEditor }
}

Invoke-TestCase 'TC-PKG-07-06' 'hexed works in a new command prompt' {
    # 1. A new cmd.exe whose environment is read again from the registry (the PATH the installation added), "hexed --version".
    $machine = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $user = [Environment]::GetEnvironmentVariable('Path', 'User')
    $info = New-Object System.Diagnostics.ProcessStartInfo $env:ComSpec
    $info.Arguments = '/c hexed --version'
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.CreateNoWindow = $true
    $info.WorkingDirectory = $env:USERPROFILE
    $info.EnvironmentVariables['Path'] = "$machine;$user"
    $process = [System.Diagnostics.Process]::Start($info)
    $stdout = $process.StandardOutput.ReadToEnd().Trim()
    $stderr = $process.StandardError.ReadToEnd().Trim()
    $process.WaitForExit()
    # 2. The version of the build and exit code 0.
    $hexed = Join-Path (Split-Path -Parent $exe) 'hexed.exe'
    Assert-True (Test-Path $hexed) "$hexed missing"
    $expected = (Get-Item $hexed).VersionInfo.ProductVersion
    Assert-True ($process.ExitCode -eq 0) "exit code $($process.ExitCode): $stdout $stderr"
    Assert-True ($stdout -eq "hexed $expected") "output '$stdout' is not 'hexed $expected'"
}

Invoke-TestCase 'TC-PKG-11-02' 'Velopack hook arguments' {
    foreach ($hook in '--veloapp-install', '--veloapp-updated', '--veloapp-obsolete') {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process $exe -ArgumentList $hook, '0.0.1' -PassThru
        $windowed = $false
        while (-not $p.HasExited -and $sw.Elapsed.TotalSeconds -lt 10) { $p.Refresh(); if ($p.MainWindowHandle -ne 0) { $windowed = $true }; Start-Sleep -Milliseconds 100 }
        if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force; throw "$hook did not exit" }
        Assert-True (-not $windowed) "$hook created a window"
        Assert-True ($sw.Elapsed.TotalSeconds -lt 5) "$hook took $($sw.Elapsed.TotalSeconds) s"
    }
    Assert-True (Test-Path (Join-Path $dataRoot 'logs/install.log')) 'install.log was not written'
}

Invoke-TestCase 'TC-UI-54-01' 'context menu "Open with HexEditor" without UAC' {
    Assert-True (Test-Path -LiteralPath $contextMenuKey) "$contextMenuKey does not exist"
    $menu = Get-ItemProperty -LiteralPath $contextMenuKey
    Assert-True ($menu.'(default)' -like '*Hex Editor*') "menu name '$($menu.'(default)')'"
    Assert-True ($menu.Icon -like "*$exe*") "icon '$($menu.Icon)'"
    $command = (Get-ItemProperty -LiteralPath "$contextMenuKey\command").'(default)'
    Assert-True ($command -eq ('"' + $exe + '" "%1"')) "command '$command'"
    $file = Join-Path $env:RUNNER_TEMP 'menu-test.bin'
    [System.IO.File]::WriteAllBytes($file, [byte[]](0..255))
    $verbs = Get-ContextMenuVerbs $file
    Assert-True (@($verbs | Where-Object { ($_.Name -replace '&', '') -like '*Hex Editor*' }).Count -ge 1) ("verbs: " + (($verbs | ForEach-Object { $_.Name }) -join ', '))
    Add-TestNote 'TC-UI-54-01: the UAC part (no elevated process during the installation) needs a standard user account on the runner.'
}

Invoke-TestCase 'TC-UI-54-04' 'three files from the context menu: one process' {
    Stop-HexEditor
    $folder = Join-Path $env:RUNNER_TEMP 'files50'
    New-Item -ItemType Directory -Force $folder | Out-Null
    $files = foreach ($n in 1..3) { $f = Join-Path $folder ('file{0:D2}.bin' -f $n); [System.IO.File]::WriteAllBytes($f, [byte[]](@($n) * 4096)); $f }
    foreach ($f in $files) {
        $verb = Get-ContextMenuVerbs $f | Where-Object { ($_.Name -replace '&', '') -like '*Hex Editor*' } | Select-Object -First 1
        Assert-True ($null -ne $verb) "no HexEditor verb for $f"
        $verb.DoIt()
    }
    Start-Sleep -Seconds 10
    $running = @(Get-Process HexEditor -ErrorAction SilentlyContinue | Where-Object { $_.Path -ieq $exe })
    try {
        Assert-True ($running.Count -eq 1) "$($running.Count) HexEditor processes"
        Assert-True ($running[0].MainWindowHandle -ne 0) 'no window'
    } finally { Stop-HexEditor }
    Add-TestNote 'TC-UI-54-04: the 3 tabs are counted with a test build (test channel); this release build only shows one process and one window.'
}

Invoke-TestCase 'TC-UI-55-03' 'unsigned installer: classic menu, no sparse package' {
    # TD-SEQ-1M (1 MiB of 00 01 .. FF repeated).
    $folder = Join-Path $env:RUNNER_TEMP 'menu55'
    New-Item -ItemType Directory -Force $folder | Out-Null
    $file = Join-Path $folder 'seq.bin'
    [System.IO.File]::WriteAllBytes($file, [byte[]]((0..255) * 4096))
    Stop-HexEditor
    # 1. The classic menu item through the Shell API, and run it.
    $verb = Get-HexEditorVerb $file
    Assert-True ($null -ne $verb) 'no "Open with HexEditor" in the classic context menu'
    $verb.DoIt()
    try {
        # 2. HexEditor starts with the file.
        $started = Wait-HexEditorFor 'seq.bin'
        Assert-True ($started.ExecutablePath -ieq $exe) "the menu started $($started.ExecutablePath)"
    } finally { Stop-HexEditor }
    # 3. No sparse package (UI-55 spec 2 and 3: not provided while code signing is off).
    $packages = Get-HexEditorPackages
    Assert-True ($packages.Count -eq 0) "packages: $(($packages | ForEach-Object { $_.PackageFullName }) -join ', ')"
    Add-TestNote 'TC-UI-55-03: the tab is checked through the command line of the started process (a release build has no test channel).'
}

Invoke-TestCase 'TC-UI-55-02' 'signed installer: sparse package and the new context menu' {
    # Out of scope until code signing is introduced (PKG-25, UI-55 acceptance criterion 2): an unsigned installer has no sparse package.
    if ($env:HEX_SIGNING_ENABLED -ne 'true') { Skip-TestCase 'code signing is off (HEX_SIGNING_ENABLED is not true): the installer provides no sparse package (UI-55 spec 2 and 3, PKG-25).' }
    if ([Environment]::OSVersion.Version.Build -lt 22000) { Skip-TestCase 'the new context menu exists only on Windows 11 (UI-55 spec 4).' }
    # 1. The sparse package (a package with an external location) is registered.
    $packages = @(Get-HexEditorPackages)
    Assert-True ($packages.Count -eq 1) "packages: $(($packages | ForEach-Object { $_.PackageFullName }) -join ', ')"
    Assert-True ($packages[0].SignatureKind -ne 'None') "the sparse package is not signed ($($packages[0].SignatureKind))"
    # 2. The new context menu of TD-SEQ-1M has one top-level "Open with HexEditor".
    $folder = Join-Path $env:RUNNER_TEMP 'menu55-signed'
    New-Item -ItemType Directory -Force $folder | Out-Null
    $file = Join-Path $folder 'seq.bin'
    [System.IO.File]::WriteAllBytes($file, [byte[]]((0..255) * 4096))
    Stop-HexEditor
    $window = Open-ExplorerSelection $file
    try {
        $items = @(Get-NewContextMenuItems 'Open with TekuTeku Hex Editor')
        if ($items.Count -eq 0) { Skip-IfNoContextMenu 'TC-UI-55-02' }
        Assert-True ($items.Count -eq 1) "$($items.Count) items named 'Open with TekuTeku Hex Editor'"
        Assert-True ($items[0].ParentType -like '*Menu') "the item is under $($items[0].ParentType), not the top level of the menu"
        Invoke-UiaElement $items[0].Element
        $started = Wait-HexEditorFor 'seq.bin'
        Assert-True ($started.ExecutablePath -ieq $exe) "the menu started $($started.ExecutablePath)"
    } finally {
        Close-ExplorerWindow $window
        Stop-HexEditor
    }
}

Invoke-TestCase 'TC-UI-56-01' '.hexproj opens HexEditor' {
    $progId = (Get-ItemProperty 'HKCU:\Software\Classes\.hexproj').'(default)'
    Assert-True ($progId -eq 'HexEditor.Project') ".hexproj is associated with '$progId'"
    Assert-True ((Get-DefaultApp '.hexproj') -ieq $exe) "the default app of .hexproj is '$(Get-DefaultApp '.hexproj')'"
    $folder = Join-Path $env:RUNNER_TEMP 'hexproj'
    New-Item -ItemType Directory -Force $folder | Out-Null
    [System.IO.File]::WriteAllBytes((Join-Path $folder 'seq.bin'), [byte[]](0..255))
    $project = Join-Path $folder 'proj.hexproj'
    Set-Content -Path $project -Value '{ "file": "seq.bin", "bookmarks": [ { "name": "proj-mark", "offset": 64, "length": 1 } ] }' -Encoding utf8
    Stop-HexEditor
    Start-Process $project
    Start-Sleep -Seconds 10
    try {
        $p = Get-CimInstance Win32_Process -Filter "Name = 'HexEditor.exe'" | Where-Object { $_.CommandLine -like '*proj.hexproj*' }
        Assert-True ($null -ne $p) 'HexEditor was not started with proj.hexproj'
    } finally { Stop-HexEditor }
    Add-TestNote 'TC-UI-56-01: opening the project (the seq.bin tab and the bookmark proj-mark) is the project file feature (UI-33); only the association is checked.'
}

Invoke-TestCase 'TC-UI-56-02' 'the default app of .iso is kept' {
    Assert-True ((Get-DefaultApp '.iso') -eq $isoDefaultBefore) "the default app of .iso changed: '$isoDefaultBefore' -> '$(Get-DefaultApp '.iso')'"
    $openWith = Get-ItemProperty 'HKCU:\Software\Classes\.iso\OpenWithProgids' -ErrorAction SilentlyContinue
    Assert-True ($null -ne $openWith -and $openWith.PSObject.Properties.Name -contains 'HexEditor.Binary') 'HexEditor.Binary is not in .iso\OpenWithProgids'
    Add-TestNote 'TC-UI-56-02: the "Open with" list is checked through OpenWithProgids (SHAssocEnumHandlers is not called from PowerShell).'
}

Invoke-TestCase 'TC-PKG-07-03' 'Apps entry and uninstall' {
    $entry = Get-ItemProperty $uninstallKey
    Assert-True ($entry.DisplayName -like 'TekuTeku Hex Editor*') "DisplayName $($entry.DisplayName)"
    Assert-True ($entry.Publisher -eq 'Hiroyura') "Publisher $($entry.Publisher)"
    Assert-True ([bool]$entry.DisplayVersion) 'no DisplayVersion'
    Assert-True ([bool]$entry.DisplayIcon) 'no DisplayIcon'
    # A settings file for TC-PKG-09-01.
    New-Item -ItemType Directory -Force $dataRoot | Out-Null
    Set-Content -Path (Join-Path $dataRoot 'settings.json') -Value '{ "$schemaVersion": 1, "ui.theme": "dark" }' -Encoding utf8
    Uninstall-HexEditor
    Assert-True (-not (Test-Path $installRoot) -or -not (Test-Path $exe)) "$installRoot remains"
    Assert-True (-not (Test-Path $uninstallKey)) 'the Uninstall key remains'
    Assert-True (-not (Test-Path $appPathsKey)) 'App Paths remains (ShellRegistration)'
    Assert-True (-not (Test-Path -LiteralPath $contextMenuKey)) 'the context menu key remains (ShellRegistration)'
    Assert-True (-not (Test-Path 'HKCU:\Software\Classes\HexEditor.Project')) 'the ProgID HexEditor.Project remains'
}

Invoke-TestCase 'TC-PKG-08-02' 'registration and PATH are removed by the uninstallation' {
    # The uninstallation (UninstallString) was run by TC-PKG-07-03 after the app had been started and closed.
    foreach ($key in $shellRegistrationKeys) { Assert-True (-not (Test-Path -LiteralPath "HKCU:\$key")) "HKCU\$key remains" }
    foreach ($ext in $openWithExtensions) {
        $values = Get-ItemProperty -LiteralPath "HKCU:\Software\Classes\$ext\OpenWithProgids" -ErrorAction SilentlyContinue
        Assert-True ($null -eq $values -or $values.PSObject.Properties.Name -notcontains 'HexEditor.Binary') "HexEditor.Binary remains in $ext\OpenWithProgids"
    }
    $after = Get-UserPathEntries
    Assert-True (($after -join ';') -eq ($userPathBefore -join ';')) "the user PATH is '$($after -join ';')', before the installation '$($userPathBefore -join ';')'"
}

Invoke-TestCase 'TC-PKG-09-01' 'data is kept by a default uninstall' {
    Assert-True (Test-Path (Join-Path $dataRoot 'settings.json')) 'settings.json was removed'
    Install-HexEditor
    Stop-HexEditor
    Assert-True ((Get-Content (Join-Path $dataRoot 'settings.json') -Raw) -match 'dark') 'the previous settings were not kept'
}

Invoke-TestCase 'TC-PKG-09-02' 'uninstall.removeUserData' {
    Set-Content -Path (Join-Path $dataRoot 'settings.json') -Value '{ "$schemaVersion": 1, "uninstall.removeUserData": true }' -Encoding utf8
    Uninstall-HexEditor
    Assert-True (-not (Test-Path $dataRoot)) "$dataRoot remains"
}

Invoke-TestCase 'TC-PKG-08-04' 'no writes to HKLM' {
    Assert-True ($null -ne $procmon) "Process Monitor did not start: $procmonError"
    # Setup.exe (HexEditor-<ver>-<arch>-Setup.exe), Update.exe and HexEditor.exe (child processes have these names too).
    $recorded = Stop-ProcessMonitor $procmon $backing '(?i)^(HexEditor.*Setup\.exe|Setup\.exe|Update\.exe|HexEditor\.exe)$'
    # The start probe saw not even its own reg.exe reads and the recording has no registry event of any process:
    # Process Monitor does not work on this runner. That is not a result about HexEditor.
    if ($recorded.Total -eq 0 -and -not $script:ProcmonRecording) {
        Skip-TestCase 'Process Monitor recorded no event on this runner (not even the reg.exe reads of its start probe).'
    }
    Assert-True ($recorded.Processes.Count -gt 0) 'no registry events of the installer processes were recorded'
    # Values that Windows itself keeps (see Test-WindowsManagedRegistryPath) are not writes of HexEditor.
    $writes = @($recorded.Writes | Where-Object { $_.Path -like 'HKLM\*' -and -not (Test-WindowsManagedRegistryPath $_.Path) })
    $windows = @($recorded.Writes | Where-Object { $_.Path -like 'HKLM\*' -and (Test-WindowsManagedRegistryPath $_.Path) })
    if ($windows.Count -gt 0) {
        Add-TestNote ("TC-PKG-08-04: not counted, kept by Windows: " + (($windows | ForEach-Object { $_.Path -replace '\\UserSettings\\.*$', '\UserSettings\...' } | Sort-Object -Unique) -join '; '))
    }
    Assert-True ($writes.Count -eq 0) ("writes to HKLM: " + (($writes | Select-Object -First 20 | ForEach-Object { "$($_.Process) $($_.Operation) $($_.Path) $($_.Result)" }) -join '; '))
    Add-TestNote 'TC-PKG-08-04: the update step is not run (the updater, PKG-18, is phase 1).'
}

Complete-TestRun 'Installer tests'
