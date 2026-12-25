# 在真实 Windows 上启动程序，由调试版自带的模拟用户操作，再核对结果。会临时改动本机的指针速度，只用于测试机。
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type 'using System.Runtime.InteropServices; public static class Spi {
  [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint u, ref int v, uint f);
  [DllImport("user32.dll", EntryPoint="SystemParametersInfoW")] static extern bool Arr(uint a, uint u, int[] v, uint f);
  public static int Speed() { int v = 0; SystemParametersInfo(0x70, 0, ref v, 0); return v; }
  [DllImport("user32.dll", EntryPoint="SystemParametersInfoW")] static extern bool Put(uint a, uint u, System.IntPtr v, uint f);
  public static void SetSpeed(int v) { Put(0x71, 0, (System.IntPtr)v, 0); }
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, System.IntPtr e);
  public static void Click() { mouse_event(2, 0, 0, 0, System.IntPtr.Zero); mouse_event(4, 0, 0, 0, System.IntPtr.Zero); }
  [StructLayout(LayoutKind.Sequential)] public struct Box { public int L, T, R, B; }
  delegate bool Each(System.IntPtr h, System.IntPtr p);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each e, System.IntPtr p);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(System.IntPtr h);
  [DllImport("user32.dll")] static extern int GetWindowTextLength(System.IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(System.IntPtr h, out Box b);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(System.IntPtr h, out int pid);
  [DllImport("user32.dll", EntryPoint="SystemParametersInfoW")] static extern bool Area(uint a, uint u, out Box b, uint f);
  // 某个进程的可见窗口有没有超出任务栏以外的可用区域（允许 8 像素，Windows 的窗口有一圈看不见的边）
  public static string Fits(int pid) { Box a; Area(0x30, 0, out a, 0); var s = new System.Text.StringBuilder("work area " + (a.R - a.L) + "x" + (a.B - a.T)); bool ok = true; int n = 0;
    EnumWindows((h, p) => { int q; Box b; GetWindowThreadProcessId(h, out q); if (q == pid && IsWindowVisible(h) && GetWindowTextLength(h) > 0 && GetWindowRect(h, out b)) { n++;
      s.Append(", window " + (b.R - b.L) + "x" + (b.B - b.T) + " at " + b.L + "," + b.T); ok &= b.L >= a.L - 8 && b.T >= a.T - 8 && b.R <= a.R + 8 && b.B <= a.B + 8; } return true; }, System.IntPtr.Zero);
    return (ok && n > 0 ? "fits: " : "too big: ") + s; }
  [StructLayout(LayoutKind.Sequential)] struct Input { public int Type, Dx, Dy; public uint Data, Flags, Time; public System.IntPtr Extra; }
  // 每毫秒发 8 个移动，相当于 8000 Hz 的鼠标，返回发出的个数
  public static int Flood(int ms) { var w = System.Diagnostics.Stopwatch.StartNew(); int n = 0;
    while (w.ElapsedMilliseconds < ms) { if (n >= w.Elapsed.TotalMilliseconds * 8) { System.Threading.Thread.SpinWait(100); continue; } mouse_event(1, n++ / 400 % 2 == 0 ? 1 : -1, 0, 0, System.IntPtr.Zero); } return n; }
  public static void Move(int x) { mouse_event(1, x, 0, 0, System.IntPtr.Zero); }
  [DllImport("kernel32.dll")] static extern System.IntPtr OpenProcess(uint a, bool i, int p);
  [DllImport("advapi32.dll")] static extern bool OpenProcessToken(System.IntPtr p, uint a, out System.IntPtr t);
  [DllImport("advapi32.dll")] static extern bool GetTokenInformation(System.IntPtr t, int c, byte[] b, int n, out int r);
  public static string Elevated(int pid) { System.IntPtr t; int n; var b = new byte[64];
    if (!OpenProcessToken(OpenProcess(0x1000, false, pid), 8, out t) || !GetTokenInformation(t, 25, b, 64, out n)) return "unknown";
    return "integrity 0x" + System.BitConverter.ToInt32(b, n - 4).ToString("X"); }      // 0x2000 普通，0x3000 管理员
  [DllImport("advapi32.dll")] static extern bool DuplicateTokenEx(System.IntPtr t, uint a, System.IntPtr s, int l, int k, out System.IntPtr n);
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode)] static extern bool ConvertStringSidToSid(string s, out System.IntPtr sid);
  [StructLayout(LayoutKind.Sequential)] struct Label { public System.IntPtr Sid; public uint Attr; }
  [DllImport("advapi32.dll")] static extern bool SetTokenInformation(System.IntPtr t, int c, ref Label l, int n);
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct Startup { public int cb; public string r, desktop, title; public int x, y, w, h, cx, cy, fill, flags; public short show, r2; public System.IntPtr r3, i, o, e; }
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CreateProcessWithTokenW(System.IntPtr t, uint f, string app, System.Text.StringBuilder cmd, uint c, System.IntPtr env, string dir, ref Startup s, System.IntPtr[] p);
  // 复制自己的令牌，把完整性级别降到普通用户，再用它启动程序
  public static void StartNormal(string cmd, string dir) { System.IntPtr t, d; var l = new Label { Attr = 0x20 }; var s = new Startup(); s.cb = Marshal.SizeOf(typeof(Startup));
    OpenProcessToken(System.Diagnostics.Process.GetCurrentProcess().Handle, 0xF01FF, out t); DuplicateTokenEx(t, 0xF01FF, System.IntPtr.Zero, 2, 1, out d);
    ConvertStringSidToSid("S-1-16-8192", out l.Sid); SetTokenInformation(d, 25, ref l, Marshal.SizeOf(typeof(Label)) + 12);
    if (!CreateProcessWithTokenW(d, 0, null, new System.Text.StringBuilder(cmd), 0, System.IntPtr.Zero, dir, ref s, new System.IntPtr[4])) throw new System.ComponentModel.Win32Exception(); }
  public static void SetAccel(int a, int b, int c) { Arr(4, 0, new[] { a, b, c }, 0); }
  public static void AccelLikeSettings(int a, int b, int c) { Arr(4, 0, new[] { a, b, c }, 3); }      // 像 Windows 设置那样保存并通知各个程序
  public static string Accel() { var v = new int[3]; Arr(3, 0, v, 0); return string.Join(",", v); } }'
