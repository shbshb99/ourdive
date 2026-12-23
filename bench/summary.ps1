# raw_ours.csv and raw_ps.csv -> median and p95 table (Markdown). Median here is the lower middle value; docs/recompute.py averages the two middle values
$all = @(Import-Csv "$PSScriptRoot\raw_ours.csv") + @(Import-Csv "$PSScriptRoot\raw_ps.csv")
function Q($v, [double]$p) { $v[[int][math]::Ceiling($p * $v.Count) - 1] }
'| target | op | method | n | ok | median ms | p95 ms | locked |'
'|---|---|---|---|---|---|---|---|'
$all | Group-Object target, op, method | Sort-Object Name | ForEach-Object {
    $g = $_.Group; $v = @($g | ForEach-Object { [double]$_.ms } | Sort-Object)
    '| {0} | {1} | {2} | {3} | {4} | {5:0} | {6:0} | {7} |' -f $g[0].target, $g[0].op, $g[0].method, $v.Count, @($g | Where-Object ok -eq 'True').Count, (Q $v 0.5), (Q $v 0.95), (($g | ForEach-Object locked | Sort-Object -Unique) -join '/')
}
