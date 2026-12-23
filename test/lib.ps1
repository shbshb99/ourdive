# Shared by tests and benchmarks: start ourdive.exe and call it with line-delimited JSON-RPC
$script:rid = 0
function Start-Dive([string]$Exe, [hashtable]$Env = @{}) {
    $si = [Diagnostics.ProcessStartInfo]::new($Exe)
    $si.UseShellExecute = $false; $si.RedirectStandardInput = $true; $si.RedirectStandardOutput = $true; $si.RedirectStandardError = $true
    $si.StandardOutputEncoding = [Text.UTF8Encoding]::new($false); $si.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    foreach ($k in $Env.Keys) { $si.Environment[$k] = $Env[$k] }
    [Diagnostics.Process]::Start($si)
}
function Call($p, [string]$Method, $Params = @{}) {
    $script:rid++
    $p.StandardInput.WriteLine((@{ jsonrpc = '2.0'; id = $script:rid; method = $Method; params = $Params } | ConvertTo-Json -Depth 8 -Compress))
    $p.StandardInput.Flush()
    $p.StandardOutput.ReadLine() | ConvertFrom-Json
}
function Tool($p, [string]$Name, [hashtable]$A = @{}) {
    $r = Call $p 'tools/call' @{ name = $Name; arguments = $A }
    [pscustomobject]@{ err = [bool]$r.result.isError; text = [string]$r.result.content[0].text }
}
# ref (eN) of the first line in a read result that matches the pattern
function Ref([string]$ReadText, [string]$Pattern) {
    $l = @($ReadText -split "`n" | Where-Object { $_ -match $Pattern })[0]
    if ($l -match '^(e\d+) ') { $Matches[1] }
}
# Window titles and labels that Windows and Chrome localize (English and Korean are covered)
$script:CharMapTitle = '^(Character Map|문자표)$'
$script:CharMapSelect = 'Button "(Select|선택)'
$script:OmniboxName = 'Edit "(Address and search bar|주소창 및 검색창)"'
# Start a test Chrome with its own profile in a temp folder
$script:ChromeProfile = Join-Path ([IO.Path]::GetTempPath()) 'ourdive_test_chrome'
function Start-TestChrome([string]$Page) {
    $u = if ($Page -match '^https?://') { $Page } else { "file:///$($Page -replace '\\','/')" }
    Start-Process 'C:\Program Files\Google\Chrome\Application\chrome.exe' "--user-data-dir=`"$script:ChromeProfile`" --no-first-run --no-default-browser-check --force-renderer-accessibility --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --disable-features=CalculateNativeWinOcclusion --new-window $u"
}
function Stop-TestChrome {
    Get-CimInstance Win32_Process -Filter "Name='chrome.exe'" | Where-Object { $_.CommandLine -like "*$script:ChromeProfile*" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
function Find-Hwnd($p, [string]$Filter, [int]$Sec = 20) {
    $t = (Get-Date).AddSeconds($Sec)
    while ((Get-Date) -lt $t) { $r = Tool $p 'windows' @{ filter = $Filter }; if ($r.text -match '(?m)^(\d+) ') { return [long]$Matches[1] }; Start-Sleep -Milliseconds 300 }
}
