param([string]$Binary=(Join-Path $PSScriptRoot '..\bin\Release\net48\Vyperia-Optimizer.exe'))
$ErrorActionPreference='Stop'
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path $Binary))
$static=[Reflection.BindingFlags]'Static,Public,NonPublic'
$db=$asm.GetType('Vyperia.Optimizer.Debloat')
$cat=$asm.GetType('Vyperia.Optimizer.Catalog')
$pkg=$asm.GetType('Vyperia.Optimizer.PackageInfo')
$prov=$asm.GetType('Vyperia.Optimizer.ProvisionedPackage')
$apps=$db.GetProperty('Apps',$static).GetValue($null)
$tweaks=$cat.GetProperty('Tweaks',$static).GetValue($null)
$script:checks=0
function Check($condition,$name){if(!$condition){throw "FAILED $name"};$script:checks++;Write-Output "PASS $name"}
Check (($apps|Group-Object Id|Where-Object Count -gt 1).Count -eq 0) 'Unique app catalog IDs'
Check (($tweaks|ForEach-Object {$_.Setting.Id}|Group-Object|Where-Object Count -gt 1).Count -eq 0) 'Unique tweak IDs'
Check (($apps|ForEach-Object Packages|Group-Object|Where-Object Count -gt 1).Count -eq 0) 'Unique exact package IDs'
$expected=@('performance-power-throttling','recall-enablement','edge-no-import-on-launch','edge-no-ntp-preload','edge-no-default-tiles','edge-no-quick-links','edge-no-default-campaign','edge-no-default-browser-check','edge-no-local-data-share','edge-no-browser-signin','start-more-pins')
foreach($id in $expected){
 $t=$tweaks|Where-Object {$_.Setting.Id -eq $id}
 Check ($null -ne $t) "Tweak $id registered"
 # Reads only, regardless of whether Windows honors this policy on this build.
 $v=$t.Setting.Read()
 Check ($null -ne $v) "Read $id"
}
$protected=@('Microsoft.WindowsStore','Microsoft.DesktopAppInstaller','Microsoft.MicrosoftEdge.Stable','Microsoft.GamingServices','Microsoft.BingSearch','Microsoft.StartExperiencesApp','Microsoft.WidgetsPlatformRuntime','Microsoft.VCLibs.140.00','Microsoft.WindowsAppRuntime.1.8','MicrosoftWindows.Client.CBS')
foreach($name in $protected){
 Check ($db.GetMethod('IsProtectedName',$static).Invoke($null,@([string]$name))) "Protected $name"
 $app=$apps|Where-Object {$_.Packages -contains $name}|Select-Object -First 1
 if($null -eq $app){continue}
 $item=[Activator]::CreateInstance($pkg);$item.Name=$name;$item.NonRemovable=$false
 $items=[Array]::CreateInstance($pkg,1);$items.SetValue($item,0)
 $p=[Activator]::CreateInstance($prov);$p.DisplayName=$name
 $ps=[Array]::CreateInstance($prov,1);$ps.SetValue($p,0)
 Check (!$db.GetMethod('CanRemove',$static).Invoke($null,@($app.PSObject.BaseObject,$items))) "Current account blocks $name"
 Check (!$db.GetMethod('CanDeprovision',$static).Invoke($null,@($app.PSObject.BaseObject,$ps))) "Provisioning blocks $name"
}
$optional=$apps|Where-Object Id -eq 'BytedancePte.Ltd.TikTok'
Check ($optional.Packages -contains 'TikTok.TikTok') 'Exact TikTok alternate ID'
$package=[Activator]::CreateInstance($pkg);$package.Name='TikTok.TikTok';$package.NonRemovable=$false
$items2=[Array]::CreateInstance($pkg,1);$items2.SetValue($package,0)
Check ($db.GetMethod('CanRemove',$static).Invoke($null,@($optional.PSObject.BaseObject,$items2))) 'Known optional exact package eligible for manual review'
$package.NonRemovable=$true
Check (!$db.GetMethod('CanRemove',$static).Invoke($null,@($optional.PSObject.BaseObject,$items2))) 'Windows NonRemovable flag honored'
Write-Output "$checks checks passed (no system changes)"
