# 在真实 Windows 上启动程序，由调试版自带的模拟用户操作，再核对结果。会临时改动本机的指针速度，只用于测试机。
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type 'using System.Runtime.InteropServices; public static class Spi {
  [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint u, ref int v, uint f);
  [DllImport("user32.dll", EntryPoint="SystemParametersInfoW")] static extern bool Arr(uint a, uint u, int[] v, uint f);
  public static int Speed() { int v = 0; SystemParametersInfo(0x70, 0, ref v, 0); return v; }
  [DllImport("user32.dll", EntryPoint="SystemParametersInfoW")] static extern bool Put(uint a, uint u, System.IntPtr v, uint f);
  public static void SetSpeed(int v) { Put(0x71, 0, (System.IntPtr)v, 0); }
  public static void SetAccel(int a, int b, int c) { Arr(4, 0, new[] { a, b, c }, 0); }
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
Shot 'daily'; Start-Sleep 40; End $p
$d = Read-Data; $o = $d.Original
Check ($d.Days[0].N -gt 0) "monitoring recorded $($d.Days[0].N) moves after skipping $($d.Days[0].Skipped)"
Note "after killing the app: speed $([Spi]::Speed()), accel $([Spi]::Accel()), saved original $($o.Speed)"
$d.Monitor.Running = $false; $d.Original = @{ Speed = $before; Accel = @($accel -split ',' | ForEach-Object { [int]$_ }) }
Seed ($d | ConvertTo-Json -Depth 9)
$p = Start-Process $release '--tray' -PassThru; Start-Sleep 5
Check ([Spi]::Speed() -eq $before -and [Spi]::Accel() -eq $accel) "release build restored speed $([Spi]::Speed()), accel $([Spi]::Accel())"
End $p

# 4. 弹窗与评分卡片的样子
$rows = foreach ($r in 1..3) { foreach ($q in @(400, .42), @(566, .3), @(800, .18), @(1131, .08), @(1600, 0), @(2263, .03)) {
  @{ Round = "r$r"; Date = '2026-01-01'; Level = $q[0]; LogTime = 6.7 + $q[1] + .01 * $r; Time = 900; SmallTime = 1100; Feel = 2 } } }
Seed (@{ Dpi = 800; Desktop = $rows } | ConvertTo-Json -Depth 5)
$p = Start-Process $debug '--bot script "570,358 wait wait wait"' -PassThru; Start-Sleep 6; Shot 'dialog'; End $p

# 5. 正式版正常启动
Seed '{"Dpi":800}'
$p = Start-Process $release -PassThru; Start-Sleep 5; Shot 'release'
Check (!$p.HasExited) 'release build starts and keeps running'
End $p
} catch { $script:failed++; Note "FAIL script stopped: $_" }
"::$(if ($script:failed) { 'error' } else { 'notice' })::" + ($script:log -join '%0A')
exit $script:failed
