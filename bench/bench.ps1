# Benchmark: ourdive (started once, called repeatedly) vs ps (a new PowerShell for every call). Raw data goes to raw_<method>.csv
param([ValidateSet('ours', 'ps')][string]$Method = 'ours', [int]$N = 50, [int]$From = 1, [string[]]$Only = @('html', 'charmap'), [string[]]$Ops = @('read', 'click', 'set'), [string]$Exe = "$PSScriptRoot\..\bin\ourdive.exe")
$ErrorActionPreference = 'Stop'
$Only = $Only -split ','; $Ops = $Ops -split ','   # pwsh -File passes a,b as one string
. "$PSScriptRoot\..\test\lib.ps1"
$d = Start-Dive $Exe; $null = Call $d 'initialize' @{}
Start-TestChrome "$PSScriptRoot\..\test\page.html"
$cm = Start-Process C:\Windows\System32\charmap.exe -PassThru
$rows = [Collections.Generic.List[object]]::new()
$csv = "$PSScriptRoot\raw_$Method.csv"
$locked = (& $Exe --check) -match 'locked=True'
try {
    $h = Find-Hwnd $d 'ourdive-test'; $ch = Find-Hwnd $d $CharMapTitle
    $r = Tool $d 'read' @{ hwnd = $h }
    for ($i = 0; $i -lt 30 -and $r.text -notmatch 'Increase'; $i++) { Start-Sleep -Milliseconds 500; $r = Tool $d 'read' @{ hwnd = $h } }
    # Targets: name, window title (for ps), hwnd, button id, field id, button/field line patterns
    $targets = @(
        @{ name = 'html'; title = '^ourdive-test'; hwnd = $h; btn = 'inc'; edit = 'name'; bpat = 'Button "Increase"'; epat = 'Edit "name field"'; max = 400 },
        @{ name = 'charmap'; title = $CharMapTitle; hwnd = $ch; btn = '103'; edit = '104'; bpat = $CharMapSelect; epat = '^e\d+ Edit'; max = 400 })
    foreach ($t in ($targets | Where-Object { $Only -contains $_.name })) {
        foreach ($op in $Ops) {
            if ($Method -eq 'ours') { $rr = Tool $d 'read' @{ hwnd = $t.hwnd; max = $t.max } }
            for ($i = $From; $i -lt $From + $N; $i++) {
                $txt = 'b' + $i
                $sw = [Diagnostics.Stopwatch]::StartNew()
                if ($Method -eq 'ours') {
                    $res = switch ($op) {
                        'read' { Tool $d 'read' @{ hwnd = $t.hwnd; max = $t.max } }
                        'click' { Tool $d 'click' @{ ref = (Ref $rr $t.bpat) } }
                        'set' { Tool $d 'set_value' @{ ref = (Ref $rr $t.epat); text = $txt } }
                    }
                    $ok = -not $res.err
                    if ($op -eq 'read') { $rr = $res.text }   # read assigns new refs
                } else {
                    $out = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\ps_call.ps1" -Title $t.title -Op $op -Id $(if ($op -eq 'click') { $t.btn } else { $t.edit }) -Text $txt
                    $ok = $LASTEXITCODE -eq 0
                }
                $sw.Stop()
                $row = [pscustomobject]@{ method = $Method; target = $t.name; op = $op; i = $i; ms = [math]::Round($sw.Elapsed.TotalMilliseconds, 1); ok = $ok; locked = $locked; note = $(if ($ok) { '' } elseif ($Method -eq 'ours') { $res.text.Substring(0, [math]::Min(80, $res.text.Length)) } else { [string]$out }) }
                $rows.Add($row); $row | Export-Csv $csv -Encoding utf8 -Append   # one row at a time so raw data survives an interrupted run
            }
        }
    }
} finally {
    $d.StandardInput.Close(); $null = $d.WaitForExit(3000)
    Stop-Process -Id $cm.Id -Force -ErrorAction SilentlyContinue
    Stop-TestChrome
}
$rows | Group-Object target, op | ForEach-Object {
    $v = @($_.Group | ForEach-Object ms | Sort-Object)
    '{0} {1}: n={2} ok={3} median={4}ms p95={5}ms' -f $Method, $_.Name, $v.Count, @($_.Group | Where-Object ok).Count, $v[[int][math]::Floor(($v.Count - 1) / 2)], $v[[int][math]::Ceiling(0.95 * $v.Count) - 1]
}
