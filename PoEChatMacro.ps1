# PoE Chat Macro - rotate trade channels and post a message.
# PowerShell 5.1 x64 + WinForms. Input via SendInput (scancodes).
#
# Send sequence follows awakened-poe-trade (main/src/shortcuts/text-box.ts:18-50):
#   Enter -> [Ctrl+A] -> Ctrl+V (or typed text) -> Enter -> Escape
# Cyrillic text travels by clipboard, not synthesized keystrokes - that is the
# pattern with evidence behind it; typing mode is kept as a fallback.
#
# Delays follow nidark/Poe-Companion (PoeCompanion.ahk:128,771-776) and awakened-poe-trade.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

if ([IntPtr]::Size -ne 8) {
    [void][System.Windows.Forms.MessageBox]::Show(
        "Requires 64-bit PowerShell (powershell.exe from System32).", 'PoE Chat Macro')
    return
}

Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class PoeInput
{
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr hWnd, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);

    const uint INPUT_KEYBOARD     = 1;
    const uint KEYEVENTF_KEYUP    = 0x0002;
    const uint KEYEVENTF_UNICODE  = 0x0004;
    const uint KEYEVENTF_SCANCODE = 0x0008;

    // Scancodes (set 1). Layout-independent, unlike virtual keys.
    public const ushort SC_ESC   = 0x01;
    public const ushort SC_ENTER = 0x1C;
    public const ushort SC_CTRL  = 0x1D;
    public const ushort SC_SHIFT = 0x2A;
    public const ushort SC_A     = 0x1E;
    public const ushort SC_V     = 0x2F;

    static void Send(INPUT[] inputs)
    {
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        if (sent != inputs.Length)
            throw new InvalidOperationException(
                "SendInput was blocked (sent " + sent + " of " + inputs.Length +
                "). Run this script as Administrator - PoE may run at a higher integrity level.");
    }

    static INPUT Scan(ushort scan, bool up)
    {
        INPUT i = new INPUT();
        i.type = INPUT_KEYBOARD;
        i.ki.wScan = scan;
        i.ki.dwFlags = KEYEVENTF_SCANCODE | (up ? KEYEVENTF_KEYUP : 0);
        return i;
    }

    static INPUT Uni(char c, bool up)
    {
        INPUT i = new INPUT();
        i.type = INPUT_KEYBOARD;
        i.ki.wScan = (ushort)c;
        i.ki.dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0);
        return i;
    }

    public static void Tap(ushort scan)
    {
        Send(new INPUT[] { Scan(scan, false), Scan(scan, true) });
    }

    public static void CtrlTap(ushort scan)
    {
        Send(new INPUT[] {
            Scan(SC_CTRL, false), Scan(scan, false), Scan(scan, true), Scan(SC_CTRL, true)
        });
    }

    // A held physical Shift would turn the line into a modified keypress.
    public static void ReleaseModifiers()
    {
        Send(new INPUT[] { Scan(SC_SHIFT, true), Scan(SC_CTRL, true) });
    }

    public static void TypeText(string s, int charDelayMs)
    {
        foreach (char c in s)
        {
            if (c == '\n' || c == '\r') continue;
            Send(new INPUT[] { Uni(c, false), Uni(c, true) });
            if (charDelayMs > 0) System.Threading.Thread.Sleep(charDelayMs);
        }
    }

    public static string ActiveWindowTitle()
    {
        StringBuilder sb = new StringBuilder(512);
        GetWindowTextW(GetForegroundWindow(), sb, sb.Capacity);
        return sb.ToString();
    }

    // Panic key: Pause/Break (0x13).
    public static bool PanicKeyDown() { return (GetAsyncKeyState(0x13) & 0x8000) != 0; }
}
"@

# ---------------- config ----------------

$script:ConfigPath = Join-Path $PSScriptRoot 'poe-chat-macro.json'

