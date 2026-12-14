<#
Runs the built KinetikNotesPortable.exe on a real Windows desktop and checks what it does to the machine.

  1. It creates and reads its settings and layout only inside its own folder (Data), and leaves nothing in
     %APPDATA%, %LOCALAPPDATA%, Documents, %TEMP%\.net or the registry.
  2. With Folder=Notes, notes live in <app folder>\Notes, and moving the whole app folder (new path, new
     drive letter) keeps the notes and the layout.
  3. An absolute Folder is used exactly, and kept exactly as typed in settings.json.
  Also: %VARIABLE% and parent-relative folders, a missing folder being made, and a folder that can't be
  reached (the app must stop and ask, and change nothing).

Usage: pwsh tools/verify-portable.ps1 -Exe publish\KinetikNotesPortable.exe -Out verify-out
Exit code 0 when every check passes.
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$Out = 'verify-out'
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$log = Join-Path $Out 'verify.log'
Set-Content $log ("verify-portable " + (Get-Date -Format s) + " on " + $env:COMPUTERNAME)
$script:failed = 0; $script:passed = 0; $script:shot = 0

function Say([string]$text) { Write-Host $text; Add-Content $log $text }
function Check([bool]$ok, [string]$what) {
    if ($ok) { $script:passed++; Say "ok    $what" } else { $script:failed++; Say "FAIL  $what" }
}
function Shot([string]$name) {
    try {
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
        $script:shot++
        $bmp.Save((Join-Path $Out ('{0:00}-{1}.png' -f $script:shot, $name)), [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bmp.Dispose()
    } catch { Say "      (no screenshot for ${name}: $($_.Exception.Message))" }
}
function Stop-App {
    Get-Process KinetikNotesPortable -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 40 -and (Get-Process KinetikNotesPortable -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 250 }
}
# Starts the exe, waits until $Until is true (or the time runs out), waits a little longer for the layout to be written, then stops it.
function Run-App([string]$ExePath, [scriptblock]$Until, [int]$Seconds = 45, [string]$ShotName = '', [switch]$LeaveRunning) {
    Stop-App
    $p = Start-Process -FilePath $ExePath -WorkingDirectory $env:SystemRoot -PassThru   # working directory is deliberately not the app folder
    $deadline = (Get-Date).AddSeconds($Seconds); $met = $false
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
        if (& $Until) { $met = $true; break }
        if ($p.HasExited) { break }
    }
    Start-Sleep -Seconds 4
    if ($ShotName) { Shot $ShotName }
    $alive = -not $p.HasExited
    if (-not $LeaveRunning) { Stop-App }
    return [pscustomobject]@{ Met = $met; Alive = $alive; Process = $p }
}
function Read-Json([string]$path) { Get-Content $path -Raw | ConvertFrom-Json -AsHashtable }
function Write-Json([string]$path, $value) { [IO.File]::WriteAllText($path, ($value | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false)) }
function Layouts([string]$data) { @(Get-ChildItem $data -Filter 'layout-*.json' -ErrorAction SilentlyContinue | Sort-Object Name) }
function Tree([string]$dir) { @(Get-ChildItem $dir -Recurse -Force | ForEach-Object { $_.FullName.Substring($dir.Length + 1) } | Sort-Object) }

# ---------------------------------------------------------------------------------------------- the machine before
$docs = [Environment]::GetFolderPath('MyDocuments')
$leakDirs = @(
    (Join-Path $env:APPDATA 'KinetikNotes'), (Join-Path $env:APPDATA 'KinetikNotesPortable'), (Join-Path $env:APPDATA 'Kinetik Notes'), (Join-Path $env:APPDATA 'Kinetik Notes Portable'),
    (Join-Path $env:LOCALAPPDATA 'KinetikNotes'), (Join-Path $env:LOCALAPPDATA 'KinetikNotesPortable'), (Join-Path $env:LOCALAPPDATA 'Kinetik Notes'), (Join-Path $env:LOCALAPPDATA 'Kinetik Notes Portable'),
    (Join-Path $docs 'Kinetik Notes'), (Join-Path $docs 'Kinetik Notes Portable'),
    (Join-Path $env:TEMP '.net\KinetikNotesPortable'), (Join-Path $env:TEMP '.net\KinetikNotes')
)
foreach ($d in $leakDirs) { if (Test-Path $d) { throw "Not a clean machine: $d already exists" } }
function Snapshot {
    $names = @()
    foreach ($root in @($env:APPDATA, $env:LOCALAPPDATA, $docs)) { $names += @(Get-ChildItem $root -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }) }
    $run = (Get-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue)
    $runNames = if ($run) { @($run.GetValueNames()) } else { @() }
    $soft = @(Get-ChildItem 'HKCU:\Software' -ErrorAction SilentlyContinue | ForEach-Object { $_.PSChildName })
    [pscustomobject]@{ Dirs = $names; Run = $runNames; Software = $soft }
}
$before = Snapshot
function Check-NoLeaks([string]$when) {
    $now = Snapshot
    $found = @($leakDirs | Where-Object { Test-Path $_ })
    Check ($found.Count -eq 0) "$when`: nothing under AppData, LocalAppData, Documents or TEMP\.net $(if ($found) { '(' + ($found -join ', ') + ')' })"
    $newDirs = @($now.Dirs | Where-Object { $before.Dirs -notcontains $_ })
    $kinetik = @($newDirs | Where-Object { $_ -match 'Kinetik' })
    Check ($kinetik.Count -eq 0) "$when`: no new Kinetik entry at the top of AppData, LocalAppData or Documents"
    if ($newDirs.Count -gt 0) { Say ("      new top-level entries since the start (any program): " + ($newDirs -join '; ')) }
    $newRun = @($now.Run | Where-Object { $before.Run -notcontains $_ })
    Check ($newRun.Count -eq 0 -and -not ($now.Run -match 'Kinetik')) "$when`: no new value in the HKCU Run key $(if ($newRun) { '(' + ($newRun -join ', ') + ')' })"
    $newSoft = @($now.Software | Where-Object { $before.Software -notcontains $_ -and $_ -match 'Kinetik' })
    Check ($newSoft.Count -eq 0 -and -not (Test-Path 'HKCU:\Software\KinetikNotes')) "$when`: no Kinetik key under HKCU\Software"
}

