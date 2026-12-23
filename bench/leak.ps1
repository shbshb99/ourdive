# No-record check: put, read and press a random marker, then search the files and event log entries changed meanwhile for it.
# The marker is never printed to the screen or this result (printing it would put it in the agent transcript and blur the test).
param([string]$Exe = "$PSScriptRoot\..\bin\ourdive.exe")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\..\test\lib.ps1"
$Mark = 'Q' + [guid]::NewGuid().ToString('N')   # 33 chars
$t0 = (Get-Date).AddSeconds(-2)
# Collect paths changed on all of C: during the test (walking the whole user folder takes over 10 minutes)
Add-Type @'
using System; using System.IO; using System.Collections.Concurrent;
public class Watch {
    public ConcurrentDictionary<string, byte> Seen = new ConcurrentDictionary<string, byte>(); public int Overflow; FileSystemWatcher w;
    public Watch(string root) {
        w = new FileSystemWatcher(root); w.IncludeSubdirectories = true; w.InternalBufferSize = 65536;
        w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime;
        FileSystemEventHandler h = (s, e) => Seen[e.FullPath] = 0; w.Changed += h; w.Created += h;
        w.Renamed += (s, e) => Seen[e.FullPath] = 0; w.Error += (s, e) => Overflow++; w.EnableRaisingEvents = true;
    }
    public void Stop() { w.EnableRaisingEvents = false; }
}
'@
$watch = [Watch]::new('C:\')
$d = Start-Dive $Exe; $null = Call $d 'initialize' @{}
Start-TestChrome "$PSScriptRoot\..\test\page.html"
$cm = Start-Process C:\Windows\System32\charmap.exe -PassThru
$net = 0; $done = @()
try {
    $h = Find-Hwnd $d 'ourdive-test'
    $r = Tool $d 'read' @{ hwnd = $h }
    for ($i = 0; $i -lt 30 -and $r.text -notmatch 'Increase'; $i++) { Start-Sleep -Milliseconds 500; $r = Tool $d 'read' @{ hwnd = $h } }
    $done += 'html set_value failed=' + (Tool $d 'set_value' @{ ref = (Ref $r 'Edit "name field"'); text = $Mark }).err
    $done += 'html click failed=' + (Tool $d 'click' @{ ref = (Ref $r 'Button "Increase"') }).err
    $r2 = Tool $d 'read' @{ hwnd = $h }   # read the marker back from the screen
    $done += 'html read back failed=' + (-not $r2.text.Contains($Mark))
    $x = Tool $d 'real_click' @{ ref = (Ref $r2 'Edit "name field"') }; $done += 'real_click failed=' + $x.err + '(' + $x.text.Split(':')[0] + ')'
    $x = Tool $d 'real_type' @{ text = 'z' + $Mark }; $done += 'real_type failed=' + $x.err + '(' + $x.text.Split(':')[0] + ')'
    $ch = Find-Hwnd $d $CharMapTitle
    $c = Tool $d 'read' @{ hwnd = $ch; max = 20 }
    $done += 'Character Map set_value failed=' + (Tool $d 'set_value' @{ ref = (Ref $c '^e\d+ Edit'); text = $Mark }).err
    $done += 'Character Map read back failed=' + (-not (Tool $d 'read' @{ hwnd = $ch; max = 20 }).text.Contains($Mark))
    $ctrl = Join-Path $env:TEMP ('ourdive_ctrl_' + [guid]::NewGuid().ToString('N') + '.txt')   # control: a file written on purpose must be found
    [IO.File]::WriteAllText($ctrl, $Mark)
    $net = @(Get-NetTCPConnection -OwningProcess $d.Id -ErrorAction SilentlyContinue).Count + @(Get-NetUDPEndpoint -OwningProcess $d.Id -ErrorAction SilentlyContinue).Count
} finally {
    $d.StandardInput.Close(); $null = $d.WaitForExit(3000)
    Stop-Process -Id $cm.Id -Force -ErrorAction SilentlyContinue
    Stop-TestChrome
}
Start-Sleep 3
# Search for the marker as UTF-8 and UTF-16 (decoding as Latin1 maps each byte to one char)
$L1 = [Text.Encoding]::Latin1
$needle = @($L1.GetString([Text.Encoding]::UTF8.GetBytes($Mark)), $L1.GetString([Text.Encoding]::Unicode.GetBytes($Mark)))
function Hit([string]$f) {
    try { $s = $L1.GetString([IO.File]::ReadAllBytes($f)) } catch { return $false }
    foreach ($n in $needle) { if ($s.Contains($n, [StringComparison]::Ordinal)) { return $true } }
    $false
}
$watch.Stop()
$paths = @($watch.Seen.Keys)
# Order matters: each path is counted under the first root that holds it (the test Chrome profile sits inside the temp folder)
$roots = [ordered]@{ 'test Chrome profile (Chrome''s own)' = $ChromeProfile; 'temp folder' = $env:TEMP; 'repository' = (Resolve-Path "$PSScriptRoot\..").Path; 'user folder (other)' = $env:USERPROFILE; 'C:\Windows\Temp' = 'C:\Windows\Temp'; 'rest of C:' = 'C:\' }
"locked: $((& $Exe --check) -replace '.*locked=','')"; $done
"ourdive process connections and open ports: $net"
"file watcher overflows (missed events): $($watch.Overflow)"
$left = [Collections.Generic.HashSet[string]]::new([string[]]$paths, [StringComparer]::OrdinalIgnoreCase)
foreach ($k in $roots.Keys) {
    $mine = @($left | Where-Object { $_.StartsWith($roots[$k].TrimEnd('\') + '\', 'OrdinalIgnoreCase') })
    foreach ($m in $mine) { [void]$left.Remove($m) }
    $files = @($mine | Where-Object { [IO.File]::Exists($_) -and ([IO.FileInfo]$_).Length -lt 200MB })
    $hits = @($files | Where-Object { Hit $_ })
    "$k : changed paths $($mine.Count) (files still present $($files.Count)), files holding the marker $($hits.Count)"
    $hits | Where-Object { $_ -ne $ctrl } | ForEach-Object { "   - $_" }
    if ($hits -contains $ctrl) { "   (1 of these is the control file, which shows the search works; it is included in the count)" }
}
Remove-Item $ctrl -ErrorAction SilentlyContinue
$ev = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application', 'System'; StartTime = $t0 } -ErrorAction SilentlyContinue | Where-Object { $_.Message -and $_.Message.Contains($Mark) })
"event log (Application, System) entries with the marker: $($ev.Count)"
