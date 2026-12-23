# overlay-shot.ps1 - build tools\shots\OverlayShot.cs against ONE poe-chat-macro tree and render the
# overlay window to PNGs on a desktop of its own (never switched to, so the owner's screen is untouched).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\shots\overlay-shot.ps1
#              [-Src <poe-chat-macro folder>] [-Out <folder for the PNGs>] [-Label <name>]
#
# The sources are only READ; they are compiled in place by absolute path. Inside a source tree this
# tool writes into tools\shots\bin\ only (git-ignored); PNGs go wherever -Out says.
param(
    [string]$Src = '',
    [string]$Out = '',
    [string]$Label = 'overlay'
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$tool = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not $Src) { $Src = Join-Path $tool '..\..' }
$Src = (Resolve-Path -LiteralPath $Src).Path.TrimEnd('\')
if (-not (Test-Path -LiteralPath (Join-Path $Src 'src\OverlayHost.cs'))) { throw "no src\OverlayHost.cs in $Src" }
if ($Label -notmatch '^[A-Za-z0-9._-]+$') { throw "label must be letters, digits, dot, dash or underscore: $Label" }
if (-not $Out) { $Out = Join-Path (Join-Path $tool 'out') $Label }

$bin = Join-Path (Join-Path $tool 'bin') $Label
New-Item -ItemType Directory -Force -Path $bin, $Out | Out-Null
& git -C $tool check-ignore -q -- (Join-Path $bin 'probe.exe')
if ($LASTEXITCODE -eq 1) { throw "refusing to build: git does not ignore $bin (is tools\.gitignore missing?)" }
$Out = (Resolve-Path -LiteralPath $Out).Path.TrimEnd('\')

$manifest = Join-Path $bin 'pcm-overlay-shot.manifest'
[IO.File]::WriteAllText($manifest, '<?xml version="1.0" encoding="utf-8"?><assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1"><assemblyIdentity version="1.0.0.0" name="PcmOverlayShot" /><trustInfo xmlns="urn:schemas-microsoft-com:asm.v2"><security><requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3"><requestedExecutionLevel level="asInvoker" uiAccess="false" /></requestedPrivileges></security></trustInfo><application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings><dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true</dpiAware></windowsSettings></application></assembly>', (New-Object System.Text.UTF8Encoding($false)))

$exe = Join-Path $bin 'pcm-overlay-shot.exe'
$refs = 'System.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Runtime.Serialization.dll',
        'System.ServiceModel.Web.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll' |
        ForEach-Object { '-r:' + $_ }
$files = @(Get-ChildItem -LiteralPath (Join-Path $Src 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$args = @('-nologo', '-target:exe', '-platform:x64', '-main:PcmOverlayShot.Shot', ('-out:' + $exe),
          ('-win32manifest:' + $manifest)) + $refs + $files + @((Join-Path $tool 'OverlayShot.cs'))
& $csc @args
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

"source root      : $Src"
"png folder       : $Out"
& $exe "--out=$Out"
exit $LASTEXITCODE
