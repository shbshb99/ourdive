# Build: embed the hash of this PC and this account and make bin\ourdive.exe. The hash goes only into obj\bind.cs (not committed).
# With -Hash, build with that hash instead (for tests, a build for someone else: bin\ourdive_wrong.exe).
param([string]$Hash = '', [string]$Out = 'ourdive.exe')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
New-Item -ItemType Directory -Force "$root\obj", "$root\bin" | Out-Null
function Compile([string]$h, [string]$exe) {
    [IO.File]::WriteAllText("$root\obj\bind.cs", "static class Bind { public const string H = `"$h`"; }")
    & $csc /nologo /codepage:65001 /optimize+ /platform:x64 /target:exe /out:"$root\bin\$exe" "/r:$fw\WPF\UIAutomationClient.dll" "/r:$fw\WPF\UIAutomationTypes.dll" "/r:$fw\WPF\WindowsBase.dll" /r:System.Web.Extensions.dll "$root\src\ourdive.cs" "$root\obj\bind.cs"
    if ($LASTEXITCODE) { throw "csc failed $LASTEXITCODE" }
}
if (-not $Hash) {
    Compile '' 'fp.exe'
    $Hash = (& "$root\bin\fp.exe" --fingerprint).Trim()
    Remove-Item "$root\bin\fp.exe"
}
Compile $Hash $Out
"built bin\$Out"