$debug = Resolve-Path src/bin/Debug/net48/DpiFinder.exe
$release = Resolve-Path src/bin/Release/net48/DpiFinder.exe
$data = "$env:LOCALAPPDATA/DpiFinder/data.json"
New-Item -ItemType Directory -Force shots | Out-Null
$script:failed = 0; $script:log = @()      # GitHub 每步最多显示 10 条，所以最后合成一条输出
function Note($text) { $script:log += $text; $text }
function Check($ok, $text) { if ($ok) { Note "OK $text" } else { $script:failed++; Note "FAIL $text" } }
function Shot($name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $i = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($i); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size); $i.Save("$PWD/shots/$name.png") }
function Seed($json) { New-Item -ItemType Directory -Force (Split-Path $data) | Out-Null; [IO.File]::WriteAllText($data, $json) }
function Read-Data { for ($k = 0; $k -lt 5; $k++) { try { return Get-Content $data -Raw | ConvertFrom-Json } catch { Start-Sleep -Milliseconds 300 } } }
function End($p) { if (!$p.HasExited) { $p.Kill(); $p.WaitForExit() } }

try {
function Resize($w, $h) { try { Set-DisplayResolution -Width $w -Height $h -Force; Start-Sleep 3 } catch { "resolution unchanged: $_" } }
Resize 1920 1080
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
Note "$([Environment]::OSVersion.VersionString), screen $($b.Width)x$($b.Height), pointer speed $([Spi]::Speed()), accel $([Spi]::Accel())"

# 1. Raw Input 不受加速影响
Seed '{"Dpi":800}'
$p = Start-Process $debug '--bot counts' -PassThru; Start-Sleep 12; End $p
$c = if (Test-Path counts.txt) { ([regex]::Matches((Get-Content counts.txt -Raw -Encoding UTF8), '\d+') | ForEach-Object Value) -join ' ' } else { 'none' }
Check ($c -eq '800 800 800 800') "raw counts, accel on then off (sent, got, sent, got): $c"

# 1b. 在游戏里测一圈：两圈各 12000 个计数，800 DPI 时应为 38.10 厘米
Seed '{"Dpi":800,"Game":"其他游戏","Sens":1.5}'
$p = Start-Process $debug '--bot turn' -PassThru; Start-Sleep 14; Shot 'turn'; End $p
$c = if (Test-Path turn.txt) { Get-Content turn.txt } else { 'none' }
Check ($c -eq '38.10') "one full turn measured as $c cm (expected 38.10)"
Remove-Item turn.txt -ErrorAction SilentlyContinue
Seed '{"Dpi":36000,"DpiKnown":true,"Game":"三角洲行动","Sens":3}'
$p = Start-Process $debug '--bot turn' -PassThru; Start-Sleep 14; Shot 'turn-high'; End $p
$c = if (Test-Path turn.txt) { Get-Content turn.txt } else { 'none' }
Check ($c -eq '0.85') "with a 36000 DPI mouse one full turn is $c cm (expected 0.85)"
Seed '{"Dpi":800,"Game":"其他游戏","Sens":1.5}'

# 1c. 在另一个程序的全屏窗口里转圈，输入由外部发送。先同样权限，再让本程序用普通权限、“游戏”用管理员权限
Set-Content game.ps1 'Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form -Property @{ FormBorderStyle = "None"; WindowState = "Maximized"; TopMost = $true; Text = "game" }; [void]$f.ShowDialog()'
function In-Game($start) {
  Remove-Item game.txt -ErrorAction Ignore; & $start; Start-Sleep 6
  $g = Start-Process powershell '-NoProfile -ExecutionPolicy Bypass -File game.ps1' -PassThru -WindowStyle Hidden; Start-Sleep 5
  [Spi]::Click(); Start-Sleep 1      # 第一下只是切到“游戏”
  for ($turn = 0; $turn -lt 3; $turn++) { [Spi]::Click(); Start-Sleep -Milliseconds 200; if ($turn -lt 2) { for ($k = 0; $k -lt 120; $k++) { [Spi]::Move(100); Start-Sleep -Milliseconds 5 } } }
  Start-Sleep 1; Shot "game-$($script:shot++)"; End $g
  if (Test-Path game.txt) { Get-Content game.txt } else { 'app did not start' } }
$script:shot = 1
$r = In-Game { $script:p = Start-Process $debug '--bot game' -PassThru }; End $p
Check ($r -like '38.10 cm*') "turning inside another program's window: $r"
$r = In-Game { [Spi]::StartNormal("`"$debug`" --bot game", "$PWD") }
$q = Get-Process DpiFinder -ErrorAction Ignore; $level = if ($q) { [Spi]::Elevated($q[0].Id) } else { 'not running' }
Check ($level -eq 'integrity 0x2000') "app started without admin rights: $level"
Check ($r -eq '0.00 cm, 0 counts received') "without admin rights nothing is received from an admin window, as the hint says: $r"
$q | Stop-Process -Force -ErrorAction Ignore

# 2. 两种测试都能完整做完
foreach ($m in 'desktop', 'fps') {
  Seed '{"Dpi":800,"Game":"CS2 / CS:GO","Sens":1.2}'
  Remove-Item paint.txt -ErrorAction Ignore
  $p = Start-Process $debug "--bot $m" -PassThru; $n = 0; $key = if ($m -eq 'fps') { 'Fps' } else { 'Desktop' }
  Start-Sleep 5; Shot "$m-running"
  for ($t = 0; $t -lt 90 -and $n -lt 18; $t += 2) { Start-Sleep 2; $n = @((Read-Data).$key).Count }
  Start-Sleep 3; Shot "$m-result"
  Check ($n -eq 18 -and !$p.HasExited) "$m test saved $n of 18 blocks in about $t s"
  Note "$m painting: $(if (Test-Path paint.txt) { Get-Content paint.txt } else { 'not measured' })"
  End $p
}

# 8000 Hz 鼠标：每秒 8000 个事件时不丢计数、不积压、画面不卡
foreach ($m in 'desktop', 'fps', 'fps single', 'fps slow control', 'fps slow single', 'fps slow') {
  Seed '{"Dpi":800,"Game":"CS2 / CS:GO","Sens":1.2}'; Remove-Item flood.txt -ErrorAction Ignore
  $p = Start-Process $debug "--bot flood $m" -PassThru
  for ($t = 0; $t -lt 40 -and !(Test-Path flood.txt); $t += 2) { Start-Sleep 2 }
  Start-Sleep 1; $c = if (Test-Path flood.txt) { Get-Content flood.txt } else { 'none' }; End $p
  $n = @([regex]::Matches($c, '\d+') | ForEach-Object { [int]$_.Value })
  # 对照：处理不过来、又完全交给系统重绘时会卡到什么程度
  if ($m -like '*single') { Note "8000 Hz mouse, one event per message, ${m}: $c"; continue }
  if ($m -like '*control') { Note "8000 Hz mouse on a slow computer, painting left to Windows: $c"; continue }
  # 绘制最多占八分之一时间，所以帧数随机器快慢变化，这里只查画面没有停住（对照组是 0 帧）
  if ($m -like '*slow') { Check ($n.Count -eq 5 -and $n[4] -ge 10) "8000 Hz mouse on a slow computer: $c"; continue }
  Check ($n.Count -eq 5 -and $n[0] -gt 16000 -and $n[1] -eq $n[0] -and $n[2] -lt 20 -and $n[4] -ge 50) "8000 Hz mouse for 4 s, $m test: $c"
}

# 不同画面大小的绘制耗时。虚拟机的屏幕调不到 4K，所以在内存里画
$p = Start-Process $debug '--bot bench' -PassThru
for ($t = 0; $t -lt 60 -and !(Test-Path bench.txt); $t += 2) { Start-Sleep 2 }
if (Test-Path bench.txt) { Get-Content bench.txt | ForEach-Object { Note "paint $_" } } else { Check $false 'paint timing finished' }
End $p

# 3. 日常监测：换速度、记录移动、崩溃后恢复
[Spi]::SetAccel(6, 10, 1); [Spi]::SetSpeed(9)      # 先打开加速，并设成监测不会用到的速度，才能验证两者都会被改掉再恢复
$before = [Spi]::Speed(); $accel = [Spi]::Accel()
Seed '{"Dpi":800}'
$p = Start-Process $debug '--bot daily' -PassThru; Start-Sleep 5
$d = Read-Data; $during = [Spi]::Speed()
Check ($before -eq 9 -and $during -ne 9 -and $d.Days[0].Speed -eq $during -and [Spi]::Accel() -eq '0,0,0') "monitoring applied speed $during (planned $($d.Days[0].Speed)), accel $([Spi]::Accel())"
Check ($d.Original.Speed -eq $before) "original speed $before saved as $($d.Original.Speed)"
Shot 'daily'
for ($t = 0; $t -lt 150 -and @($d.Days).Count -lt 2; $t += 2) { Start-Sleep 2; $d = Read-Data }
Start-Sleep 3; $second = [Spi]::Speed(); End $p
$d = Read-Data; $o = $d.Original
Check (@($d.Days).Count -eq 2 -and $d.Days[0].Date -eq $d.Days[1].Date -and $d.Days[1].Speed -ne $during -and $second -eq $d.Days[1].Speed) "after a break the same day went on with speed $second (first was $during)"
Check ($d.Days[0].N -gt 0) "monitoring recorded $($d.Days[0].N) moves after skipping $($d.Days[0].Skipped)"
Note "after killing the app: speed $([Spi]::Speed()), accel $([Spi]::Accel()), saved original $($o.Speed)"
$d.Monitor.Running = $false; $d.Original = @{ Speed = $before; Accel = @($accel -split ',' | ForEach-Object { [int]$_ }) }
Seed ($d | ConvertTo-Json -Depth 9)
$p = Start-Process $release '--tray' -PassThru; Start-Sleep 5
Check ([Spi]::Speed() -eq $before -and [Spi]::Accel() -eq $accel) "release build restored speed $([Spi]::Speed()), accel $([Spi]::Accel())"
End $p
# 重启后速度已由系统恢复，用户又改成了 7：不能再用旧的记录覆盖
[Spi]::SetSpeed(7); $d.Original.Speed = 3; Seed ($d | ConvertTo-Json -Depth 9)
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
Set-ItemProperty $run DpiFinder '"C:\gone\DpiFinder.exe" --tray'
$p = Start-Process $release '--tray' -PassThru; Start-Sleep 5
Check ([Spi]::Speed() -eq 7 -and $null -eq (Read-Data).Original) "speed chosen after a restart is kept: $([Spi]::Speed())"
$r = (Get-ItemProperty $run).DpiFinder
Check ($r -eq "`"$release`" --tray") "start with Windows follows the moved program: $r"
End $p; Remove-ItemProperty $run DpiFinder; [Spi]::SetSpeed($before)
# 监测当天用户手动改成 5：当天不再干预，重开程序也不能改回去
Seed '{"Dpi":800,"DpiKnown":true,"Monitor":{"Running":true,"Arms":[8,10,12],"Queue":[]}}'
$p = Start-Process $release '--tray' -PassThru; Start-Sleep 5; $m = [Spi]::Speed(); [Spi]::SetSpeed(5); Start-Sleep 5; $a = [Spi]::Speed(); End $p
$p = Start-Process $release '--tray' -PassThru; Start-Sleep 6; $b = [Spi]::Speed(); End $p
Check ($m -in 8, 10, 12 -and $a -eq 5 -and $b -eq 5) "speed changed by hand while monitoring is left alone that day: monitoring $m, by hand $a, after reopening $b"
[Spi]::SetSpeed($before); [Spi]::SetAccel(6, 10, 1)

# 3a. 常驻三周也不能越用越慢：句柄、画图对象、内存不增长，后台占用很低
[Spi]::SetSpeed(9); Seed '{"Dpi":800}'; Remove-Item soak.txt -ErrorAction Ignore
$p = Start-Process $debug '--bot soak' -PassThru
for ($t = 0; $t -lt 90 -and !(Test-Path soak.txt); $t += 2) { Start-Sleep 2 }
Start-Sleep 2; $c = if (Test-Path soak.txt) { Get-Content soak.txt } else { 'none' }; $n = @($c -split ' ' | ForEach-Object { [double]$_ })
if ($n.Count -eq 10) {
  Check ($n[4] -le $n[0] + 20 -and $n[5] -le $n[1] + 5 -and $n[6] -le $n[2] + 5 -and $n[7] -le $n[3] + 500) "100000 background checks: handles $($n[0]) to $($n[4]) (peak $($n[8])), GDI $($n[1]) to $($n[5]), windows $($n[2]) to $($n[6]), memory $($n[3]) to $($n[7]) KB, $($n[9]) ms each"
  $p.Refresh(); $a = $p.TotalProcessorTime.TotalMilliseconds; Start-Sleep 10; $p.Refresh(); $idle = ($p.TotalProcessorTime.TotalMilliseconds - $a) / 100
  $p.Refresh(); $a = $p.TotalProcessorTime.TotalMilliseconds; $sent = [Spi]::Flood(5000); $p.Refresh(); $busy = ($p.TotalProcessorTime.TotalMilliseconds - $a) / 50
  Check ($idle -lt 1 -and $busy -lt 15) ("monitoring in the background: {0:0.0}% of one core when idle, {1:0.0}% while an 8000 Hz mouse moves ({2} events in 5 s)" -f $idle, $busy, $sent)
  # 全屏游戏运行时：恢复原速度，并且完全不占 CPU；退出游戏后接着监测
  $arm = [Spi]::Speed(); $g = Start-Process powershell '-NoProfile -ExecutionPolicy Bypass -File game.ps1' -PassThru -WindowStyle Hidden; Start-Sleep 5; [Spi]::Click(); Start-Sleep 4
  $inGame = [Spi]::Speed(); $p.Refresh(); $a = $p.TotalProcessorTime.TotalMilliseconds; $sent = [Spi]::Flood(5000); $p.Refresh(); $busy = ($p.TotalProcessorTime.TotalMilliseconds - $a) / 50
  End $g; Start-Sleep 5
  Check ($arm -ne 9 -and $inGame -eq 9 -and [Spi]::Speed() -eq $arm -and $busy -lt 3) ("full-screen game: speed $arm back to $inGame, then $([Spi]::Speed()) after the game; {0:0.0}% of one core while an 8000 Hz mouse moves ({1} events in 5 s)" -f $busy, $sent)
} else { Check $false "background checks finished: $c" }
End $p; [Spi]::SetSpeed(9)

# 3b. 监测中途出错：先恢复指针速度再提示。测试进行中从托盘退出：正常结束，不报错
$err = "$env:LOCALAPPDATA/DpiFinder/error.txt"; Remove-Item $err -ErrorAction Ignore
[Spi]::SetSpeed(9); [Spi]::SetAccel(6, 10, 1); Seed '{"Dpi":800}'
$p = Start-Process $debug '--bot crash' -PassThru; Start-Sleep 4; $during = [Spi]::Speed(); Start-Sleep 6; Shot 'crash'
Check ($during -ne 9 -and [Spi]::Speed() -eq 9 -and [Spi]::Accel() -eq '6,10,1' -and (Test-Path $err) -and $null -eq (Read-Data).Original) "after an error while monitoring: speed $during back to $([Spi]::Speed()), accel $([Spi]::Accel()), report saved $(Test-Path $err)"
End $p; Remove-Item $err -ErrorAction Ignore
Seed '{"Dpi":800,"Game":"CS2 / CS:GO","Sens":1.2}'
$p = Start-Process $debug '--bot quit' -PassThru; [void]$p.Handle; $gone = $p.WaitForExit(15000)
Check ($gone -and $p.ExitCode -eq 0 -and !(Test-Path $err)) "leaving from the tray during a test: exited $gone, code $($p.ExitCode), error report $(Test-Path $err)"
End $p

# 4. 弹窗与评分卡片的样子
$rows = foreach ($r in 1..3) { foreach ($q in @(400, .42), @(566, .3), @(800, .18), @(1131, .08), @(1600, 0), @(2263, .03)) {
  @{ Round = "r$r"; Date = '2026-01-01'; Level = $q[0]; LogTime = 6.7 + $q[1] + .01 * $r; Time = 900; SmallTime = 1100; Feel = 2 } } }
Seed (@{ Dpi = 800; DpiKnown = $true; Desktop = $rows } | ConvertTo-Json -Depth 5)
$p = Start-Process $debug '--bot script "570,358 wait wait wait"' -PassThru; Start-Sleep 6; Shot 'dialog'; End $p

# 4b. 复制结果图
[System.Windows.Forms.Clipboard]::Clear()
$p = Start-Process $debug '--bot script "772,46 wait wait wait"' -PassThru; Start-Sleep 5; Shot 'copy'
$i = [System.Windows.Forms.Clipboard]::GetImage(); if ($i) { $i.Save("$PWD/shots/card.png") }
Check ($i -and $i.Width -eq 1470 -and $i.Height -eq 534) "result picture copied: $($i.Width)x$($i.Height)"
End $p

# 4b2. 采用方案：确认后才改 Windows 设置，并且重启后仍有效（写入注册表）
[Spi]::SetSpeed(8); [Spi]::SetAccel(6, 10, 1)
Seed (@{ Dpi = 800; Game = 'CS2 / CS:GO'; Sens = 1; Desktop = $rows; Games = @(@{ Name = '三角洲行动'; Sens = 3; Cm = 38.1; Yaw = 0.01 }) } | ConvertTo-Json -Depth 5)
$p = Start-Process $debug '--bot script "660,46 wait wait wait key:{ENTER} wait wait"' -PassThru; Start-Sleep 5; Shot 'adopt'
$asked = "$([Spi]::Speed()) $([Spi]::Accel())"; Start-Sleep 7; Shot 'adopted'; End $p
$k = Get-ItemProperty 'HKCU:\Control Panel\Mouse'; $saved = "$($k.MouseSensitivity) $($k.MouseSpeed),$($k.MouseThreshold1),$($k.MouseThreshold2)"; $d = Read-Data
Check ($asked -eq '8 6,10,1' -and [Spi]::Speed() -eq 10 -and [Spi]::Accel() -eq '0,0,0' -and $saved -eq '10 0,0,0' -and $d.Dpi -eq 1600 -and $d.Sens -eq 0.5) "adopt the advice: before confirming $asked, after $([Spi]::Speed()) $([Spi]::Accel()), registry $saved, DPI $($d.Dpi), sensitivity $($d.Sens)"
Check ($d.Games[0].Sens -eq 1.5) "the other game follows the new DPI: sensitivity 3 to $($d.Games[0].Sens)"

# 4b3. 窗口开着时，用户在 Windows 里关掉加速，橙色提示应当马上消失
function Orange($name) { $i = [System.Drawing.Bitmap]::FromFile("$PWD/shots/$name.png"); $n = 0
  for ($x = 1100; $x -lt 1420; $x++) { for ($y = 640; $y -lt 740; $y++) { $c = $i.GetPixel($x, $y); if ($c.R -gt 140 -and $c.G -lt 130 -and $c.B -lt 90) { $n++ } } }; $i.Dispose(); $n }
[Spi]::SetSpeed(10); [Spi]::SetAccel(6, 10, 1); Seed '{"Dpi":800}'
$p = Start-Process $debug -PassThru; Start-Sleep 5; Shot 'warn-on'; [Spi]::AccelLikeSettings(0, 0, 0); Start-Sleep 2; Shot 'warn-off'; End $p
$on = Orange 'warn-on'; $off = Orange 'warn-off'
Check ($on -gt 50 -and $off -eq 0) "acceleration warning disappears at once: $on orange pixels before, $off after"

# 4b4. 第一次测试前先确认 DPI；发现之前填错时，旧成绩按正确的 DPI 重新换算
Seed '{"Dpi":800}'
$p = Start-Process $debug '--bot script "120,170 wait wait wait key:{ENTER} wait wait wait"' -PassThru; Start-Sleep 5; Shot 'confirm'; $asked = [bool](Read-Data).DpiKnown; Start-Sleep 6; Shot 'start'; End $p
Check (!$asked -and (Read-Data).DpiKnown) "the mouse DPI is confirmed before the first test: known $asked, then $((Read-Data).DpiKnown)"
Seed '{"Dpi":800}'
$p = Start-Process $debug '--bot script "760,374 key:36000 wait wait 120,170 wait wait wait"' -PassThru; Start-Sleep 12; Shot 'high'; End $p
Check ((Read-Data).Dpi -eq 36000) "a very high mouse DPI is kept as typed: $((Read-Data).Dpi)"
Seed (@{ Dpi = 800; DpiKnown = $true; Desktop = $rows } | ConvertTo-Json -Depth 5)
$p = Start-Process $debug '--bot script "760,374 key:1600 wait wait wait key:{TAB} key:{ENTER} wait"' -PassThru; Start-Sleep 7; Shot 'changed'; Start-Sleep 6; Shot 'rescaled'; End $p
$d = Read-Data; $l = @($d.Desktop | ForEach-Object { $_.Level } | Sort-Object -Unique)
Check ($d.Dpi -eq 1600 -and $d.TestedDpi -eq 1600 -and "$l" -eq '800 1131 1600 2263 3200 4525') "a wrong DPI is corrected: DPI $($d.Dpi), levels now $l"

# 4c. 屏幕很小时窗口也要完整显示
Seed (@{ Dpi = 800; Desktop = $rows } | ConvertTo-Json -Depth 5)
Resize 800 600
if ([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width -lt 1000 -or [Spi]::Fits($PID) -match 'area (8|10)') {
  $p = Start-Process $debug '--bot details' -PassThru; Start-Sleep 6; Shot 'small'; $r = [Spi]::Fits($p.Id); End $p
  Check ($r -like 'fits*window*window*') "small screen, main and details windows: $r"
} else { Note 'small screen: resolution could not be changed' }
Resize 1920 1080

# 5. 正式版正常启动
Seed '{"Dpi":800}'
$p = Start-Process $release -PassThru; Start-Sleep 5; Shot 'release'
Check (!$p.HasExited) 'release build starts and keeps running'
End $p
} catch { $script:failed++; Note "FAIL script stopped: $_" }
"::$(if ($script:failed) { 'error' } else { 'notice' })::" + ($script:log -join '%0A')
exit $script:failed
