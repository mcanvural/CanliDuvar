# Canlı Duvar ölçümü: her duvar kâğıdını oynatıp GPU/CPU kullanımını yazar. Yüzdeler kartın o anki saat hızına göredir. Uygulama kapalıyken çalıştır, oyun açıkken çalıştırma.
param([string]$Exe = (Join-Path (Split-Path -Parent $PSScriptRoot) 'app\CanliDuvar.exe'), [string]$Out = (Join-Path $env:TEMP 'canliduvar-olcum.txt'))
if (Get-Process CanliDuvar -ErrorAction SilentlyContinue) { 'Once Canli Duvar kapatilmali'; exit 1 }
$mark = Join-Path $env:TEMP 'canliduvar-bench.txt'; Remove-Item $mark -ErrorAction SilentlyContinue
$nc = [Environment]::ProcessorCount
$app = Start-Process $Exe -ArgumentList '--bench', "`"$mark`"" -PassThru
$rows = @(); $cur = ''; $t0 = $null; $d = @{}
function Flush { if ($script:cur -and $script:d.n) {
  $n = $script:d.n; $sec = ((Get-Date) - $script:d.t).TotalSeconds
  $script:rows += [pscustomobject]@{ Duvar = $script:cur; Cizim = [math]::Round($script:d.g3/$n,1); VideoCozme = [math]::Round($script:d.vd/$n,1); VramMB = [int]($script:d.vram/$n); CpuYuzde = [math]::Round(($script:d.c1-$script:d.c0)/$sec/$nc*100,2); Ornek = $n }
} }
$limit = (Get-Date).AddMinutes(10)
while ((Get-Date) -lt $limit) {
  $m = if (Test-Path $mark) { try { (Get-Content $mark -Raw -Encoding UTF8 -ErrorAction Stop) } catch { $cur } } else { '' }
  if ($m -and $m -ne $cur) { Flush; $cur = $m; if ($cur -eq 'BITTI') { break }; $t0 = Get-Date; $d = @{ n = 0; g3 = 0; vd = 0; vram = 0; c0 = $null } }
  if ($t0 -and ((Get-Date) - $t0).TotalSeconds -gt 4) {
    $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name
    $ids = @($app.Id); do { $k = $ids.Count; $ids += @($all | Where-Object { $ids -contains $_.ParentProcessId -and $ids -notcontains $_.ProcessId } | ForEach-Object ProcessId) } while ($ids.Count -gt $k)
    $cpu = ($ids | ForEach-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue } | Measure-Object CPU -Sum).Sum
    if ($null -eq $d.c0) { $d.c0 = $cpu; $d.t = Get-Date }; $d.c1 = $cpu
    Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine | ForEach-Object { if ($_.Name -match '^pid_(\d+)_luid_0x([0-9A-F]+)_0x([0-9A-F]+)_.*engtype_(.*)$' -and $ids -contains [int]$matches[1]) {
      if ($matches[4] -match '^3D|^Compute|^Graphics') { $d.g3 += $_.UtilizationPercentage } elseif ($matches[4] -match 'Video') { $d.vd += $_.UtilizationPercentage } } }
    $vram = (Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory | Where-Object { $_.Name -match '^pid_(\d+)_' -and $ids -contains [int]$matches[1] } | Measure-Object DedicatedUsage -Sum).Sum
    $d.vram += $vram / 1MB
    $d.n++
  }
  Start-Sleep -Milliseconds 600
}
$rows | Format-Table -AutoSize | Out-String -Width 200 | Tee-Object -FilePath $Out
Add-Content $Out 'TAMAM'