$script:DefaultConfig = [ordered]@{
    Message         = '$WTS  Испытания схемы 4 этаж / 8 очков восхождения / 3div // ОПЛАТА ПОСЛЕ — СКАМ ГИЛЬД-РЕПОРТ'
    Steps           = "/trade {t}|1000`r`n{msg}|2500"
    MaxTrade        = 10
    TradeStart      = 1
    CycleDelayMs    = 2500
    JitterMs        = 150
    CharDelayMs     = 8
    OpenChatDelay   = 130
    PreSendDelay    = 130
    UseClipboard    = $true
    ClearChatBox    = $true
    CloseChatAfter  = $true
    Counter         = 1
    CounterStep     = 1
    OnlyWhenFocused = $true
    WindowTitle     = 'Path of Exile'
    ManualMode      = $false
}

function Read-Config {
    if (Test-Path $script:ConfigPath) {
        try {
            $raw = Get-Content -Raw -Encoding UTF8 $script:ConfigPath | ConvertFrom-Json
            $c = [ordered]@{}
            foreach ($k in $script:DefaultConfig.Keys) {
                $c[$k] = if ($raw.PSObject.Properties[$k]) { $raw.$k } else { $script:DefaultConfig[$k] }
            }
            return $c
        } catch {
            [void][System.Windows.Forms.MessageBox]::Show(
                "Config unreadable, using defaults:`r`n$($_.Exception.Message)", 'PoE Chat Macro')
        }
    }
    $c = [ordered]@{}
    foreach ($k in $script:DefaultConfig.Keys) { $c[$k] = $script:DefaultConfig[$k] }
    return $c
}

$cfg = Read-Config

