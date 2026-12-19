<#
.SYNOPSIS
  Distribution tests of the portable version that start the app (CI runners only).

.DESCRIPTION
  Extracts the portable zip into fresh folders and starts HexEditor.exe (without --test-profile).
    TC-PKG-05-02  runs self-contained: the runtime and Windows App SDK load from the extracted folder
    TC-PKG-05-03  the data folder is <exe>\Data and nothing is created in %LocalAppData% / %AppData%
    TC-PKG-05-04  DataDirectory=..\HexData in portable.marker moves the data folder
    TC-PKG-05-05  two copies in two folders run as two independent processes
    TC-PKG-06-04  %TEMP%\HexEditor-<hash>\ is gone after a normal exit
  The parts that need the settings screen (changing the theme and reading settings.json) are checked
  when the settings UI exists (UI-23); until then the data folder and the absence of other folders are checked.

  With -TestZip (a test build of the portable zip: build/publish.ps1 -TestHooks) and -TestDataDir, the cases that
  edit and save are driven through the test channel (AppDriver.ps1):
    TC-PKG-06-01  start, edit, save and exit add no HexEditor values under HKCU\Software (Process Monitor on CI;
                  the before/after export of HKCU\Software everywhere)
    TC-PKG-06-02  start from a read-only volume (a VHDX attached read-only), InfoBar, edit, save elsewhere (CI only:
                  attaching a VHDX needs administrator rights)
    TC-PKG-13-03  after a forced termination, "Discard" removes the recovery data in Data\recovery
    TC-UI-54-02   nothing is written to the registry until "Register" (the test command shell/register, the same call as
                  the Explorer integration settings) and then the context menu key exists
    TC-UI-54-03   after moving the folder, the app-wide notice offers "Update" and the menu then points to the new exe
    TC-UI-56-03   unregistering removes every key and value that registering added
    TC-PKG-09-03  "Unregister from this PC" (the test command shell/unregisterPc, the same call as the settings
                  screen) shows "Delete the HexEditor folder to complete the uninstall" and leaves no HexEditor
                  values in HKCU\Software and no %TEMP%\HexEditor-<hash>\
    TC-AUTO-36-08 hexed --unregister (the command line, AUTO-36) removes the registrations of the portable version and
                  leaves no HexEditor key in HKCU\Software; the exit code is 0 and the output lists the removed items
    TC-UI-55-03   unsigned: the classic menu "Open with HexEditor" (Shell API) opens the file; no sparse package
    TC-UI-43-05   switching the display language and restarting does not crash (23 languages and "system")
    TC-PKG-31-01  the start page offers to import the installer settings; importing gives the dark theme and the
                  custom key binding; the installer data folder is not changed

  This starts windows, so do not run it on a desktop that someone is using.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Zip,
    [string]$WorkDir = (Join-Path $env:RUNNER_TEMP 'portable-tests'),
    [string]$TestZip,
    [string]$TestDataDir
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/TestCase.ps1"
. "$PSScriptRoot/AppDriver.ps1"
. "$PSScriptRoot/ProcessMonitor.ps1"
. "$PSScriptRoot/Explorer.ps1"
if (-not $env:RUNNER_TEMP -and -not $PSBoundParameters.ContainsKey('WorkDir')) { throw 'Set -WorkDir (this script is meant for CI runners).' }

function Expand-Portable([string]$Target) {
    if (Test-Path $Target) { Remove-Item $Target -Recurse -Force }
    New-Item -ItemType Directory -Force $Target | Out-Null
    Expand-Archive -Path $Zip -DestinationPath $Target
    Join-Path $Target 'HexEditor'
}

function Get-HexEditorFolders {
    @((Get-ChildItem $env:LOCALAPPDATA -Directory -Filter '*HexEditor*' -ErrorAction SilentlyContinue).FullName) +
    @((Get-ChildItem $env:APPDATA -Directory -Filter '*HexEditor*' -ErrorAction SilentlyContinue).FullName) | Where-Object { $_ }
}

function Stop-Gracefully([System.Diagnostics.Process]$Process) {
    if ($Process.HasExited) { return }
    [void]$Process.CloseMainWindow()
    if (-not $Process.WaitForExit(15000)) {
        Stop-Process -Id $Process.Id -Force
        throw "HexEditor did not exit after closing its window (pid $($Process.Id))."
    }
}

Invoke-TestCase 'TC-PKG-05-02' 'self-contained start' {
    $app = Expand-Portable (Join-Path $WorkDir 'a')
    $env:DOTNET_ROOT = $null
    $p = Start-Process (Join-Path $app 'HexEditor.exe') -PassThru
    try {
        Assert-True (Wait-MainWindow $p) 'no main window'
        $modules = $p.Modules | ForEach-Object { $_.FileName }
        foreach ($name in 'coreclr.dll', 'Microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll') {
            $m = $modules | Where-Object { (Split-Path $_ -Leaf) -ieq $name } | Select-Object -First 1
            Assert-True ($null -ne $m) "$name is not loaded"
            Assert-True ($m.StartsWith($app, [System.StringComparison]::OrdinalIgnoreCase)) "$name was loaded from $m"
        }
    } finally { Stop-Gracefully $p }
}

