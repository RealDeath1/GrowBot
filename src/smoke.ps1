# Runs the finished GrowBot.exe the way a person would: opens it next to a 1.0 file, clicks through it, runs a test round
# and closes it. Fails when it doesn't open, writes an error to its log or loses the profile. Pictures go to -Shots.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class U {
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w, out R r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint f, UIntPtr e);
}
'@
[U]::SetProcessDPIAware() | Out-Null
New-Item -ItemType Directory -Force $Shots | Out-Null
$dir = Join-Path $env:TEMP "growbot-smoke-$(Get-Random)"
New-Item -ItemType Directory $dir | Out-Null
Copy-Item $Exe "$dir\GrowBot.exe"
Copy-Item "$PSScriptRoot\GrowBot.Tests\Fixtures\profiles-1.0.json" "$dir\growbot_profiles.json"

function Shot($name) {
  $b = New-Object System.Drawing.Bitmap ([U]::GetSystemMetrics(0)), ([U]::GetSystemMetrics(1))
  $g = [System.Drawing.Graphics]::FromImage($b)
  $g.CopyFromScreen(0, 0, 0, 0, $b.Size)
  $b.Save("$Shots\$name.png"); $g.Dispose(); $b.Dispose()
}
function Click($x, $y) { # from the window's top left corner
  $r = New-Object U+R; [U]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
  [U]::SetCursorPos($r.L + $x, $r.T + $y) | Out-Null; Start-Sleep -Milliseconds 100
  [U]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [U]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep -Milliseconds 700
}
function Key($vk) { [U]::keybd_event($vk, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80; [U]::keybd_event($vk, 0, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 900 }
function Log { if (Test-Path "$dir\growbot_debug.log") { Get-Content "$dir\growbot_debug.log" -Encoding utf8 } }

function Open {
  $t = [Diagnostics.Stopwatch]::StartNew()
  $script:p = Start-Process "$dir\GrowBot.exe" -WorkingDirectory $dir -PassThru
  while ($p.MainWindowHandle -eq 0) {
    if ($p.HasExited) { Log; throw "GrowBot closed by itself (code $($p.ExitCode))" }
    if ($t.Elapsed.TotalSeconds -gt 60) { Log; throw 'no window after 60 seconds' }
    Start-Sleep -Milliseconds 20; $p.Refresh()
  }
  '{0:0.0} seconds' -f $t.Elapsed.TotalSeconds
}
"First start (unpacks itself): $(Open)"
Start-Sleep 3; $p.CloseMainWindow() | Out-Null
if (-not $p.WaitForExit(10000)) { Shot 'stuck'; throw "GrowBot didn't close" }
"Every start after that: $(Open)"
Start-Sleep 3; [U]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep 1
Shot '1-profiles'

$again = Start-Process "$dir\GrowBot.exe" -WorkingDirectory $dir -PassThru
if (-not $again.WaitForExit(15000)) { throw 'a second GrowBot stayed open' }

$bar = [U]::GetSystemMetrics(4) + 8 # title bar and border
Click 100 (182 + $bar);  Shot '2-grow-room'
Click 100 (385 + $bar);  Shot '3-settings';  Key 0x1B
Click 100 (314 + $bar);  Shot '4-timers';    Key 0x1B
Click 100 (429 + $bar);  Shot '5-debug';     Key 0x1B
Key 0x77; Start-Sleep 12; Shot '6-farming'   # F8: a round in test mode
Key 0x75; Start-Sleep 1;  Shot '7-overlay'   # F6
$front = [U]::GetForegroundWindow()
Key 0x75; Start-Sleep 1
Key 0x77; Start-Sleep 1;  Shot '8-stopped'
$p.Refresh(); $p.CloseMainWindow() | Out-Null
if (-not $p.WaitForExit(10000)) { Shot 'stuck'; throw "GrowBot didn't close" }

Log
$saved = Get-Content "$dir\growbot_profiles.json" -Raw -Encoding utf8 | ConvertFrom-Json
if ($saved.profiles[0].paths.route.Count -ne 3 -or $saved.profiles[0].safe_money -ne 738000) { throw 'the profile changed' }
if (-not (Test-Path "$dir\growbot_profiles.1.0-backup.json")) { throw 'no backup of the 1.0 file' }
$log = (Log) -join "`n"
if ($log -match 'ERROR') { throw 'there are errors in the log' }
foreach ($want in 'start: ', 'harvested at', 'engine finished: StoppedByYou') { if ($log -notmatch $want) { throw "the log doesn't say '$want'" } }
'All good'