$script:IsAdmin = ([Security.Principal.WindowsPrincipal] `
    [Security.Principal.WindowsIdentity]::GetCurrent()
    ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

# ---------------- runtime state ----------------

$script:Running    = $false
$script:StepIndex  = 0
$script:Steps      = @()
$script:TradeNum   = 1
$script:Counter    = 1
$script:CyclesDone = 0
$script:SentTotal  = 0
$script:Rng        = New-Object System.Random 12345

function Parse-Steps([string]$text) {
    $out = New-Object System.Collections.ArrayList
    foreach ($line in ($text -split "`r?`n")) {
        $l = $line.Trim()
        if ($l -eq '' -or $l.StartsWith('#')) { continue }
        $delay = 1000
        $body  = $l
        $idx = $l.LastIndexOf('|')
        if ($idx -ge 0) {
            $n = 0
            if ([int]::TryParse($l.Substring($idx + 1).Trim(), [ref]$n)) {
                $body  = $l.Substring(0, $idx)
                $delay = [Math]::Max(0, $n)
            }
        }
        if ($body -ne '') { [void]$out.Add([pscustomobject]@{ Text = $body; Delay = $delay }) }
    }
    return @($out.ToArray())
}

function Expand-Template([string]$t) {
    # Literal replacements only - the payload must never be treated as regex.
    $t = $t.Replace('{msg}', ($txtMessage.Text -replace "`r?`n", ' ').Trim())
    $t = $t.Replace('{t}',   [string]$script:TradeNum)
    $t = $t.Replace('{n}',   [string]$script:Counter)
    $t = $t.Replace('{max}', [string][int]$numMaxTrade.Value)
    return $t
}

function Get-Jitter {
    $j = [int]$numJitter.Value
    if ($j -le 0) { return 0 }
    return $script:Rng.Next(0, $j + 1)
}

# ---------------- GUI ----------------

$form               = New-Object System.Windows.Forms.Form
$form.Text          = 'PoE Chat Macro'
$form.Size          = New-Object System.Drawing.Size(665, 570)
$form.StartPosition = 'CenterScreen'
$form.TopMost       = $true

$tabs          = New-Object System.Windows.Forms.TabControl
$tabs.Dock     = 'Fill'
$tabBasic      = New-Object System.Windows.Forms.TabPage
$tabBasic.Text = 'Basic'
$tabAdv        = New-Object System.Windows.Forms.TabPage
$tabAdv.Text   = 'Advanced'
$tabs.TabPages.AddRange(@($tabBasic, $tabAdv))

# --- Basic ---
$lblMsg          = New-Object System.Windows.Forms.Label
$lblMsg.Text     = 'Message to post. Placeholders: {t} = trade channel, {n} = counter'
$lblMsg.Location = New-Object System.Drawing.Point(12, 12)
$lblMsg.AutoSize = $true

$txtMessage            = New-Object System.Windows.Forms.TextBox
$txtMessage.Multiline  = $true
$txtMessage.ScrollBars = 'Vertical'
$txtMessage.Location   = New-Object System.Drawing.Point(12, 34)
$txtMessage.Size       = New-Object System.Drawing.Size(615, 120)
$txtMessage.Font       = New-Object System.Drawing.Font('Consolas', 9)
$txtMessage.Text       = [string]$cfg.Message

$lblHint           = New-Object System.Windows.Forms.Label
$lblHint.Text      = 'Keep the leading $ - it is the trade-chat tag, so the line lands in trade whatever tab is active.'
$lblHint.Location  = New-Object System.Drawing.Point(12, 158)
$lblHint.Size      = New-Object System.Drawing.Size(615, 18)
$lblHint.ForeColor = [System.Drawing.Color]::DimGray

$lblMax          = New-Object System.Windows.Forms.Label
$lblMax.Text     = 'Max trade channel:'
$lblMax.Location = New-Object System.Drawing.Point(12, 188)
$lblMax.AutoSize = $true

$numMaxTrade          = New-Object System.Windows.Forms.NumericUpDown
$numMaxTrade.Location = New-Object System.Drawing.Point(170, 186)
$numMaxTrade.Size     = New-Object System.Drawing.Size(70, 22)
$numMaxTrade.Minimum  = 1
$numMaxTrade.Maximum  = 999
$numMaxTrade.Value    = [int]$cfg.MaxTrade

$lblFrom          = New-Object System.Windows.Forms.Label
$lblFrom.Text     = 'Start at channel:'
$lblFrom.Location = New-Object System.Drawing.Point(280, 188)
$lblFrom.AutoSize = $true

$numTradeStart          = New-Object System.Windows.Forms.NumericUpDown
$numTradeStart.Location = New-Object System.Drawing.Point(400, 186)
$numTradeStart.Size     = New-Object System.Drawing.Size(70, 22)
$numTradeStart.Minimum  = 1
$numTradeStart.Maximum  = 999
$numTradeStart.Value    = [int]$cfg.TradeStart

$lblCycle          = New-Object System.Windows.Forms.Label
$lblCycle.Text     = 'Delay between channels (ms):'
$lblCycle.Location = New-Object System.Drawing.Point(12, 224)
$lblCycle.AutoSize = $true

$numCycle           = New-Object System.Windows.Forms.NumericUpDown
$numCycle.Location  = New-Object System.Drawing.Point(230, 222)
$numCycle.Size      = New-Object System.Drawing.Size(90, 22)
$numCycle.Minimum   = 0
$numCycle.Maximum   = 600000
$numCycle.Increment = 500
$numCycle.Value     = [int]$cfg.CycleDelayMs

$chkManual          = New-Object System.Windows.Forms.CheckBox
$chkManual.Text     = 'Manual mode: F8 posts ONE cycle, then advances the channel (no timer)'
$chkManual.Location = New-Object System.Drawing.Point(12, 254)
$chkManual.Size     = New-Object System.Drawing.Size(615, 22)
$chkManual.Checked  = [bool]$cfg.ManualMode

$btnStart          = New-Object System.Windows.Forms.Button
$btnStart.Text     = 'START (F8)'
$btnStart.Location = New-Object System.Drawing.Point(12, 284)
$btnStart.Size     = New-Object System.Drawing.Size(150, 42)

$btnStop          = New-Object System.Windows.Forms.Button
$btnStop.Text     = 'STOP (F9 / Pause)'
$btnStop.Location = New-Object System.Drawing.Point(172, 284)
$btnStop.Size     = New-Object System.Drawing.Size(150, 42)
$btnStop.Enabled  = $false

$btnReset          = New-Object System.Windows.Forms.Button
$btnReset.Text     = 'Reset counters'
$btnReset.Location = New-Object System.Drawing.Point(332, 284)
$btnReset.Size     = New-Object System.Drawing.Size(140, 42)

$btnSave          = New-Object System.Windows.Forms.Button
$btnSave.Text     = 'Save settings'
$btnSave.Location = New-Object System.Drawing.Point(482, 284)
$btnSave.Size     = New-Object System.Drawing.Size(145, 42)

$lblStatus          = New-Object System.Windows.Forms.Label
$lblStatus.Location = New-Object System.Drawing.Point(12, 336)
$lblStatus.Size     = New-Object System.Drawing.Size(615, 50)
$lblStatus.Font     = New-Object System.Drawing.Font('Consolas', 9)

$lblWarn           = New-Object System.Windows.Forms.Label
$lblWarn.Location  = New-Object System.Drawing.Point(12, 392)
$lblWarn.Size      = New-Object System.Drawing.Size(615, 80)
$lblWarn.ForeColor = [System.Drawing.Color]::DimGray
$lblWarn.Text      = @'
Tips: run as Administrator, or keystrokes may silently not reach the game. Keep the channel
delay at 2000 ms or more - the client disconnects on "Too many actions" if you post faster.
Pause/Break is a panic stop that works even while the game has focus.
'@

$tabBasic.Controls.AddRange(@(
    $lblMsg, $txtMessage, $lblHint, $lblMax, $numMaxTrade, $lblFrom, $numTradeStart,
    $lblCycle, $numCycle, $chkManual, $btnStart, $btnStop, $btnReset, $btnSave,
    $lblStatus, $lblWarn
))

# --- Advanced ---
$lblSteps          = New-Object System.Windows.Forms.Label
$lblSteps.Location = New-Object System.Drawing.Point(12, 10)
$lblSteps.Size     = New-Object System.Drawing.Size(620, 62)
$lblSteps.Text     = @'
Cycle steps - one line per chat message:   text|delay_ms
Placeholders: {msg} = message from Basic, {t} = current trade channel (+1 per cycle),
{n} = free counter (+step per cycle), {max} = max channel. A line starting with # is a comment.
'@

$txtSteps            = New-Object System.Windows.Forms.TextBox
$txtSteps.Multiline  = $true
$txtSteps.ScrollBars = 'Vertical'
$txtSteps.Location   = New-Object System.Drawing.Point(12, 74)
$txtSteps.Size       = New-Object System.Drawing.Size(615, 110)
$txtSteps.Font       = New-Object System.Drawing.Font('Consolas', 9)
$txtSteps.Text       = [string]$cfg.Steps

$script:AdvY = 194
function Add-NumRow([string]$label, $min, $max, $val, $inc) {
    $l = New-Object System.Windows.Forms.Label
    $l.Text     = $label
    $l.Location = New-Object System.Drawing.Point(12, ($script:AdvY + 3))
    $l.AutoSize = $true
    $n = New-Object System.Windows.Forms.NumericUpDown
    $n.Location  = New-Object System.Drawing.Point(330, $script:AdvY)
    $n.Size      = New-Object System.Drawing.Size(100, 22)
    $n.Minimum   = $min
    $n.Maximum   = $max
    $n.Increment = $inc
    $n.Value     = $val
    $tabAdv.Controls.AddRange(@($l, $n))
    $script:AdvY += 28
    return $n
}

$numOpenDelay   = Add-NumRow 'Delay after opening chat (ms):'         0 5000 ([int]$cfg.OpenChatDelay) 10
$numPreSend     = Add-NumRow 'Delay before pressing Enter (ms):'      0 5000 ([int]$cfg.PreSendDelay) 10
$numJitter      = Add-NumRow 'Random jitter added to each wait (ms):' 0 2000 ([int]$cfg.JitterMs) 10
$numCharDelay   = Add-NumRow 'Typing mode: per-character delay (ms):' 0 200 ([int]$cfg.CharDelayMs) 1
$numCounter     = Add-NumRow 'Counter {n} - start value:'             -99999 99999 ([int]$cfg.Counter) 1
$numCounterStep = Add-NumRow 'Counter {n} - step per cycle:'          -999 999 ([int]$cfg.CounterStep) 1

$chkClipboard          = New-Object System.Windows.Forms.CheckBox
$chkClipboard.Text     = 'Send text via clipboard + Ctrl+V (recommended; needed for Cyrillic)'
$chkClipboard.Location = New-Object System.Drawing.Point(12, $script:AdvY)
$chkClipboard.Size     = New-Object System.Drawing.Size(615, 22)
$chkClipboard.Checked  = [bool]$cfg.UseClipboard
$script:AdvY += 26

$chkClear          = New-Object System.Windows.Forms.CheckBox
$chkClear.Text     = 'Ctrl+A before typing (clears text the chat box kept from last time)'
$chkClear.Location = New-Object System.Drawing.Point(12, $script:AdvY)
$chkClear.Size     = New-Object System.Drawing.Size(615, 22)
$chkClear.Checked  = [bool]$cfg.ClearChatBox
$script:AdvY += 26

$chkClose          = New-Object System.Windows.Forms.CheckBox
$chkClose.Text     = 'Press Escape after sending (leave the chat box closed)'
$chkClose.Location = New-Object System.Drawing.Point(12, $script:AdvY)
$chkClose.Size     = New-Object System.Drawing.Size(615, 22)
$chkClose.Checked  = [bool]$cfg.CloseChatAfter
$script:AdvY += 26

$chkFocus          = New-Object System.Windows.Forms.CheckBox
$chkFocus.Text     = 'Only send while this window is active:'
$chkFocus.Location = New-Object System.Drawing.Point(12, ($script:AdvY + 2))
$chkFocus.Size     = New-Object System.Drawing.Size(300, 22)
$chkFocus.Checked  = [bool]$cfg.OnlyWhenFocused

$txtWindow          = New-Object System.Windows.Forms.TextBox
$txtWindow.Location = New-Object System.Drawing.Point(330, $script:AdvY)
$txtWindow.Size     = New-Object System.Drawing.Size(200, 22)
$txtWindow.Text     = [string]$cfg.WindowTitle

$tabAdv.Controls.AddRange(@($lblSteps, $txtSteps, $chkClipboard, $chkClear, $chkClose, $chkFocus, $txtWindow))
$form.Controls.Add($tabs)

# ---------------- engine ----------------

$timer          = New-Object System.Windows.Forms.Timer
$timer.Interval = 500

function Update-Status([string]$extra) {
    $state = if ($script:Running) { 'RUN' } elseif ($chkManual.Checked) { 'MANUAL' } else { 'STOP' }
    $adm   = if ($script:IsAdmin) { '' } else { '  [not admin - input may not reach PoE]' }
    $lblStatus.Text = ("[{0}] trade={1}  n={2}  cycles={3}  sent={4}{5}`r`n{6}" -f `
        $state, $script:TradeNum, $script:Counter, $script:CyclesDone, $script:SentTotal, $adm, $extra)
}