Invoke-TestCase 'TC-PKG-05-03' 'data folder next to the exe' {
    $before = Get-HexEditorFolders
    $app = Expand-Portable (Join-Path $WorkDir 'b')
    $p = Start-Process (Join-Path $app 'HexEditor.exe') -PassThru
    try { Assert-True (Wait-MainWindow $p) 'no main window' } finally { Stop-Gracefully $p }
    Assert-True (Test-Path (Join-Path $app 'Data')) 'Data folder was not created'
    $new = Get-HexEditorFolders | Where-Object { $before -notcontains $_ }
    Assert-True (-not $new) "new folders: $($new -join ', ')"
}

Invoke-TestCase 'TC-PKG-05-04' 'DataDirectory in portable.marker' {
    $app = Expand-Portable (Join-Path $WorkDir 'c')
    Set-Content -Path (Join-Path $app 'portable.marker') -Value 'DataDirectory=..\HexData' -Encoding ascii
    $p = Start-Process (Join-Path $app 'HexEditor.exe') -PassThru
    try { Assert-True (Wait-MainWindow $p) 'no main window' } finally { Stop-Gracefully $p }
    Assert-True (Test-Path (Join-Path $WorkDir 'c/HexData')) 'HexData was not created'
    Assert-True (-not (Test-Path (Join-Path $app 'Data'))) 'Data was created next to the exe'
}

Invoke-TestCase 'TC-PKG-05-05' 'two portable copies run independently' {
    $a = Expand-Portable (Join-Path $WorkDir 'pa')
    $b = Expand-Portable (Join-Path $WorkDir 'pb')
    $pa = Start-Process (Join-Path $a 'HexEditor.exe') -PassThru
    try {
        Assert-True (Wait-MainWindow $pa) 'first copy: no main window'
        $pb = Start-Process (Join-Path $b 'HexEditor.exe') -PassThru
        try {
            Assert-True (Wait-MainWindow $pb) 'second copy did not start its own window (redirected?)'
            Assert-True (-not $pa.HasExited -and -not $pb.HasExited) 'one of the processes exited'
        } finally { Stop-Gracefully $pb }
    } finally { Stop-Gracefully $pa }
}

Invoke-TestCase 'TC-PKG-06-04' 'temp folder is removed after a normal exit' {
    $app = Expand-Portable (Join-Path $WorkDir 'd')
    $temp = Join-Path ([System.IO.Path]::GetTempPath()) ("HexEditor-" + (Get-FolderHash $app))
    $p = Start-Process (Join-Path $app 'HexEditor.exe') -PassThru
    try {
        Assert-True (Wait-MainWindow $p) 'no main window'
        # Simulate a spilled add buffer in the temp folder that the app must clean up.
        New-Item -ItemType Directory -Force $temp | Out-Null
        Set-Content -Path (Join-Path $temp 'spill.tmp') -Value 'x'
    } finally { Stop-Gracefully $p }
    Assert-True (-not (Test-Path $temp)) "$temp remains"
}

