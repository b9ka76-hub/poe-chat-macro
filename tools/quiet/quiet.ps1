# quiet.ps1 - run tests\run-tests.cmd, unmodified, where the owner of this PC cannot notice it.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\quiet\quiet.ps1
#              [-Tree <poe-chat-macro folder>] [-Out <folder>] [-Script <a .cmd>] [-Frames <folder>]
#              [-TimeoutSec 900] [-WaitSec 1800] [-ProbeOnly] [-ShowLog] [-KeepTemp] [-BelowNormal]
#
#   -Tree      the folder that holds tests\run-tests.cmd. Default: the tree this copy of the tool lives in.
#   -Out       where run-tests.log, quiet-report.txt and results.txt go. Default: a new folder under
#              tools\quiet\out\ (git-ignored), so two runs never share one.
#   -Script    another .cmd to run the same way (a path relative to -Tree, or absolute).
#   -Frames    the folder for POE_FRAMES. Default: what POE_FRAMES already says; else the script's own
#              default if it exists; else <main working tree>\poe-craft\ocr-handoff\frames, which is
#              where a second worktree of this repository finds the one copy of the frames.
#   -ProbeOnly prove the isolation (about 2 s) and run nothing.
#   -ShowLog   print the whole run-tests.log after the report.
#   -BelowNormal  run everything at below-normal priority (the default is normal). Kinder to a game, but
#              behind other normal-priority work it starves: on 2026-12-23, with other agents' builds and
#              runs going, one run took 319 s below-normal and the next 44 s at normal priority with the
#              machine 88 % busy (a single unpaired comparison). Our processes use about 1.6 cores while running.
#
# Never run tests\run-tests.cmd directly while the owner is at the PC: it shows a window, takes the
# focus, registers the real F8 / F9 / F7 / F6 and overwrites the clipboard. What this does instead,
# what it proves on every run and what it cannot give is written at the top of QuietRunner.cs.
# The exit code is the script's own, or one of 90 / 93 / 94 / 95 / 97 / 98 / 99 (see there).
param(
    [string]$Tree = '',
    [string]$Out = '',
    [string]$Script = '',
    [string]$Frames = '',
    [int]$TimeoutSec = 900,
    [int]$WaitSec = 1800,
    [switch]$ProbeOnly,
    [switch]$ShowLog,
    [switch]$KeepTemp,
    [switch]$BelowNormal
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$tool = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not $Tree) { $Tree = Join-Path $tool '..\..' }          # tools\quiet -> tools -> the tree
$Tree = (Resolve-Path -LiteralPath $Tree).Path.TrimEnd('\')
if (-not (Test-Path -LiteralPath (Join-Path $Tree 'tests\run-tests.cmd'))) { throw "not a poe-chat-macro tree (no tests\run-tests.cmd): $Tree" }

$ownOut = Join-Path $tool 'out'
if (-not $Out) { $Out = Join-Path $ownOut ('run-' + (Get-Date).ToString('yyyyMMdd-HHmmss') + '-' + $PID) }
# Where may this tool write? Anywhere outside a source tree; inside one, only under its own out\ (and bin\),
# and only while git really ignores them. Checked before anything is created.
function Test-Under([string]$path, [string]$root) { return ($path -ieq $root) -or $path.ToLower().StartsWith($root.ToLower() + '\') }
$ownTree = (Resolve-Path -LiteralPath (Join-Path $tool '..\..')).Path.TrimEnd('\')    # the tree this tool lives in
$outFull = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out).TrimEnd('\')
$own = Test-Under $outFull $ownOut
if (((Test-Under $outFull $Tree) -or (Test-Under $outFull $ownTree)) -and -not $own) { throw "refusing to write inside the source tree: $outFull" }
& git -C $tool check-ignore -q -- (Join-Path $ownOut 'probe.txt')
if ($LASTEXITCODE -eq 1) { throw "refusing to run: git does not ignore $ownOut and its neighbour bin\ (is tools\.gitignore missing?)" }
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$Out = (Resolve-Path -LiteralPath $Out).Path.TrimEnd('\')

# ---- build the launcher when its source is newer than the exe (one builder at a time)
$bin = Join-Path $tool 'bin'
$exe = Join-Path $bin 'pcm-quiet.exe'
$src = Join-Path $tool 'QuietRunner.cs'
$building = New-Object System.Threading.Mutex($false, 'Global\pcm-quiet-build')
try { [void]$building.WaitOne() } catch [System.Threading.AbandonedMutexException] { }
try {
    $stale = (-not (Test-Path -LiteralPath $exe)) -or ((Get-Item -LiteralPath $src).LastWriteTimeUtc -gt (Get-Item -LiteralPath $exe).LastWriteTimeUtc)
    if ($stale) {
        New-Item -ItemType Directory -Force -Path $bin | Out-Null
        $buildLog = (& $csc -nologo -target:exe -platform:x64 -warnaserror ('-out:' + $exe) -r:System.dll -r:System.Windows.Forms.dll $src | Out-String)
        if ($LASTEXITCODE -ne 0) { $buildLog; throw "csc failed with exit code $LASTEXITCODE - the launcher was not built (is another quiet run using $exe ?)" }
    }
} finally { $building.ReleaseMutex() }

# ---- what the report should say about the tree
$head = ''
$sha = (& git -C $Tree rev-parse --short HEAD)
if ($LASTEXITCODE -eq 0 -and $sha) {
    $dirty = @(& git --no-optional-locks -C $Tree status --porcelain -- .)
    $head = "HEAD $sha, " + $(if ($dirty.Count -eq 0) { 'working tree clean' } else { "$($dirty.Count) uncommitted change(s)" })
}

# ---- the frames: a worktree does not have them beside it, the main working tree does
if (-not $Frames -and -not $env:POE_FRAMES -and -not (Test-Path -LiteralPath (Join-Path $Tree '..\poe-craft\ocr-handoff\frames'))) {
    $first = (& git -C $Tree worktree list --porcelain | Select-Object -First 1)
    if ($LASTEXITCODE -eq 0 -and $first -match '^worktree (.+)$') {
        $cand = Join-Path ($Matches[1] -replace '/', '\') 'poe-craft\ocr-handoff\frames'
        if (Test-Path -LiteralPath $cand) { $Frames = $cand }
    }
}

$runArgs = @("--tree=$Tree", "--out=$Out", "--timeout=$TimeoutSec", "--wait=$WaitSec")
if ($Script)    { $runArgs += "--script=$Script" }
if ($Frames)    { $runArgs += "--frames=$Frames" }
if ($head)      { $runArgs += "--head=$head" }
if ($ProbeOnly) { $runArgs += '--probe' }
if ($KeepTemp)  { $runArgs += '--keep-temp' }
if ($BelowNormal) { $runArgs += '--below-normal' }
& $exe @runArgs
$rc = $LASTEXITCODE
$log = Join-Path $Out 'run-tests.log'
if ($ShowLog -and (Test-Path -LiteralPath $log)) { ''; "---- $log"; Get-Content -LiteralPath $log -Encoding UTF8 }
exit $rc
