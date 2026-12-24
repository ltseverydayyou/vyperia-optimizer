param([string]$Binary=(Join-Path $PSScriptRoot '..\bin\Release\net48\Vyperia-Optimizer.exe'))
$ErrorActionPreference='Stop'
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path $Binary))
$static=[Reflection.BindingFlags]'Static,Public,NonPublic'
$instance=[Reflection.BindingFlags]'Instance,Public,NonPublic'
function Call($type,$method,$argsList) { $assembly.GetType("Vyperia.Optimizer.$type").GetMethod($method,$static).Invoke($null,[object[]]$argsList) }
function Check($condition,$name){if(!$condition){throw "FAILED: $name"};$script:checks++;Write-Output "PASS $name"}
$checks=0
$active=Call Native ActivePlan @()
$ac=@(Call PerformanceTuning Discover @($active,$true))
Check ($ac.Count -ge 5) "Native policy discovery: $($ac.Count) AC"
$dc=@(Call PerformanceTuning Discover @($active,$false))
Check ($dc.Count -ge 5) "Native policy discovery: $($dc.Count) DC"
Check ((Call Native ActivePlan @()) -eq $active) 'Read-only discovery preserves active plan'
$sample=Call PerformanceLab Sample @()
$cpu=$sample.GetType().GetProperty('Cpu',$instance).GetValue($sample)
$memory=$sample.GetType().GetProperty('Memory',$instance).GetValue($sample)
$apps=$sample.GetType().GetProperty('Apps',$instance).GetValue($sample)
$gpu=$sample.GetType().GetProperty('Gpu',$instance).GetValue($sample)
Check ($cpu -ge 0 -and $cpu -le 100 -and $memory.Total -gt 0) "Actual CPU and RAM sample: $cpu%"
Check ($null -eq $gpu -or ($gpu -ge 0 -and $gpu -le 100)) "GPU sample: $gpu"
Check ($apps.Count -gt 0) "Running workload sample: $($apps.Count) apps"
$bench=@(Call PerformanceLab Benchmark @())
Check ($bench.Count -eq 2 -and $bench[0] -gt 0 -and $bench[1] -gt 0) "Measured benchmark: $($bench -join ', ') MiB/s"
$fixture=Join-Path $env:TEMP ('VyperiaOptimizer-QA-'+[guid]::NewGuid().ToString('N'))
New-Item $fixture -ItemType Directory | Out-Null
$storage=Call PerformanceLab StorageBenchmark @()
Check ($storage -gt 0) "Storage write/flush benchmark: $storage MiB/s"
$fixtureExe=Join-Path $fixture 'Fixture.exe'
Add-Type -TypeDefinition 'public static class VyperiaFixture { public static void Main() { System.Threading.Thread.Sleep(30000); } }' -OutputAssembly $fixtureExe -OutputType ConsoleApplication
$process=Start-Process $fixtureExe -PassThru -WindowStyle Hidden
try {
 $list=(Call PerformanceLab Sample @())
 $items=$list.GetType().GetProperty('Apps',$instance).GetValue($list)
 $fixtureApp=$items | Where-Object {$_.GetType().GetProperty('Id',$instance).GetValue($_) -eq $process.Id} | Select-Object -First 1
 Check ($null -ne $fixtureApp) 'Disposable desktop workload found'
 $prior=$process.PriorityClass
 Call PerformanceLab SetPriority @($fixtureApp.PSObject.BaseObject,$prior,[Diagnostics.ProcessPriorityClass]::BelowNormal) | Out-Null
 $process.Refresh();Check ($process.PriorityClass -eq [Diagnostics.ProcessPriorityClass]::BelowNormal) 'Selected process background priority verified'
 Call PerformanceLab SetPriority @($fixtureApp.PSObject.BaseObject,[Diagnostics.ProcessPriorityClass]::BelowNormal,$prior) | Out-Null
 $process.Refresh();Check ($process.PriorityClass -eq $prior) 'Selected process priority restored'
 try {Call PerformanceLab SetPriority @($fixtureApp.PSObject.BaseObject,$prior,[Diagnostics.ProcessPriorityClass]::RealTime)|Out-Null;throw 'Unexpectedly accepted real-time priority'}catch{if($_.Exception.Message -like '*Unexpectedly accepted*'){throw}}
 $process.Refresh();Check ($process.PriorityClass -eq $prior) 'Unsafe real-time priority rejected'
} finally {if(!$process.HasExited){Stop-Process -Id $process.Id};$process.WaitForExit();$process.Dispose()}
$copy=[guid]::NewGuid()
$created=$false
try {
 powercfg /duplicatescheme "$active" "$copy" | Out-Null
 if($LASTEXITCODE -ne 0){throw 'Could not create inactive test plan'}
 $created=$true
 $rows=@(Call PerformanceTuning Discover @($copy,$true))
 $recovery=$assembly.GetType('Vyperia.Optimizer.Recovery').GetConstructor($instance,$null,[type[]]@([string]),$null).Invoke([object[]]@([string]$fixture))
 $savedType=$assembly.GetType('Vyperia.Optimizer.SavedValue')
 $number=$savedType.GetMethod('Number',$static)
 foreach($row in $rows) {
  $setting=$row.Item1
  $control=$setting.GetType().GetProperty('Control',$instance).GetValue($setting)
  $key=$control.GetType().GetProperty('Key',$instance).GetValue($control)
  $choices=@(Call PerformanceTuning AllowedChoices @($control))
  $prior=[int]$row.Item2
  # Skip coupled min/max controls in this loop; test out-of-range rejection separately.
  if($key -match '^(min|max)') {continue}
  $target=[int]($choices | Where-Object {$_ -ne $prior} | Select-Object -First 1)
  $before=$number.Invoke($null,@($prior))
  $after=$number.Invoke($null,@($target))
  $id=$setting.Id
  $resolved=Call Catalog Resolve @($id)
  Check ($null -ne $resolved -and $resolved.Id -eq $id) "Recovery resolves $key"
  $recovery.Apply($setting,$after,$before) | Out-Null
  Check ($setting.Read().AsNumber() -eq $target) "Inactive plan write/read $key"
  Check ($recovery.Restore($setting) -and $setting.Read().AsNumber() -eq $prior) "Exact recovery $key"
 }
 $first=$rows[0].Item1
 $old=$first.Read().AsNumber()
 try { $first.Write($number.Invoke($null,@([int]101))); throw 'Invalid policy unexpectedly accepted' }
 catch { if($_.Exception.Message -like '*unexpectedly accepted*'){throw} }
 Check ($first.Read().AsNumber() -eq $old) 'Invalid policy rejected without change'
 # Exercise minimum/maximum as well, on the inactive copy only.
 foreach($row in ($rows | Where-Object { $_.Item1.Id -match ':min(1)?:' })) {
  $setting=$row.Item1; $prior=[int]$row.Item2; $target=if($prior -gt 0){0}else{1}
  $saved=$number.Invoke($null,@([int]$prior));$requested=$number.Invoke($null,@([int]$target))
  $recovery.Apply($setting,$requested,$saved)|Out-Null
  Check ($setting.Read().AsNumber() -eq $target) "CPU minimum write/verify $($setting.Id)"
  Check ($recovery.Restore($setting) -and $setting.Read().AsNumber() -eq $prior) "CPU minimum restored $($setting.Id)"
 }
 Check ((Call Native ActivePlan @()) -eq $active) 'Inactive plan tests never activated it'
} finally {
 if($created) {powercfg /delete "$copy" | Out-Null}
 Remove-Item -LiteralPath $fixture -Recurse -Force
}
Check ((Call Native ActivePlan @()) -eq $active) 'Original plan still active'
Write-Output "$checks checks passed"