Invoke-TestCase 'TC-UI-15-01' 'a second start is redirected to the existing instance' {
    $app = Expand-Portable (Join-Path $WorkDir 'e')
    $file = Join-Path $WorkDir 'e/bytes.bin'
    [System.IO.File]::WriteAllBytes($file, [byte[]](0..255))
    $first = Start-Process (Join-Path $app 'HexEditor.exe') -PassThru
    try {
        Assert-True (Wait-MainWindow $first) 'no main window'
        $second = Start-Process (Join-Path $app 'HexEditor.exe') -ArgumentList "`"$file`"" -PassThru
        Assert-True ($second.WaitForExit(10000)) 'the second process did not exit'
        Assert-True ($second.ExitCode -eq 0) "the second process exited with $($second.ExitCode)"
        $count = @(Get-Process HexEditor -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app*" }).Count
        Assert-True ($count -eq 1) "$count HexEditor processes"
        # The tab check (TD-BYTES-256 is active) needs UI automation (UI tests).
    } finally { Stop-Gracefully $first }
}

Invoke-TestCase 'TC-UI-15-05' 'an unresponsive instance: the second start runs on its own after 5 s' {
    Add-Type -Namespace HexTests -Name Native -MemberDefinition @'
[DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr handle);
[DllImport("ntdll.dll")] public static extern int NtResumeProcess(IntPtr handle);
'@
    $app = Expand-Portable (Join-Path $WorkDir 'f')
    $first = Start-Process (Join-Path $app 'HexEditor.exe') -PassThru
    try {
        Assert-True (Wait-MainWindow $first) 'no main window'
        [void][HexTests.Native]::NtSuspendProcess($first.Handle)
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $second = Start-Process (Join-Path $app 'HexEditor.exe') -PassThru
        try {
            Assert-True (Wait-MainWindow $second 15) 'the second process did not show a window'
            $seconds = $sw.Elapsed.TotalSeconds
            Assert-True ($seconds -ge 4.5 -and $seconds -le 8) "the window appeared after $seconds s (expected 5-7 s)"
            # The InfoBar text (Startup_RedirectTimedOut) needs UI automation (UI tests).
        } finally {
            [void][HexTests.Native]::NtResumeProcess($first.Handle)
            Stop-Gracefully $second
        }
    } finally {
        [void][HexTests.Native]::NtResumeProcess($first.Handle)
        Stop-Gracefully $first
    }
}

# ---- Cases that need a test build (-TestZip) ----

function Expand-TestBuild([string]$Target) {
    if (Test-Path $Target) { Remove-Item $Target -Recurse -Force }
    New-Item -ItemType Directory -Force $Target | Out-Null
    Expand-Archive -Path $TestZip -DestinationPath $Target
    Join-Path $Target 'HexEditor'
}

# Opens a file in a new instance of the test build and waits for its hex view.
function Start-WithFile([string]$Exe, [string]$File, [hashtable]$Hooks = @{}) {
    $app = Start-TestApp -Exe $Exe -Arguments @($File) -Hooks $Hooks
    try {
        Wait-Until { $s = Get-TestState $app; $null -ne $s.document -and $s.hexViews -gt 0 } 30 "the tab of $File"
    } catch { Stop-TestAppForcibly $app; throw }
    $app
}

# Registry keys that Windows itself writes for any app (PKG-06 spec 3): Explorer's history of dialogs, recent
# documents and app usage, the shell's caches, compatibility data, input and graphics settings.
$script:WindowsRecordedKeys = @(
    '\Software\Microsoft\Windows\CurrentVersion\Explorer\',
    '\Software\Microsoft\Windows\CurrentVersion\Search\',
    '\Software\Microsoft\Windows\CurrentVersion\UFH\',
    '\Software\Microsoft\Windows\Shell\',
    '\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\',
    '\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\',
    '\Software\Microsoft\Direct3D\',
    '\Software\Microsoft\DirectX\',
    '\Software\Microsoft\CTF\',
    '\Software\Microsoft\Input\',
    '\Software\Microsoft\InputPersonalization\'
)

function Test-WindowsRecorded([string]$Key) {
    foreach ($k in $script:WindowsRecordedKeys) { if ($Key.IndexOf($k, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true } }
    $false
}

# HKCU\Software exported with reg.exe (read only) as a set of "<key>|<line>".
function Export-UserSoftware([string]$File) {
    & reg.exe export 'HKCU\Software' $File /y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'reg export failed' }
    $set = New-Object 'System.Collections.Generic.HashSet[string]'
    $key = ''
    foreach ($line in [System.IO.File]::ReadLines($File)) {
        if ($line.StartsWith('[')) { $key = $line.Trim('[', ']') } elseif ($line) { [void]$set.Add("$key|$line") }
    }
    , $set
}

if ($TestZip) {
    if (-not $TestDataDir) { throw '-TestZip needs -TestDataDir (tools/TestDataGen output with TD-SEQ-1M).' }

    Invoke-TestCase 'TC-PKG-06-01' 'no HexEditor values in HKCU\Software' {
        $app = Expand-TestBuild (Join-Path $WorkDir 'reg')
        $file = Copy-TestData $TestDataDir 'TD-SEQ-1M' (Join-Path $WorkDir 'reg\seq.bin')
        $before = Export-UserSoftware (Join-Path $WorkDir 'reg\before.reg')
        $procmon = $null
        $backing = Join-Path $WorkDir 'reg\events.pml'
        if ($env:GITHUB_ACTIONS) {
            $procmon = Get-ProcessMonitor (Join-Path $WorkDir 'procmon')
        } else {
            Add-TestNote 'TC-PKG-06-01: Process Monitor runs only on CI runners; here only the export of HKCU\Software before and after was compared.'
        }
        $recorded = $null
        # A capture that saw no event of HexEditor.exe at all did not work (the driver started late, or the log was cut):
        # run the whole scenario again, up to 3 times. A capture that saw HexEditor.exe is judged as it is.
        $attempts = if ($procmon) { 3 } else { 1 }
        for ($attempt = 1; $attempt -le $attempts; $attempt++) {
            if ($procmon) {
                if (Test-Path $backing) { Remove-Item $backing -Force }
                Start-ProcessMonitor $procmon $backing
            }
            [void](Copy-TestData $TestDataDir 'TD-SEQ-1M' $file)
            try {
                $a = Start-WithFile (Join-Path $app 'HexEditor.exe') $file
                try {
                    Edit-Bytes $a 0 'FF'
                    $r = Send-TestCommand $a 'key' @{ key = 'S'; ctrl = $true }
                    Assert-True ($r.handledBy -eq 'menu:Command_Save') "Ctrl+S was handled by $($r.handledBy)"
                    [void](Send-TestCommand $a 'idle')
                    Wait-Until { -not (Get-TestState $a).document.modified } 30 'the save'
                } finally { Stop-TestApp $a }
            } finally {
                if ($procmon) { $recorded = Stop-ProcessMonitor $procmon $backing '(?i)^HexEditor\.exe$' }
            }
            if (-not $procmon -or $recorded.Processes.Count -gt 0) { break }
            Write-Host "TC-PKG-06-01: attempt $attempt recorded no registry events of HexEditor.exe; trying again."
        }
        Assert-True ([System.IO.File]::ReadAllBytes($file)[0] -eq 0xFF) 'the file was not saved'

        if ($procmon -and $recorded.Total -eq 0) {
            # Not a single registry event of any process: the driver did not record on this runner (it happens now and
            # then on hosted runners). That says nothing about HexEditor; the export comparison below still runs.
            Add-TestNote 'TC-PKG-06-01: Process Monitor recorded no registry events of any process on this runner; only the export of HKCU\Software before and after was compared.'
            $procmon = $null
        }
        if ($procmon) {
            Assert-True ($recorded.Processes.Count -gt 0) 'Process Monitor recorded no registry events of HexEditor.exe'
            $writes = @($recorded.Writes |
                    Where-Object { $_.Path -like 'HKCU\Software\*' -and -not (Test-WindowsRecorded ('\' + $_.Path.Substring(5) + '\')) })
            Write-Host "Registry writes of HexEditor.exe under HKCU\Software (not by Windows): $($writes.Count)"
            Assert-True ($writes.Count -eq 0) ("HexEditor wrote to HKCU\Software: " + (($writes | Select-Object -First 20 | ForEach-Object { "$($_.Operation) $($_.Path)" }) -join '; '))
        }
        $after = Export-UserSoftware (Join-Path $WorkDir 'reg\after.reg')
        $added = @($after | Where-Object { -not $before.Contains($_) -and $_ -match 'hexeditor' } |
                Where-Object { -not (Test-WindowsRecorded ('\' + ($_ -split '\|', 2)[0].Substring('HKEY_CURRENT_USER\'.Length) + '\')) })
        Assert-True ($added.Count -eq 0) ("new values with HexEditor in HKCU\Software: " + (($added | Select-Object -First 20) -join '; '))
    }

    Invoke-TestCase 'TC-PKG-06-02' 'start from read-only media' {
        if (-not $env:GITHUB_ACTIONS) { Skip-TestCase 'attaching a VHDX needs administrator rights; CI runners only.' }
        $vhd = Join-Path $WorkDir 'readonly.vhdx'
        if (Test-Path $vhd) { Remove-Item $vhd -Force }
        $diskpartScript = Join-Path $WorkDir 'diskpart.txt'
        # The portable version is about 300 MB unpacked (self-contained .NET and Windows App SDK); the expandable image
        # only takes the space that is written.
        Set-Content -Path $diskpartScript -Value "create vdisk file=`"$vhd`" maximum=1024 type=expandable" -Encoding ascii
        & diskpart.exe /s $diskpartScript | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'diskpart could not create the VHDX' }
        # Write the portable version and TD-SEQ-1M (E:\HexEditor, E:\data\seq.bin of the test case) on it.
        $disk = Mount-DiskImage -ImagePath $vhd -PassThru | Get-Disk
        $volume = $disk | Initialize-Disk -PartitionStyle MBR -PassThru | New-Partition -AssignDriveLetter -UseMaximumSize |
            Format-Volume -FileSystem NTFS -NewFileSystemLabel 'HEXRO' -Confirm:$false
        $root = "$($volume.DriveLetter):\"
        $app = Expand-TestBuild (Join-Path $WorkDir 'ro-source')
        Copy-Item $app (Join-Path $root 'HexEditor') -Recurse
        [void](Copy-TestData $TestDataDir 'TD-SEQ-1M' (Join-Path $root 'data\seq.bin'))
        Dismount-DiskImage -ImagePath $vhd | Out-Null
        $letter = (Mount-DiskImage -ImagePath $vhd -Access ReadOnly -PassThru | Get-Disk | Get-Partition | Where-Object DriveLetter | Select-Object -First 1).DriveLetter
        try {
            $root = "${letter}:\"
            $out = Join-Path $WorkDir 'out\seq-edited.bin'
            New-Item -ItemType Directory -Force (Split-Path -Parent $out) | Out-Null
            if (Test-Path $out) { Remove-Item $out -Force }
            # 1. Start from the read-only volume.
            # The Save dialog is answered by the test build (savePicker): on the runner the system dialog saved under its default
            # name instead of the typed one.
            $a = Start-WithFile (Join-Path $root 'HexEditor\HexEditor.exe') (Join-Path $root 'data\seq.bin') @{ savePicker = $out }
            try {
                # 2. The app-wide InfoBar: settings are not saved.
                Wait-Until { @((Get-TestState $a).notifications | Where-Object { $_.message -match "Settings won't be saved" }).Count -gt 0 } 15 'the InfoBar about the data folder'
                Add-TestNote 'TC-PKG-06-02: the "Export settings" button is not checked (settings export, UI-25, is phase 1).'
                # 3. The file on read-only media opens read-only (ENG-14 spec 1). 4. Save As C:\out\seq-edited.bin.
                Assert-True ((Get-TestState $a).document.readOnly) 'the file on read-only media did not open read-only'
                [void](Send-TestCommand $a 'invoke' @{ id = 'Command_SaveAs' })
                try { Wait-Until { (Test-Path $out) -and ((Get-Item $out).Length -eq (Get-Item (Join-Path $root 'data\seq.bin')).Length) } 30 'the save as' }
                catch {
                    # What the app said (an InfoBar or a dialog about the save) and the end of its log.
                    $state = Get-TestState $a
                    Write-Host "File exists: $(Test-Path $out); document: $($state.document | ConvertTo-Json -Compress -Depth 3)"
                    Write-Host "Notifications: $(@($state.notifications | ForEach-Object { $_.message }) -join ' | ')"
                    Write-Host "Log: $((Get-AppLog $a | Select-Object -Last 20) -join "`n")"
                    throw
                }
            } finally { Stop-TestApp $a }
            # 5. The saved copy has the same content as the file on the read-only media.
            $source = [System.IO.File]::ReadAllBytes((Join-Path $root 'data\seq.bin'))
            $saved = [System.IO.File]::ReadAllBytes($out)
            Assert-True ([System.Linq.Enumerable]::SequenceEqual($source, $saved)) 'the saved copy differs from the file on the read-only media'
        } finally {
            Get-Process HexEditor -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "${letter}:\*" } | Stop-Process -Force
            Dismount-DiskImage -ImagePath $vhd | Out-Null
            Remove-Item $vhd -Force -ErrorAction SilentlyContinue
        }
    }

    Invoke-TestCase 'TC-PKG-13-03' '"Discard" after a forced termination removes the recovery data' {
        $app = Expand-TestBuild (Join-Path $WorkDir 'recovery')
        $exe = Join-Path $app 'HexEditor.exe'
        $recovery = Join-Path $app 'Data\recovery'
        $file = Copy-TestData $TestDataDir 'TD-SEQ-1M' (Join-Path $WorkDir 'recovery\seq.bin')
        # The recovery interval is 2 s instead of 1 minute (the same timer; only the wait is shorter).
        $hooks = @{ recoveryIntervalSeconds = 2 }
        $a = Start-WithFile $exe $file $hooks
        try {
            Edit-Bytes $a 0 'FF'
            Wait-Until { @(Get-ChildItem $recovery -Recurse -Filter 'state.json' -ErrorAction SilentlyContinue).Count -gt 0 } 30 'the recovery data'
        } finally {
            # 1. Forced termination.
            Stop-TestAppForcibly $a
        }
        # 2. The recovery data is there.
        $states = @(Get-ChildItem $recovery -Recurse -Filter 'state.json')
        Assert-True ($states.Count -eq 1) "$($states.Count) recovery entries after the forced termination"
        $entry = $states[0].Directory.FullName
        # 3. Start again and choose "Discard".
        $b = Start-TestApp -Exe $exe -Hooks $hooks
        try {
            Wait-Until { (Send-TestCommand $b 'element' @{ id = 'Recovery_Discard' }).found } 20 'the recovery dialog'
            [void](Send-TestCommand $b 'invoke' @{ id = 'Recovery_Discard' })
            # 4. The recovery data is gone.
            Wait-Until { -not (Test-Path (Join-Path $entry 'state.json')) } 15 'the recovery data to be removed'
        } finally { Stop-TestApp $b }
        Assert-True (@(Get-ChildItem $recovery -Recurse -Filter 'state.json' -ErrorAction SilentlyContinue).Count -eq 0) 'recovery data remains'
    }

    # ---- Explorer integration (UI-54, UI-56). These write the real HKCU of the runner and remove it again. ----

    $menuKey = 'HKCU:\Software\Classes\*\shell\HexEditor'

    Invoke-TestCase 'TC-UI-54-02' 'no registry writes until Register' {
        $app = Expand-TestBuild (Join-Path $WorkDir 'shell-a')
        $file = Copy-TestData $TestDataDir 'TD-SEQ-1M' (Join-Path $WorkDir 'shell-a\seq.bin')
        $before = Export-UserSoftware (Join-Path $WorkDir 'shell-a\before.reg')
        $a = Start-WithFile (Join-Path $app 'HexEditor.exe') $file
        try {
            [void](Send-TestCommand $a 'invoke' @{ id = 'Command_StatusBar' })
        } finally { Stop-TestApp $a }
        $after = Export-UserSoftware (Join-Path $WorkDir 'shell-a\after.reg')
        $added = @($after | Where-Object { -not $before.Contains($_) -and $_ -match 'hexeditor' } |
                Where-Object { -not (Test-WindowsRecorded ('\' + ($_ -split '\|', 2)[0].Substring('HKEY_CURRENT_USER\'.Length) + '\')) })
        Assert-True ($added.Count -eq 0) ("values with HexEditor before registering: " + (($added | Select-Object -First 20) -join '; '))
        $b = Start-TestApp -Exe (Join-Path $app 'HexEditor.exe')
        try {
            $state = Send-TestCommand $b 'shell' @{ action = 'register' }
            Assert-True ($state.supported) 'the portable version cannot register'
            Assert-True (@($state.failures).Count -eq 0) "register failed: $($state.failures -join ', ')"
        } finally { Stop-TestApp $b }
        Assert-True (Test-Path -LiteralPath $menuKey) "$menuKey does not exist after registering"
        $c = Start-TestApp -Exe (Join-Path $app 'HexEditor.exe')
        try { [void](Send-TestCommand $c 'shell' @{ action = 'unregister' }) } finally { Stop-TestApp $c }
        Add-TestNote 'TC-UI-54-02: the Register button of the settings screen (Explorer integration, one row per item) calls the same ShellIntegration.Register as the test command shell/register, which is used here (no clicks on the real desktop).'
    }

    Invoke-TestCase 'TC-UI-54-03' 'moved portable folder: update the registration' {
        $first = Expand-TestBuild (Join-Path $WorkDir 'p1')
        $a = Start-TestApp -Exe (Join-Path $first 'HexEditor.exe')
        try { [void](Send-TestCommand $a 'shell' @{ action = 'register' }) } finally { Stop-TestApp $a }
        $moved = Join-Path $WorkDir 'p2'
        if (Test-Path $moved) { Remove-Item $moved -Recurse -Force }
        Move-Item (Join-Path $WorkDir 'p1') $moved
        $exe = Join-Path $moved 'HexEditor\HexEditor.exe'
        $b = Start-TestApp -Exe $exe
        try {
            Wait-Until { @((Get-TestState $b).notifications | Where-Object { $_.message -match 'old location' }).Count -gt 0 } 20 'the notice about the old registration'
            $notice = @((Get-TestState $b).notifications | Where-Object { $_.message -match 'old location' })[0]
            Assert-True (@($notice.actions) -contains 'Update' -and @($notice.actions) -contains 'Unregister') "buttons: $($notice.actions -join ', ')"
            [void](Send-TestCommand $b 'noticeAction' @{ label = 'Update' })
            Wait-Until { (Get-ItemProperty -LiteralPath "$menuKey\command").'(default)' -eq ('"' + $exe + '" "%1"') } 10 'the command to point to the new exe'
        } finally {
            try { [void](Send-TestCommand $b 'shell' @{ action = 'unregister' }) } catch { }
            Stop-TestApp $b
        }
    }

    Invoke-TestCase 'TC-UI-56-03' 'unregister removes everything that register added' {
        $app = Expand-TestBuild (Join-Path $WorkDir 'shell-c')
        $before = Export-UserSoftware (Join-Path $WorkDir 'shell-c\before.reg')
        $a = Start-TestApp -Exe (Join-Path $app 'HexEditor.exe')
        try {
            $registered = Send-TestCommand $a 'shell' @{ action = 'register' }
            Assert-True ($registered.contextMenu -and $registered.fileAssociations) 'not registered'
            foreach ($progId in 'HexEditor.Project', 'HexEditor.Workspace', 'HexEditor.Binary') {
                Assert-True (Test-Path "HKCU:\Software\Classes\$progId") "$progId was not registered"
            }
            [void](Send-TestCommand $a 'shell' @{ action = 'unregister' })
        } finally { Stop-TestApp $a }
        $after = Export-UserSoftware (Join-Path $WorkDir 'shell-c\after.reg')
        $diff = @($after | Where-Object { -not $before.Contains($_) -and $_ -match 'hexeditor' })
        Assert-True ($diff.Count -eq 0) ("left in the registry: " + (($diff | Select-Object -First 20) -join '; '))
        foreach ($key in $menuKey, 'HKCU:\Software\Classes\HexEditor.Project', 'HKCU:\Software\Classes\HexEditor.Binary', 'HKCU:\Software\Classes\.hexproj') {
            Assert-True (-not (Test-Path -LiteralPath $key)) "$key remains"
        }
    }

    Invoke-TestCase 'TC-PKG-09-03' '"Unregister from this PC" removes everything' {
        $app = Expand-TestBuild (Join-Path $WorkDir 'unregister-pc')
        $exe = Join-Path $app 'HexEditor.exe'
        $temp = Join-Path ([System.IO.Path]::GetTempPath()) ("HexEditor-" + (Get-FolderHash $app))
        # Toast notifications on (the portable default is off, PKG-06).
        New-Item -ItemType Directory -Force (Join-Path $app 'Data') | Out-Null
        Set-Content -Path (Join-Path $app 'Data\settings.json') -Value '{ "$schemaVersion": 1, "notifications.toast": true }' -Encoding ascii
        $before = Export-UserSoftware (Join-Path $WorkDir 'unregister-pc\before.reg')
        $a = Start-TestApp -Exe $exe
        try {
            $registered = Send-TestCommand $a 'shell' @{ action = 'register' }
            Assert-True ($registered.contextMenu -and $registered.fileAssociations) 'not registered'
            # 1. Tools > Settings > Advanced > "Unregister from this PC". 2. The message.
            $result = Send-TestCommand $a 'shell' @{ action = 'unregisterPc' }
            Write-Host "Message: $($result.message)"
            Assert-True (@($result.failures).Count -eq 0) "failed items: $($result.failures -join ', ')"
            Assert-True ($result.message -match 'Delete the HexEditor folder to complete the uninstall') "message: $($result.message)"
        } finally { Stop-TestApp $a }
        # 3. No HexEditor keys or values (including the notification registration) compared with the snapshot.
        $after = Export-UserSoftware (Join-Path $WorkDir 'unregister-pc\after.reg')
        $added = @($after | Where-Object { -not $before.Contains($_) -and $_ -match 'hexeditor' } |
                Where-Object { -not (Test-WindowsRecorded ('\' + ($_ -split '\|', 2)[0].Substring('HKEY_CURRENT_USER\'.Length) + '\')) })
        Assert-True ($added.Count -eq 0) ("left in the registry: " + (($added | Select-Object -First 20) -join '; '))
        Assert-True (-not (Test-Path -LiteralPath $menuKey)) "$menuKey remains"
        # 4. The temp folder of this copy.
        Assert-True (-not (Test-Path $temp)) "$temp remains"
        Add-TestNote 'TC-PKG-09-03: the button of the settings screen (Advanced) is pressed through the test command shell/unregisterPc (the same call). A test build does not register toast notifications (it only logs them), so their removal is checked by the registry diff only.'
    }

    Invoke-TestCase 'TC-AUTO-36-08' 'hexed --unregister leaves no HexEditor registry keys' {
        $app = Expand-TestBuild (Join-Path $WorkDir 'hexed-unregister')
        $exe = Join-Path $app 'HexEditor.exe'
        $hexed = Join-Path $app 'hexed.exe'
        Assert-True (Test-Path $hexed) "no hexed.exe in the portable folder ($app)"
        $temp = Join-Path ([System.IO.Path]::GetTempPath()) ("HexEditor-" + (Get-FolderHash $app))
        $before = Export-UserSoftware (Join-Path $WorkDir 'hexed-unregister\before.reg')
        # Register the Explorer integration (context menu and file associations) through the settings call, then quit.
        $a = Start-TestApp -Exe $exe
        try {
            $registered = Send-TestCommand $a 'shell' @{ action = 'register' }
            Assert-True ($registered.contextMenu -and $registered.fileAssociations) 'not registered'
        } finally { Stop-TestApp $a }

        # 1. The app is closed. 2. hexed --unregister: exit code and the list of removed items on standard output.
        $info = New-Object System.Diagnostics.ProcessStartInfo $hexed
        $info.Arguments = '--unregister --lang en'
        $info.UseShellExecute = $false
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $info.CreateNoWindow = $true
        $process = [System.Diagnostics.Process]::Start($info)
        $stdout = $process.StandardOutput.ReadToEnd()
        $stderr = $process.StandardError.ReadToEnd()
        $process.WaitForExit()
        Write-Host "hexed --unregister: exit $($process.ExitCode)`n$stdout$stderr"
        Assert-True ($process.ExitCode -eq 0) "exit code $($process.ExitCode): $stdout $stderr"
        Assert-True ($stdout -match 'Removed: Explorer context menu') "the output does not list the context menu: $stdout"

        # 3. No HexEditor keys or values are left compared with the snapshot taken before registering.
        $after = Export-UserSoftware (Join-Path $WorkDir 'hexed-unregister\after.reg')
        $added = @($after | Where-Object { -not $before.Contains($_) -and $_ -match 'hexeditor' } |
                Where-Object { -not (Test-WindowsRecorded ('\' + ($_ -split '\|', 2)[0].Substring('HKEY_CURRENT_USER\'.Length) + '\')) })
        Assert-True ($added.Count -eq 0) ("left in the registry: " + (($added | Select-Object -First 20) -join '; '))
        Assert-True (-not (Test-Path -LiteralPath $menuKey)) "$menuKey remains"
        # 4. The temp folder of this copy.
        Assert-True (-not (Test-Path $temp)) "$temp remains"
        Add-TestNote 'TC-AUTO-36-08: the sparse package registration is not made by a test build (no certificate), so it is not checked here (TC-UI-55-03 covers the unsigned case).'
    }

    Invoke-TestCase 'TC-UI-55-03' 'unsigned portable: classic menu, no sparse package' {
        $app = Expand-TestBuild (Join-Path $WorkDir 'shell-55')
        $exe = Join-Path $app 'HexEditor.exe'
        $file = Copy-TestData $TestDataDir 'TD-SEQ-1M' (Join-Path $WorkDir 'shell-55\seq55.bin')
        $a = Start-TestApp -Exe $exe
        try { [void](Send-TestCommand $a 'shell' @{ action = 'register' }) } finally { Stop-TestApp $a }
        try {
            # 1. The classic menu item through the Shell API, and run it.
            $verb = Get-HexEditorVerb $file
            Assert-True ($null -ne $verb) 'no "Open with HexEditor" in the classic context menu'
            Enable-NoActivate
            $verb.DoIt()
            # 2. HexEditor of this folder starts with the file.
            Wait-Until { @(Get-HexEditorFor 'seq55.bin').Count -gt 0 } 30 'HexEditor started for seq55.bin'
            $started = @(Get-HexEditorFor 'seq55.bin')[0]
            Assert-True ($started.ExecutablePath -ieq $exe) "the menu started $($started.ExecutablePath)"
            Stop-Process -Id $started.ProcessId -Force
            # 3. No sparse package (UI-55 spec 2 and 3: not provided while code signing is off).
            $packages = Get-HexEditorPackages
            Assert-True ($packages.Count -eq 0) "packages: $(($packages | ForEach-Object { $_.PackageFullName }) -join ', ')"
        } finally {
            $b = Start-TestApp -Exe $exe
            try { [void](Send-TestCommand $b 'shell' @{ action = 'unregister' }) } finally { Stop-TestApp $b }
        }
        Add-TestNote 'TC-UI-55-03: the tab is checked through the command line of the started process (the menu starts the app without the test channel).'
    }

    Invoke-TestCase 'TC-UI-43-05' 'display language switch and restart (portable)' {
        $app = Expand-TestBuild (Join-Path $WorkDir 'lang')
        $exe = Join-Path $app 'HexEditor.exe'
        $crash = Join-Path $app 'Data\crash'
        foreach ($language in @('en', 'zh-Hans', 'zh-Hant', 'ja', 'ko', 'id', 'vi', 'th', 'de', 'fr', 'es', 'pt', 'it', 'ru', 'uk', 'pl', 'cs', 'hu', 'ro', 'el', 'ar', 'tr', 'fa', 'system')) {
            $a = Start-TestApp -Exe $exe -Arguments @('--ui-lang', (Get-OtherUiLanguage $language))
            $oldPid = $a.Id
            Invoke-LanguageRestart $a $language
            Close-TestChannel $a
            Assert-True ($a.Process.WaitForExit(30000)) "the app did not restart ($language)"
            # Wait-Until runs the block in a child scope, so the process is looked up again afterwards.
            $find = { Get-Process HexEditor -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $oldPid -and $_.Path -ieq $exe } | Select-Object -First 1 }
            Wait-Until { $null -ne (& $find) } 30 "the restarted app ($language)"
            $new = & $find
            Assert-True (Wait-MainWindow $new 30) "no window after restarting in $language"
            Start-Sleep -Seconds 2
            Assert-True (-not $new.HasExited) "the app exited after restarting in $language"
            $channel = Connect-TestChannel $new.Id 5000
            if ($channel) { $b = [pscustomobject]@{ Process = $new; Id = $new.Id; Pipe = $channel.Pipe; Reader = $channel.Reader; Writer = $channel.Writer }; Stop-TestApp $b }
            else { Stop-Process -Id $new.Id -Force }
            Assert-True (-not (Test-Path $crash) -or @(Get-ChildItem $crash -File).Count -eq 0) "crash info after $language"
        }
    }

    Invoke-TestCase 'TC-PKG-31-01' 'import the installer settings into the portable version' {
        $installerData = Join-Path $env:LOCALAPPDATA 'HexEditorData'
        if ((Test-Path $installerData) -and -not $env:GITHUB_ACTIONS) { Skip-TestCase "$installerData exists on this PC; CI runners only." }
        New-Item -ItemType Directory -Force $installerData | Out-Null
        $settings = Join-Path $installerData 'settings.json'
        $keys = Join-Path $installerData 'keybindings.json'
        Set-Content -Path $settings -Value '{"$schemaVersion": 1, "ui.theme": "dark"}' -Encoding ascii
        Set-Content -Path $keys -Value '{"preset": "default", "bindings": [{"command": "edit.fill", "key": "Ctrl+K Ctrl+F", "when": "editor"}, {"command": "-file.print", "key": "Ctrl+P"}]}' -Encoding ascii
        $stamp = @((Get-Item $settings).LastWriteTimeUtc, (Get-Item $keys).LastWriteTimeUtc)
        $app = Expand-TestBuild (Join-Path $WorkDir 'import')
        $a = Start-TestApp -Exe (Join-Path $app 'HexEditor.exe')
        try {
            # The button is added while the app starts. Ask again for a while instead of once (CI run 50387129618 saw no
            # button), and show what the app reported if it never appears.
            $offer = $null
            $deadline = [DateTime]::UtcNow.AddSeconds(15)
            do {
                $offer = Send-TestCommand $a 'importFromOtherDistribution'
                if (@($offer.buttons | Where-Object { $_.id -eq 'Start_ImportFrom_Installer' }).Count -eq 1) { break }
                Start-Sleep -Milliseconds 500
            } while ([DateTime]::UtcNow -lt $deadline)
            Assert-True (@($offer.buttons | Where-Object { $_.id -eq 'Start_ImportFrom_Installer' }).Count -eq 1) "no import button on the start page: $($offer | ConvertTo-Json -Compress -Depth 5)"
            [void](Send-TestCommand $a 'invoke' @{ id = 'Start_ImportFrom_Installer' })
            # The dialog of PKG-31 spec 2: settings and key bindings are on by default; "Import".
            # Wait until the dialog's buttons exist ('ready'): ShowAsync opens the popup at once ('count'), but the template
            # with PrimaryButton is applied in the next layout pass, so pressing it right after 'count' > 0 can miss it.
            Wait-Until { (Send-TestCommand $a 'openDialogs').ready -gt 0 } 10 'the import dialog'
            [void](Send-TestCommand $a 'dialogButton' @{ name = 'PrimaryButton' })
            Wait-Until { (Get-TestState $a).actualTheme -eq 'Dark' } 10 'the dark theme'
        } finally { Stop-TestApp $a }
        Assert-True ((Get-Content (Join-Path $app 'Data\keybindings.json') -Raw) -match 'Ctrl\+K Ctrl\+F') 'the key binding was not imported'
        Assert-True ((Get-Item $settings).LastWriteTimeUtc -eq $stamp[0] -and (Get-Item $keys).LastWriteTimeUtc -eq $stamp[1]) 'the installer files were changed'
        if ($env:GITHUB_ACTIONS) { Remove-Item $installerData -Recurse -Force }
    }
}

Complete-TestRun 'Portable tests'
