# ourdive tests. Starts only a test Chrome (own profile), Character Map and a local http server, and stops only those by PID at the end.
param([string]$Exe = "$PSScriptRoot\..\bin\ourdive.exe", [string]$WrongExe = "$PSScriptRoot\..\bin\ourdive_wrong.exe")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib.ps1"
$script:fail = 0
function Check([string]$Name, $Cond, [string]$Why = '') { if ($Cond) { "ok   $Name" } else { "FAIL $Name $Why"; $script:fail++ } }

# 1) A build made with another PC/account hash exits at once
$w = Start-Process $WrongExe -PassThru -NoNewWindow -RedirectStandardError NUL -RedirectStandardInput "$PSScriptRoot\page.html"
Check 'build for another owner exits at once (code 3)' ($w.WaitForExit(5000) -and $w.ExitCode -eq 3) "exit=$($w.ExitCode)"

# 2) Lock detection catches the lock screen (LockApp in front)
Add-Type 'using System;using System.Runtime.InteropServices;public class FgT{[DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();[DllImport("user32.dll")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);}'
$fp = 0; [void][FgT]::GetWindowThreadProcessId([FgT]::GetForegroundWindow(), [ref]$fp)
$lockApp = $fp -and (Get-Process -Id $fp -ErrorAction SilentlyContinue).ProcessName -in 'LockApp', 'LogonUI'
if ($lockApp) { Check 'lock screen gives locked=True' ((& $Exe --check) -match 'locked=True') }

$tmp = Join-Path $PSScriptRoot '..\bench\fake_secret'   # fake secrets only
New-Item -ItemType Directory -Force $tmp | Out-Null
function Fake([string]$Head) { $Head + [guid]::NewGuid().ToString('N').Substring(0, 12) }
$fake = Fake 'FAKE-'; $plain = Fake ''; $fx = Fake 'X'
# Secret files: first line the value, second line where it may go
$sec = @{ demo = "$fake`nhost: 127.0.0.1"; plain = "$plain`nhost: 127.0.0.1"; nobind = $fx; short = "abc`nhost: 127.0.0.1"
    other = "$fx`nhost: bank.example"; exe = "$fx`nexe: chrome"; exe2 = "$fx`nexe: notepad.exe" }
