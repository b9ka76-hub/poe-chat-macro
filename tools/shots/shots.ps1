# shots.ps1 - build the render harness against ONE poe-chat-macro source tree and capture its tabs.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\shots\shots.ps1
#              [-Src <poe-chat-macro folder>] [-Out <folder for the PNGs>] [-Label <name>] [-Client 681x1012]
#              [-Subtitle keep] [-TimeoutSec 120] [-SelfTest] [-BuildOnly] [-NoBuild]
#
#   -Src    the folder that holds src\Program.cs. Default: the tree this copy of the tool lives in
#           (tools\shots\..\..). Another tree - a second worktree, say - is named here.
#           Its sources are only ever READ: they are compiled in place by absolute path.
#   -Out    where tab-*.png, harness-log.txt and the evidence about the sources go.
#           Default: tools\shots\out\<Label>\, and tools\shots\out\<Label>\client-<WxH>\ with -Client.
#   -Label  names the build folder  tools\shots\bin\<Label>\  so two source trees never share an exe.
#   -Client renders at another client size (the window is resizable; the form re-lays itself out as on a drag).
#   -NoBuild reuses the exe already built for -Label (a second geometry of the very same build).
#
# Inside a source tree this tool writes into its own bin\ and out\ only, and only while tools\.gitignore
# keeps them out of git; any other place inside a source tree is refused.
#
# The exe is built WITHOUT the application's requireAdministrator manifest (same manifest, asInvoker),
# into a folder of its own, where the form finds no poe-chat-macro.json and starts from built-in defaults.
param(
    [string]$Src = '',
    [string]$Out = '',
    [string]$Label = 'default',
    [string]$Client = '',
    [string]$Subtitle = '',
    [int]$TimeoutSec = 120,
    [switch]$SelfTest,
    [switch]$BuildOnly,
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$utf8 = New-Object System.Text.UTF8Encoding($false)

$tool = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not $Src) { $Src = Join-Path $tool '..\..' }            # tools\shots -> tools -> the tree
$Src  = (Resolve-Path -LiteralPath $Src).Path.TrimEnd('\')
if (-not (Test-Path -LiteralPath (Join-Path $Src 'src\Program.cs'))) { throw "not a poe-chat-macro tree (no src\Program.cs): $Src" }
if ($Label -notmatch '^[A-Za-z0-9._-]+$') { throw "label must be letters, digits, dot, dash or underscore: $Label" }
if ($Client -and $Client -notmatch '^\d+x\d+$') { throw "client size must look like 681x1012: $Client" }
$ownBin = Join-Path $tool 'bin'
$ownOut = Join-Path $tool 'out'
if (-not $Out) {
    $Out = Join-Path $ownOut $Label
    if ($Client) { $Out = Join-Path $Out ('client-' + $Client) }
}
$bin = Join-Path $ownBin $Label

# Where may this tool write? Anywhere outside a source tree; inside one, only under its own bin\ and out\,
# and only while git really ignores them. Checked before anything is created.
function Test-Under([string]$path, [string]$root) { return ($path -ieq $root) -or $path.ToLower().StartsWith($root.ToLower() + '\') }
$ownTree = (Resolve-Path -LiteralPath (Join-Path $tool '..\..')).Path.TrimEnd('\')    # the tree this tool lives in
$outFull = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out).TrimEnd('\')
foreach ($p in @($bin, $outFull)) {
    $own = (Test-Under $p $ownBin) -or (Test-Under $p $ownOut)
    if (((Test-Under $p $Src) -or (Test-Under $p $ownTree)) -and -not $own) { throw "refusing to write inside the source tree: $p" }
    if ($own) {
        & git -C $tool check-ignore -q -- (Join-Path $p 'probe.png')
        if ($LASTEXITCODE -eq 1) { throw "refusing to write into $p : git does not ignore it (is tools\.gitignore missing?)" }
    }
}
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$Out  = (Resolve-Path -LiteralPath $Out).Path.TrimEnd('\')
New-Item -ItemType Directory -Force -Path $bin | Out-Null

# ---- clean only what this tool itself writes
Get-ChildItem -LiteralPath $Out -Filter 'tab-*.png' -ErrorAction SilentlyContinue | Remove-Item -Force
foreach ($n in 'alt', 'src-snapshot') {
    $d = Join-Path $Out $n
    if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force }
}
foreach ($n in 'harness-log.txt', 'sources.sha256', 'source-info.txt', 'build-command.txt', 'build-log.txt') {
    $f = Join-Path $Out $n
    if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force }
}
# The form writes logs\journal-*.txt beside its exe; a previous run's must not reach this one.
$stale = Join-Path $bin 'logs'
if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Recurse -Force }
# Only a harness run could have left a config here (this folder is ours). Never read, just removed.
$staleCfg = Join-Path $bin 'poe-chat-macro.json'
if (Test-Path -LiteralPath $staleCfg) { Remove-Item -LiteralPath $staleCfg -Force; "removed a config an earlier harness run left in $bin (not read)" }

$exe = Join-Path $bin 'pcm-shots.exe'
if ($NoBuild) {
    if (-not (Test-Path -LiteralPath $exe)) { throw "nothing built for label '$Label' yet: $exe" }
    $built = (Get-Item -LiteralPath $exe).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
    $info = @("source root   : $Src", "built         : $exe  (REUSED, compiled $built - see the folder of the run that built it for sources.sha256 and src-snapshot\)")
    [IO.File]::WriteAllLines((Join-Path $Out 'source-info.txt'), $info, $utf8)
    $info
} else {
# ---- the manifest: the application's own, minus the elevation
$manifest = Join-Path $bin 'pcm-shots.manifest'
$appManifest = Join-Path $Src 'src\app.manifest'
if (Test-Path -LiteralPath $appManifest) {
    $xml = [IO.File]::ReadAllText($appManifest)
    $xml = $xml -replace 'level\s*=\s*"[^"]*"', 'level="asInvoker"'
    $xml = $xml -replace 'uiAccess\s*=\s*"[^"]*"', 'uiAccess="false"'
} else {
    $xml = '<?xml version="1.0" encoding="utf-8"?><assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1"><assemblyIdentity version="1.0.0.0" name="PcmShots" /><trustInfo xmlns="urn:schemas-microsoft-com:asm.v2"><security><requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3"><requestedExecutionLevel level="asInvoker" uiAccess="false" /></requestedPrivileges></security></trustInfo><application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings><dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true</dpiAware></windowsSettings></application></assembly>'
}
if ($xml -match 'requireAdministrator|highestAvailable' -or $xml -notmatch 'level="asInvoker"' -or $xml -match 'uiAccess="true"') {
    throw 'the derived manifest would still ask for elevation - not building (an elevation prompt must never appear)'
}
[IO.File]::WriteAllText($manifest, $xml, $utf8)

# ---- compile: every src\*.cs of the tree, in place, plus the harness
$refs = 'System.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Runtime.Serialization.dll',
        'System.ServiceModel.Web.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll' |
        ForEach-Object { '-r:' + $_ }
$snap = Join-Path $Out 'src-snapshot'
$built = $false
for ($try = 1; $try -le 3 -and -not $built; $try++) {
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe -Force }
    if (Test-Path -LiteralPath $snap) { Remove-Item -LiteralPath $snap -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $snap | Out-Null
    $files = @(Get-ChildItem -LiteralPath (Join-Path $Src 'src') -Filter '*.cs' | Sort-Object Name)
    foreach ($f in $files) { Copy-Item -LiteralPath $f.FullName -Destination $snap }
    if (Test-Path -LiteralPath $appManifest) { Copy-Item -LiteralPath $appManifest -Destination $snap }
    $hashSnap = @($files | ForEach-Object { (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $snap $_.Name)).Hash + '  ' + $_.Name })

    $cscArgs = @('-nologo', '-target:exe', '-platform:x64', '-main:PcmShots.Harness', ('-out:' + $exe), ('-win32manifest:' + $manifest)) +
               $refs + @($files | ForEach-Object { $_.FullName }) + @((Join-Path $tool 'ShotHarness.cs'))
    $buildLog = (& $csc @cscArgs | Out-String)
    $rc = $LASTEXITCODE

    $hashLive = @($files | ForEach-Object { (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash + '  ' + $_.Name })
    $moved = @(Compare-Object $hashSnap $hashLive).Count -ne 0
    if ($moved) { "build attempt ${try}: the source tree changed while it was being compiled - trying again"; continue }
    [IO.File]::WriteAllText((Join-Path $Out 'build-log.txt'), $buildLog, $utf8)
    if ($rc -ne 0) { $buildLog; throw "csc failed with exit code $rc on an unchanging tree - this source tree does not compile (see build-log.txt)" }
    $built = $true
}
if (-not $built) { throw 'the source tree kept changing under the compiler (3 attempts) - try again when it is quiet' }

[IO.File]::WriteAllLines((Join-Path $Out 'sources.sha256'), $hashSnap, $utf8)
[IO.File]::WriteAllText((Join-Path $Out 'build-command.txt'), ('"' + $csc + '" ' + (($cscArgs | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' ') + "`r`n"), $utf8)

$info = @("source root   : $Src", "sources       : $($files.Count) files in src\*.cs, sha256 in sources.sha256, copies in src-snapshot\", "built         : $exe", "when          : $((Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))")
$head = (& git -C $Src rev-parse HEAD)
if ($LASTEXITCODE -eq 0 -and $head) {
    $info += "git HEAD      : $head"
    $dirty = @(& git --no-optional-locks -C $Src status --porcelain -- src)
    $info += "src\ vs HEAD  : " + $(if ($dirty.Count -eq 0) { 'clean' } else { 'MODIFIED: ' + ($dirty -join ' | ') })
}
[IO.File]::WriteAllLines((Join-Path $Out 'source-info.txt'), $info, $utf8)
$info
"compiler output: " + $(if ($buildLog.Trim().Length -eq 0) { '(none)' } else { "see $Out\build-log.txt" })

# The shipped program has model.bin beside it; without it OnShown writes "screen reading is off" into the Invites page.
$model = Join-Path $Src 'model.bin'
if (Test-Path -LiteralPath $model) { Copy-Item -LiteralPath $model -Destination (Join-Path $bin 'model.bin') -Force } else { "note: no model.bin in $Src" }

}
if ($BuildOnly) { "built only, not run: $exe"; exit 0 }

$runArgs = @("--out=$Out", "--timeout=$TimeoutSec")
if ($Client)   { $runArgs += "--client=$Client" }
if ($Subtitle) { $runArgs += "--subtitle=$Subtitle" }
if ($SelfTest) { $runArgs += '--selftest' }
& $exe @runArgs
$rc = $LASTEXITCODE
$left = @(Get-Process -Name 'pcm-shots' -ErrorAction SilentlyContinue)
"processes named pcm-shots still running after the run: $($left.Count)"
exit $rc
