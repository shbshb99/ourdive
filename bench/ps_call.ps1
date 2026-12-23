# Baseline ("previous method"): start a new PowerShell for every call and do one accessibility action
param([string]$Title, [ValidateSet('read', 'click', 'set')][string]$Op, [string]$Id = '', [string]$Text = '')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [Windows.Automation.AutomationElement]
$w = @($A::RootElement.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -match $Title })[0]
if (-not $w) { 'no window'; exit 1 }
if ($Op -eq 'read') { $n = @($w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }).Count; "read $n"; exit 0 }
$c = New-Object Windows.Automation.PropertyCondition($A::AutomationIdProperty, $Id)
$e = $w.FindFirst('Descendants', $c)   # in Windows PowerShell the Character Map button shows up as a Pane, so Invoke fails
if (-not $e) { 'no element'; exit 1 }
if ($Op -eq 'click') { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); 'clicked' }
else { $e.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($Text); 'set' }
