# ilcompare.ps1 - do two builds hold the same members, with the same IL size, max stack and locals?
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\split\ilcompare.ps1 -A <before.exe> -B <after.exe> -OutDir <folder>
#
# Metadata only: the assemblies are loaded with Assembly.LoadFile and read, never run. Every type's
# declared members are listed with, per method body, its IL size, max stack and local count, and the two
# lists are compared. Compiler-generated names carry emission-order counters and a per-build GUID that
# say nothing about the source, so they are masked. Writes shape-a.txt and shape-b.txt into -OutDir.
# Exit code 0 when the lists are equal.
param([string]$A, [string]$B, [string]$OutDir)
$flags = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static,DeclaredOnly'

function Get-Shape([string]$path) {
    $asm = [Reflection.Assembly]::LoadFile((Resolve-Path -LiteralPath $path).Path)
    $rows = New-Object System.Collections.Generic.List[string]
    foreach ($t in ($asm.GetTypes() | Sort-Object FullName)) {
        foreach ($m in $t.GetMembers($flags)) {
            $line = "{0} | {1} | {2}" -f $t.FullName, $m.MemberType, $m.ToString()
            if ($m -is [Reflection.MethodBase]) {
                $body = $m.GetMethodBody()
                if ($body -ne $null) {
                    $line += " | il=" + $body.GetILAsByteArray().Length + " stack=" + $body.MaxStackSize + " locals=" + $body.LocalVariables.Count
                } else { $line += " | il=none" }
            }
            if ($m -is [Reflection.FieldInfo]) { $line += " | attrs=" + $m.Attributes }
            $rows.Add($line)
        }
    }
    return ($rows | Sort-Object)
}

function Get-Normal([string[]]$rows) {
    $rows | ForEach-Object {
        $s = $_ -replace '\{[0-9A-Fa-f-]{36}\}', '{GUID}'
        $s = $s -replace 'b__[0-9a-f]+', 'b__#'
        $s = $s -replace 'DisplayClass[0-9a-f]+', 'DisplayClass#'
        $s = $s -replace 'CachedAnonymousMethodDelegate[0-9a-f]+', 'CachedAnonymousMethodDelegate#'
        $s = $s -replace '\$\$method0x[0-9a-f]+-\d+', '$$$$method#'
        $s = $s -replace '__locals[0-9a-f]+', '__locals#'
        $s
    } | Sort-Object
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$sa = Get-Normal (Get-Shape $A)
$sb = Get-Normal (Get-Shape $B)
$sa | Set-Content -Encoding UTF8 (Join-Path $OutDir 'shape-a.txt')
$sb | Set-Content -Encoding UTF8 (Join-Path $OutDir 'shape-b.txt')
$d = @(Compare-Object $sa $sb)
"members: a " + $sa.Count + ", b " + $sb.Count
"MainForm members: a " + @($sa | Where-Object { $_ -like 'PoeChatMacro.MainForm |*' }).Count + ", b " + @($sb | Where-Object { $_ -like 'PoeChatMacro.MainForm |*' }).Count
"method bodies compared: " + @($sa | Where-Object { $_ -like '*| il=*' }).Count
"differences: " + $d.Count
$d | Select-Object -First 20 | ForEach-Object { $_.SideIndicator + ' ' + $_.InputObject }
if ($d.Count -eq 0) { exit 0 } else { exit 1 }