function Send-ChatLine([string]$text) {
    [PoeInput]::ReleaseModifiers()
    [PoeInput]::Tap([PoeInput]::SC_ENTER)                     # open chat
    Start-Sleep -Milliseconds ([int]$numOpenDelay.Value + (Get-Jitter))

    if ($chkClear.Checked) { [PoeInput]::CtrlTap([PoeInput]::SC_A) }

    if ($chkClipboard.Checked) {
        $saved = $null
        try {
            if ([System.Windows.Forms.Clipboard]::ContainsText()) {
                $saved = [System.Windows.Forms.Clipboard]::GetText()
            }
        } catch { }
        [System.Windows.Forms.Clipboard]::SetText($text)
        Start-Sleep -Milliseconds 40
        [PoeInput]::CtrlTap([PoeInput]::SC_V)
        Start-Sleep -Milliseconds 120          # PoE must read the clipboard inside this window
        try { if ($null -ne $saved) { [System.Windows.Forms.Clipboard]::SetText($saved) } } catch { }
    } else {
        [PoeInput]::TypeText($text, [int]$numCharDelay.Value)
    }

    Start-Sleep -Milliseconds ([int]$numPreSend.Value + (Get-Jitter))
    [PoeInput]::Tap([PoeInput]::SC_ENTER)                     # send
    if ($chkClose.Checked) {
        Start-Sleep -Milliseconds 60
        [PoeInput]::Tap([PoeInput]::SC_ESC)
    }
}