$pc = $env:COMPUTERNAME.ToUpperInvariant()
$work = 'C:\kn verify'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$app = Join-Path $work 'first place\Kinetik Notes Portable'
New-Item -ItemType Directory -Force $app | Out-Null
Copy-Item $Exe $app
$exeA = Join-Path $app 'KinetikNotesPortable.exe'
$data = Join-Path $app 'Data'
$settingsPath = Join-Path $data 'settings.json'

try {
    # ------------------------------------------------------------------------------------------ check 1: first run
    Say ''; Say '== Check 1: first run writes only inside the app folder =='
    $r = Run-App $exeA { (Test-Path $settingsPath) -and (Layouts $data).Count -ge 1 } -ShotName 'first-run'
    Check $r.Met 'settings.json and a layout file appear in Data'
    Check $r.Alive 'the app was still running when stopped (it did not crash or quit)'
    Check (Test-Path $settingsPath) 'Data\settings.json exists'
    $s = Read-Json $settingsPath
    Check ($s.Folder -ceq 'Notes') "settings.json has Folder=Notes (is '$($s.Folder)')"
    Check (-not $s.ContainsKey('StartWithWindows') -and -not $s.ContainsKey('Migrated2x')) 'settings.json has no StartWithWindows or Migrated2x'
    foreach ($key in 'Subfolders', 'Theme', 'DefaultColour', 'ShowHideHotkey', 'QuickNoteHotkey', 'LibraryHotkey', 'Snap', 'SnapDistance', 'SnapGap', 'Opacity', 'FontSize', 'Shadows', 'Template') {
        if (-not $s.ContainsKey($key)) { Check $false "settings.json keeps the $key setting" }
    }
    Check ($s.Template -ceq "# New note`n`n- [ ] ") 'the multi-line Template is intact'
    Check ($s.NoteName -ceq '$Y-$M-$D_$H$N$S_%COMPUTERNAME%') "settings.json has the default note name pattern (is '$($s.NoteName)')"
    Check ($s.ShowHideKeys -ceq 'Ctrl+Alt+N' -and $s.QuickNoteKeys -ceq 'Ctrl+Alt+Space' -and $s.LibraryKeys -ceq 'Ctrl+Alt+L' -and $s.NewNoteKeys -ceq 'Ctrl+Alt+M' -and $s.NewNoteHotkey -eq $true) 'settings.json has the four default hotkeys'
    Check (Test-Path (Join-Path $app 'Notes\Welcome.md')) 'the welcome note is in <app folder>\Notes'
    $lay = Layouts $data
    Check ($lay.Count -eq 1) "exactly one layout file ($($lay.Name -join ', '))"
    Check ($lay.Count -eq 1 -and $lay[0].Name -match "^layout-[0-9A-F]{12}-$([regex]::Escape($pc))\.json$") 'the layout file is named for this computer'
    $layoutName = $lay[0].Name
    $l = Read-Json $lay[0].FullName
    Check ($l.Folder -ceq 'Notes') "the layout records the folder as typed (is '$($l.Folder)')"
    Check ($l.Notes.ContainsKey('Welcome.md')) 'the layout has the welcome note'
    $top = @(Get-ChildItem $app -Force | ForEach-Object { $_.Name } | Sort-Object)
    Check (($top -join ',') -ceq 'Data,KinetikNotesPortable.exe,Notes') "the app folder holds only the exe, Data and Notes ($($top -join ', '))"
    $inData = @(Get-ChildItem $data -Force | ForEach-Object { $_.Name } | Sort-Object)
    Check (($inData | Where-Object { $_ -notmatch '^(settings\.json|layout-.*\.json)$' }).Count -eq 0) "Data holds only settings and layout ($($inData -join ', '))"
    Check-NoLeaks 'after first run'

    # second run reads what the first wrote
    $s.Theme = 'Runner cool'; $s.Opacity = 77; $s.NoteName = '$T_$Y'; $s.ShowHideKeys = ' alt + ctrl+f8 '; $s.QuickNoteKeys = 'F9'; $s.LibraryKeys = 'not a key'
    Write-Json $settingsPath $s
    $stamp = (Get-Item $settingsPath).LastWriteTimeUtc
    $r = Run-App $exeA { (Get-Item $settingsPath).LastWriteTimeUtc -gt $stamp }
    $s = Read-Json $settingsPath
    Check ($s.Theme -ceq 'Runner cool' -and $s.Opacity -eq 77 -and $s.Folder -ceq 'Notes') 'a second run reads Data\settings.json and keeps its values'
    Check ($s.NoteName -ceq '$T_$Y') "a changed note name pattern is kept (is '$($s.NoteName)')"
    Check ($s.ShowHideKeys -ceq 'Ctrl+Alt+F8' -and $s.QuickNoteKeys -ceq 'F9') "changed hotkeys are kept, in tidy form ('$($s.ShowHideKeys)', '$($s.QuickNoteKeys)')"
    Check ($s.LibraryKeys -ceq 'Ctrl+Alt+L') "an unreadable hotkey goes back to its default (is '$($s.LibraryKeys)')"
    Check ((Layouts $data).Count -eq 1) 'a second run reuses the same layout file'

    # ------------------------------------------------------------------------------------------ check 2: move the folder
    Say ''; Say '== Check 2: moving the whole app folder keeps notes and layout =='
    Set-Content (Join-Path $app 'Notes\Second note.md') "---`ncolor: teal`n---`n# Second note`n`nMade before the move.`n" -Encoding utf8
    $r = Run-App $exeA { (Read-Json (Join-Path $data $layoutName)).Notes.ContainsKey('Second note.md') }
    Check $r.Met 'a note added to the folder shows up in the layout'
    $l = Read-Json (Join-Path $data $layoutName)
    $l.Notes['Welcome.md'].X = 321; $l.Notes['Welcome.md'].Y = 234; $l.Notes['Welcome.md'].W = 333; $l.Notes['Welcome.md'].Visible = $true; $l.Notes['Welcome.md'].Edge = ''
    $l.Notes['Second note.md'].X = 96; $l.Notes['Second note.md'].Y = 400; $l.Notes['Second note.md'].Visible = $false; $l.Notes['Second note.md'].Rolled = $true; $l.Notes['Second note.md'].Group = 'kept'
    $numberWelcome = $l.Notes['Welcome.md'].Number; $numberSecond = $l.Notes['Second note.md'].Number; $next = $l.NextNumber
    Write-Json (Join-Path $data $layoutName) $l
    $treeBefore = Tree $app

    $movedRoot = Join-Path $work 'moved somewhere\deeper'
    New-Item -ItemType Directory -Force $movedRoot | Out-Null
    Move-Item (Split-Path $app) (Join-Path $movedRoot 'renamed parent')
    Check (-not (Test-Path $app)) 'the old location is gone'
    # A different drive letter too: K: is mapped onto the new parent, so the app sees itself on another drive.
    & subst.exe K: $movedRoot | Out-Null
    $appK = 'K:\renamed parent\Kinetik Notes Portable'
    Check (Test-Path (Join-Path $appK 'KinetikNotesPortable.exe')) 'the moved copy is reachable as K:\...'
    Check (((Tree $appK) -join '|') -ceq ($treeBefore -join '|')) 'the move carried every file'
    $dataK = Join-Path $appK 'Data'
    $stamp = (Get-Item (Join-Path $dataK $layoutName)).LastWriteTimeUtc
    $r = Run-App (Join-Path $appK 'KinetikNotesPortable.exe') { (Get-Item (Join-Path $dataK $layoutName)).LastWriteTimeUtc -gt $stamp } -ShotName 'after-move'
    Check $r.Alive 'the moved copy runs'
    Check $r.Met 'the moved copy wrote the same layout file again'
    $layK = Layouts $dataK
    Check ($layK.Count -eq 1 -and $layK[0].Name -ceq $layoutName) "still one layout file with the same name ($($layK.Name -join ', '))"
    $l2 = Read-Json (Join-Path $dataK $layoutName)
    $w = $l2.Notes['Welcome.md']; $n2 = $l2.Notes['Second note.md']
    Check ($w.X -eq 321 -and $w.Y -eq 234 -and $w.W -eq 333 -and $w.Visible -eq $true) "the welcome note kept its place and size (X=$($w.X) Y=$($w.Y) W=$($w.W) Visible=$($w.Visible))"
    Check ($n2.X -eq 96 -and $n2.Y -eq 400 -and $n2.Visible -eq $false -and $n2.Rolled -eq $true -and $n2.Group -ceq 'kept') "the second note kept its place, hidden and rolled state and group (X=$($n2.X) Y=$($n2.Y) Visible=$($n2.Visible) Rolled=$($n2.Rolled) Group=$($n2.Group))"
    Check ($w.Number -eq $numberWelcome -and $n2.Number -eq $numberSecond -and $l2.NextNumber -eq $next) 'note numbers and NextNumber are unchanged'
    Check ((Read-Json (Join-Path $dataK 'settings.json')).Folder -ceq 'Notes') 'settings.json still says Folder=Notes, not a full path'
    Check ((Get-Content (Join-Path $dataK 'settings.json') -Raw) -notmatch 'K:|kn verify') 'settings.json holds no resolved path'
    Check ((Test-Path (Join-Path $appK 'Notes\Welcome.md')) -and (Test-Path (Join-Path $appK 'Notes\Second note.md'))) 'both notes are in the moved Notes folder'
    Check (@(Get-ChildItem (Join-Path $appK 'Notes') -Filter '*.md').Count -eq 2) 'no note was duplicated or re-created by the move'
    Check (-not (Test-Path (Join-Path $work 'first place'))) 'nothing was re-created at the old location'
    Check-NoLeaks 'after the move'

    # ------------------------------------------------------------------------------------------ check 3: absolute folder
    Say ''; Say '== Check 3: an absolute notes folder is used and kept exactly =='
    $abs = 'C:\folder\another-folder\notes'
    if (Test-Path 'C:\folder') { Remove-Item 'C:\folder' -Recurse -Force }
    New-Item -ItemType Directory -Force $abs | Out-Null
    Set-Content (Join-Path $abs 'Absolute note.md') "# Absolute note`n`nLoaded from the absolute folder.`n" -Encoding utf8
    $settingsK = Join-Path $dataK 'settings.json'
    $s = Read-Json $settingsK; $s.Folder = $abs; Write-Json $settingsK $s
    $r = Run-App (Join-Path $appK 'KinetikNotesPortable.exe') { (Layouts $dataK).Count -ge 2 } -ShotName 'absolute-folder'
    Check $r.Met 'a second layout file appears for the absolute folder'
    Check ((Read-Json $settingsK).Folder -ceq $abs) "settings.json keeps the exact path ('$((Read-Json $settingsK).Folder)')"
    $absLayout = @(Layouts $dataK | Where-Object { $_.Name -cne $layoutName })
    Check ($absLayout.Count -eq 1) 'the absolute folder has its own layout file'
    if ($absLayout.Count -eq 1) {
        $la = Read-Json $absLayout[0].FullName
        Check ($la.Notes.ContainsKey('Absolute note.md') -and -not $la.Notes.ContainsKey('Welcome.md')) 'notes are loaded from the absolute folder, not from Notes'
        Check ($la.Folder -ceq $abs) 'that layout records the absolute path as typed'
    }
    Check ((Read-Json (Join-Path $dataK $layoutName)).Notes['Welcome.md'].X -eq 321) 'the Notes layout is left untouched'

    # a missing absolute folder is made
    $absNew = 'C:\folder\made by the app\notes'
    $s = Read-Json $settingsK; $s.Folder = $absNew; Write-Json $settingsK $s
    $r = Run-App (Join-Path $appK 'KinetikNotesPortable.exe') { Test-Path $absNew }
    Check (Test-Path $absNew) 'a missing absolute folder is created'
    Check ((Read-Json $settingsK).Folder -ceq $absNew) 'and its path is kept as typed'
    Check (@(Get-ChildItem $absNew -Force).Count -eq 0) 'no welcome note is dropped into it (that is first run only)'

    # ------------------------------------------------------------------------------------------ variables and parent-relative
    Say ''; Say '== Also: %VARIABLE% and parent-relative folders =='
    $env:KN_VERIFY_HOME = 'C:\folder\from variable'
    New-Item -ItemType Directory -Force $env:KN_VERIFY_HOME | Out-Null
    $typed = '%KN_VERIFY_HOME%\Documents\Notes'
    $s = Read-Json $settingsK; $s.Folder = $typed; Write-Json $settingsK $s
    $r = Run-App (Join-Path $appK 'KinetikNotesPortable.exe') { Test-Path 'C:\folder\from variable\Documents\Notes' }
    Check (Test-Path 'C:\folder\from variable\Documents\Notes') 'a %VARIABLE% folder resolves on this computer'
    Check ((Read-Json $settingsK).Folder -ceq $typed) "and is kept as typed ('$((Read-Json $settingsK).Folder)')"

    $typed = '..\..\Sibling Notes'
    $s = Read-Json $settingsK; $s.Folder = $typed; Write-Json $settingsK $s
    $r = Run-App (Join-Path $appK 'KinetikNotesPortable.exe') { Test-Path 'K:\Sibling Notes' }
    Check (Test-Path 'K:\Sibling Notes') 'a parent-relative folder resolves from the app folder'
    Check ((Read-Json $settingsK).Folder -ceq $typed) "and is kept as typed ('$((Read-Json $settingsK).Folder)')"

    # ------------------------------------------------------------------------------------------ unreachable
    Say ''; Say '== Also: a folder that cannot be reached =='
    foreach ($case in @(@{ Name = 'unknown variable'; Folder = '%KN_VERIFY_NOT_SET_ANYWHERE%\Notes' }, @{ Name = 'missing drive'; Folder = 'Q:\nowhere\notes' })) {
        if ($case.Name -eq 'missing drive' -and (Test-Path 'Q:\')) { Say '      (Q: exists here; skipping the missing-drive case)'; continue }
        $s = Read-Json $settingsK; $s.Folder = $case.Folder; Write-Json $settingsK $s
        $textBefore = Get-Content $settingsK -Raw
        $countBefore = (Layouts $dataK).Count
        $treeBefore = Tree $appK
        $r = Run-App (Join-Path $appK 'KinetikNotesPortable.exe') { $false } -Seconds 8 -ShotName ('unreachable-' + ($case.Name -replace ' ', '-')) -LeaveRunning
        $title = ''
        try { $r.Process.Refresh(); $title = $r.Process.MainWindowTitle } catch { }
        Check $r.Alive "$($case.Name): the app stays open and waits (window '$title')"
        Stop-App
        Check ((Get-Content $settingsK -Raw) -ceq $textBefore) "$($case.Name): settings.json is unchanged"
        Check ((Layouts $dataK).Count -eq $countBefore) "$($case.Name): no layout file was made"
        Check (((Tree $appK) -join '|') -ceq ($treeBefore -join '|')) "$($case.Name): nothing was created in the app folder"
    }
    Check-NoLeaks 'at the end'

    Say ''; Say 'Final contents of the app folder:'
    Tree $appK | ForEach-Object { Say "      $_" }
    Copy-Item $dataK (Join-Path $Out 'Data') -Recurse -Force
}
finally {
    Stop-App
    & subst.exe K: /D 2>$null | Out-Null
}

Say ''
Say "$script:passed passed, $script:failed failed"
if ($script:failed -gt 0) { exit 1 }