foreach ($k in $sec.Keys) { [IO.File]::WriteAllText("$tmp\$k.txt", $sec[$k]) }
$sd = @{ OURDIVE_SECRET_DIR = (Resolve-Path $tmp).Path }
$p = Start-Dive $Exe $sd
$lk = Start-Dive $Exe @{ OURDIVE_TEST_LOCKED = '1' }
$wa = Start-Dive $Exe @{ OURDIVE_TEST_W32 = 'after' }    # simulate a delegate error after the press
$wb = Start-Dive $Exe @{ OURDIVE_TEST_W32 = 'before' }   # simulate a delegate error before the press
# http server for the address check (127.0.0.1 only). Only the PID started here is stopped
$py = @(Get-Command python -CommandType Application)[0].Source
$srv = Start-Process $py "-I -m http.server 8734 --bind 127.0.0.1 --directory `"$PSScriptRoot`"" -PassThru -NoNewWindow -RedirectStandardOutput "$tmp\http.out" -RedirectStandardError "$tmp\http.err"
Start-Sleep 1
Start-TestChrome "http://127.0.0.1:8734/page.html?v=$([guid]::NewGuid().ToString('N'))"   # query string: keep the test Chrome from serving an old page.html from cache
$np = $null
$st = & $Exe --selftest
Check 'address check self-test (spoofed hosts, hidden https)' ($LASTEXITCODE -eq 0 -and $st -match '^selftest ok') ($st -join ' / ')
function EditVal($q, $hw) { if ((Tool $q 'read' @{ hwnd = $hw; max = 20 }).text -match '(?m)^e\d+ Edit "[^"]*"(?: #\S+)? = "([^"]*)"') { $Matches[1].TrimEnd("`r") } else { '' } }
try {
    $init = Call $p 'initialize' @{ protocolVersion = '2025-06-18'; capabilities = @{}; clientInfo = @{ name = 't'; version = '0' } }
    Check 'initialize' ($init.result.serverInfo.name -eq 'ourdive')
    $p.StandardInput.WriteLine('null'); $p.StandardInput.Flush()
    $pe = $p.StandardOutput.ReadLine()
    Start-Sleep -Milliseconds 300
    Check 'a line of null does not kill it' ($pe -match 'parse error' -and -not $p.HasExited) "$pe exited=$($p.HasExited)"
    $tl = Call $p 'tools/list'
    $names = @($tl.result.tools | ForEach-Object name)
    Check '9 tools' ($names.Count -eq 9) ($names -join ',')

    $h = Find-Hwnd $p 'ourdive-test'
    Check 'test window found' $h
    $r = Tool $p 'read' @{ hwnd = $h }
    for ($i = 0; $i -lt 30 -and $r.text -notmatch 'Increase'; $i++) { Start-Sleep -Milliseconds 500; $r = Tool $p 'read' @{ hwnd = $h } }
    Check 'read: button, field, list, password' ($r.text -match 'Button "Increase"' -and $r.text -match 'Edit "name field"' -and $r.text -match 'ComboBox' -and $r.text -match 'password field')

    $c = Tool $p 'click' @{ ref = (Ref $r 'Button "Increase"') }
    Check 'click: before/after check' (-not $c.err -and $c.text -match 'count: 1') $c.text

    $rnd = 'R' + [guid]::NewGuid().ToString('N').Substring(0, 12)
    $s = Tool $p 'set_value' @{ ref = (Ref $r 'Edit "name field"'); text = $rnd }
    Check 'set_value: confirmed by reading back' (-not $s.err -and $s.text -match 'confirmed' -and $s.text -notmatch $rnd) $s.text

    $o = Tool $p 'select' @{ ref = (Ref $r 'ComboBox'); option = 'pear' }
    Check 'select: pick and confirm' (-not $o.err) $o.text
    $o2 = Tool $p 'select' @{ ref = (Ref $r 'ComboBox'); option = 'nofruit' }
    Check 'select: missing option fails' $o2.err

    $k = Tool $p 'click' @{ ref = (Ref $r 'CheckBox') }
    Check 'click: check box' (-not $k.err) $k.text

    $ps = Tool $p 'put_secret' @{ ref = (Ref $r '"password field"'); name = 'demo' }
    Check 'put_secret: returns only the length' (-not $ps.err -and $ps.text -match "$($fake.Length) chars" -and $ps.text -notmatch $fake) $ps.text
    $bad = Tool $p 'put_secret' @{ ref = (Ref $r '"password field"'); name = '..\x' }
    Check 'put_secret: odd name refused' $bad.err
    $r2 = Tool $p 'read' @{ hwnd = $h }
    Check 'read: password value not read' ($r2.text -notmatch $fake -and $r2.text -match [regex]::Escape($rnd))

    # Target binding
    foreach ($n in 'nobind', 'short', 'other', 'exe2') {
        $x = Tool $p 'put_secret' @{ ref = (Ref $r2 '"password field"'); name = $n }
        Check "put_secret: $n refused" ($x.err -and $x.text -notmatch $fx) $x.text
    }
    $x = Tool $p 'put_secret' @{ ref = (Ref $r2 '"password field"'); name = 'exe' }
    Check 'put_secret: matching exe is put' (-not $x.err) $x.text
    $x = Tool $p 'put_secret' @{ ref = (Ref $r2 "$OmniboxName #view"); name = 'demo' }
    Check 'put_secret: not into the real address bar' $x.err $x.text
    Check 'read: fake address bar sits inside the document' ($r2.text -match 'Edit "Address and search bar" #fake = ')

    # Secret coming back out: after putting it in a plain field, masked in read, click and error text
    $x = Tool $p 'put_secret' @{ ref = (Ref $r2 'Edit "name field"'); name = 'plain' }
    Check 'put_secret: plain field put' (-not $x.err) $x.text
    $r3 = Tool $p 'read' @{ hwnd = $h }
    Check 'read: secret in plain field masked' ($r3.text -notmatch $plain -and $r3.text -match '\[masked\]') $r3.text
    $x = Tool $p 'click' @{ ref = (Ref $r3 'Button "Copy"') }
    Check 'click: masked in the change (before the 200-char cut)' (-not $x.err -and $x.text -notmatch $plain.Substring(0, 5) -and $x.text -match 'masked') $x.text
    $x = Tool $p 'windows' @{ filter = "($plain" }
    Check 'masked in error text too' ($x.err -and $x.text -notmatch $plain -and $x.text -match 'masked') $x.text
    $x = Tool $p 'click' @{ ref = (Ref $r3 'Button "No-op"') }
    Check 'click: no change says do not just press again' ($x.err -and $x.text -match 'It may already have been pressed: read to check before pressing again') $x.text

    # key: move focus, then send the key as window messages (Home and Down work on a closed list box)
    $kr = Tool $p 'read' @{ hwnd = $h }
    $kh = Tool $p 'key' @{ hwnd = $h; name = 'Home'; ref = (Ref $kr 'ComboBox') }
    Start-Sleep -Milliseconds 300
    Check 'key: move focus, Home' (-not $kh.err -and (Tool $p 'read' @{ hwnd = $h }).text -match 'ComboBox "fruit"[^\n]*= "apple"') $kh.text
    $kd = Tool $p 'key' @{ hwnd = $h; name = 'down' }; $null = Tool $p 'key' @{ hwnd = $h; name = 'Down' }
    Start-Sleep -Milliseconds 300
    Check 'key: Down twice (name not case sensitive)' (-not $kd.err -and (Tool $p 'read' @{ hwnd = $h }).text -match 'ComboBox "fruit"[^\n]*= "persimmon"') $kd.text
    $kx = Tool $p 'key' @{ hwnd = $h; name = 'a' }
    Check 'key: character key refused' ($kx.err -and $kx.text -match 'cannot send that key') $kx.text
    $kw = Tool $p 'key' @{ hwnd = 12345; name = 'Enter' }
    Check 'key: refused if not the window read' ($kw.err -and $kw.text -match 'last window read') $kw.text

    $null = Call $lk 'initialize' @{ protocolVersion = '2025-06-18' }
    $null = Tool $lk 'read' @{ hwnd = $h }
    $rl = Tool $lk 'read' @{ hwnd = $h }
    $rc = Tool $lk 'real_click' @{ ref = (Ref $rl 'Button "Increase"') }
    Check 'real_click: locked gives "locked"' ($rc.err -and $rc.text -match 'locked: cannot do this') $rc.text
    $rt = Tool $lk 'real_type' @{ text = 'x' }
    Check 'real_type: locked gives "locked"' ($rt.err -and $rt.text -match 'locked: cannot do this') $rt.text
    $cl = Tool $lk 'click' @{ ref = (Ref $rl 'Button "Increase"') }
    Check 'click: works while locked' (-not $cl.err) $cl.text
    $kl = Tool $lk 'key' @{ hwnd = $h; name = 'Home'; ref = (Ref $rl 'ComboBox') }
    Check 'key: not refused while locked (simulated)' (-not $kl.err) $kl.text

    # Classic app is Character Map: Notepad restores the user's own tabs, so it cannot be used for tests
    $np = Start-Process C:\Windows\System32\charmap.exe -PassThru
    $nh = Find-Hwnd $p $CharMapTitle
    Check 'Character Map found' $nh
    $nr = Tool $p 'read' @{ hwnd = $nh; max = 20 }
    $ns = Tool $p 'set_value' @{ ref = (Ref $nr '^e\d+ Edit'); text = $rnd }
    Check 'Character Map set_value' (-not $ns.err) $ns.text
    $nc = Tool $p 'click' @{ ref = (Ref $nr $CharMapSelect) }
    Check 'Character Map click: before/after check' (-not $nc.err) $nc.text
    $nf = Tool $p 'select' @{ ref = (Ref $nr '^e\d+ ComboBox'); option = 'Calibri' }
    Check 'Character Map select' (-not $nf.err) $nf.text

    # Double press: a delegate error after the press must not send BM_CLICK (+1 char); one before the press does (+1 char)
    foreach ($q in @(@{ p = $wa; n = 'after' }, @{ p = $wb; n = 'before' })) {
        $null = Call $q.p 'initialize' @{ protocolVersion = '2025-06-18' }
        $qr = Tool $q.p 'read' @{ hwnd = $nh; max = 20 }
        $null = Tool $q.p 'set_value' @{ ref = (Ref $qr '^e\d+ Edit'); text = '' }
        $qc = Tool $q.p 'click' @{ ref = (Ref $qr $CharMapSelect) }
        $len = (EditVal $p $nh).Length
        Check "Character Map click with delegate error ($($q.n)): pressed once" (-not $qc.err -and $len -eq 1) "len=$len $($qc.text)"
    }
} finally {
    if ($np) { Stop-Process -Id $np.Id -Force -ErrorAction SilentlyContinue }
    foreach ($x in $p, $lk, $wa, $wb) { try { $x.StandardInput.Close(); $null = $x.WaitForExit(3000); if (-not $x.HasExited) { $x.Kill() } } catch { } }
    Stop-TestChrome
    if ($srv) { Stop-Process -Id $srv.Id -Force -ErrorAction SilentlyContinue; $null = $srv.WaitForExit(3000) }
    Remove-Item -Recurse -Force $tmp
}
"failed $script:fail"
exit $script:fail