function Test-GameFocused {
    if (-not $chkFocus.Checked) { return $true }
    $want = $txtWindow.Text.Trim()
    if ($want -eq '') { return $true }
    return ([PoeInput]::ActiveWindowTitle() -like "*$want*")
}

function Invoke-OneStep {
    $step = $script:Steps[$script:StepIndex]
    $text = Expand-Template $step.Text
    Send-ChatLine $text
    $script:SentTotal++
    Update-Status ('-> ' + $text)

    $script:StepIndex++
    $wrapped = $false
    if ($script:StepIndex -ge $script:Steps.Count) {
        $script:StepIndex = 0
        $script:CyclesDone++
        $script:Counter += [int]$numCounterStep.Value
        $script:TradeNum++
        if ($script:TradeNum -gt [int]$numMaxTrade.Value) { $script:TradeNum = [int]$numTradeStart.Value }
        $wrapped = $true
    }
    return $wrapped
}

function Initialize-Run {
    $script:Steps = Parse-Steps $txtSteps.Text
    if ($script:Steps.Count -eq 0) {
        [void][System.Windows.Forms.MessageBox]::Show('No steps defined on the Advanced tab.', 'PoE Chat Macro')
        return $false
    }
    if ($txtMessage.Text.Trim() -eq '' -and $txtSteps.Text -like '*{msg}*') {
        [void][System.Windows.Forms.MessageBox]::Show('Message is empty.', 'PoE Chat Macro')
        return $false
    }
    return $true
}

function Start-Macro {
    if (-not (Initialize-Run)) { return }
    $script:StepIndex = 0
    $script:TradeNum  = [int]$numTradeStart.Value
    $script:Counter   = [int]$numCounter.Value
    $script:Running   = $true
    $btnStart.Enabled = $false
    $btnStop.Enabled  = $true
    $timer.Interval   = 700
    $timer.Start()
    Update-Status 'Starting...'
}

function Stop-Macro {
    $script:Running = $false
    $timer.Stop()
    $btnStart.Enabled = $true
    $btnStop.Enabled  = $false
    Update-Status 'Stopped.'
}

# Manual mode: one hotkey press = one full cycle (join channel + post), then advance.
function Invoke-ManualCycle {
    if (-not (Initialize-Run)) { return }
    if (-not (Test-GameFocused)) {
        Update-Status 'PoE is not the active window - nothing sent.'
        return
    }
    try {
        $script:StepIndex = 0
        do { $wrapped = Invoke-OneStep } while (-not $wrapped)
    } catch {
        Update-Status "Send failed: $($_.Exception.Message)"
    }
}

$timer.Add_Tick({
    if (-not $script:Running) { return }

    if ([PoeInput]::PanicKeyDown()) { Stop-Macro; Update-Status 'Panic key pressed.'; return }

    if (-not (Test-GameFocused)) {
        $timer.Interval = 1000
        Update-Status ("Waiting for '{0}' (active: '{1}')" -f $txtWindow.Text.Trim(), [PoeInput]::ActiveWindowTitle())
        return
    }

    try {
        $wrapped = Invoke-OneStep
    } catch {
        Stop-Macro
        [void][System.Windows.Forms.MessageBox]::Show("Send failed: $($_.Exception.Message)", 'PoE Chat Macro')
        return
    }

    $wait = if ($wrapped) { [int]$numCycle.Value } else { [int]$script:Steps[$script:StepIndex].Delay }
    $timer.Interval = [Math]::Max(1, $wait + (Get-Jitter))
})

$btnStart.Add_Click({ if ($chkManual.Checked) { Invoke-ManualCycle } else { Start-Macro } })
$btnStop.Add_Click({ Stop-Macro })
$btnReset.Add_Click({
    $script:TradeNum   = [int]$numTradeStart.Value
    $script:Counter    = [int]$numCounter.Value
    $script:CyclesDone = 0
    $script:SentTotal  = 0
    Update-Status 'Counters reset.'
})
$btnSave.Add_Click({
    $new = [ordered]@{
        Message         = $txtMessage.Text
        Steps           = $txtSteps.Text
        MaxTrade        = [int]$numMaxTrade.Value
        TradeStart      = [int]$numTradeStart.Value
        CycleDelayMs    = [int]$numCycle.Value
        JitterMs        = [int]$numJitter.Value
        CharDelayMs     = [int]$numCharDelay.Value
        OpenChatDelay   = [int]$numOpenDelay.Value
        PreSendDelay    = [int]$numPreSend.Value
        UseClipboard    = [bool]$chkClipboard.Checked
        ClearChatBox    = [bool]$chkClear.Checked
        CloseChatAfter  = [bool]$chkClose.Checked
        Counter         = [int]$numCounter.Value
        CounterStep     = [int]$numCounterStep.Value
        OnlyWhenFocused = [bool]$chkFocus.Checked
        WindowTitle     = $txtWindow.Text
        ManualMode      = [bool]$chkManual.Checked
    }
    try {
        ([pscustomobject]$new | ConvertTo-Json -Depth 4) | Set-Content -Encoding UTF8 $script:ConfigPath
        Update-Status "Saved: $script:ConfigPath"
    } catch {
        Update-Status "Could not save config: $($_.Exception.Message)"
    }
})

# ---------------- global hotkeys F8 / F9 ----------------

Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class HotkeyWindow : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public event EventHandler StartPressed;
    public event EventHandler StopPressed;
    public bool StartRegistered;
    public bool StopRegistered;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams());
        StartRegistered = RegisterHotKey(Handle, 1, 0, 0x77); // F8
        StopRegistered  = RegisterHotKey(Handle, 2, 0, 0x78); // F9
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312)
        {
            int id = m.WParam.ToInt32();
            if (id == 1 && StartPressed != null) StartPressed(this, EventArgs.Empty);
            if (id == 2 && StopPressed  != null) StopPressed(this, EventArgs.Empty);
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterHotKey(Handle, 1);
        UnregisterHotKey(Handle, 2);
        DestroyHandle();
    }
}
"@ -ReferencedAssemblies System.Windows.Forms, System.Drawing

$hk = New-Object HotkeyWindow
$hk.Add_StartPressed({
    if ($chkManual.Checked)      { Invoke-ManualCycle }
    elseif ($script:Running)     { Stop-Macro }
    else                         { Start-Macro }
})
$hk.Add_StopPressed({ Stop-Macro })

$form.Add_FormClosing({
    Stop-Macro
    $hk.Dispose()
})

$hkNote = if ($hk.StartRegistered -and $hk.StopRegistered) {
    'Hotkeys F8 / F9 registered. Pause key = panic stop.'
} else {
    'WARNING: F8/F9 are taken by another app - use the buttons.'
}
Update-Status $hkNote

[void]$form.ShowDialog()
