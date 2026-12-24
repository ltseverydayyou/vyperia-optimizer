param([string]$Binary=(Join-Path $PSScriptRoot '..\bin\Release\net48\Vyperia-Optimizer.exe'))
$ErrorActionPreference='Stop'
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path $Binary))
$static=[Reflection.BindingFlags]'Static,Public,NonPublic'
$catalog=$assembly.GetType('Vyperia.Optimizer.Catalog')
$tweaks=@($catalog.GetProperty('Tweaks',$static).GetValue($null))
$guide=$assembly.GetType('Vyperia.Optimizer.TweakGuidance')
$classify=$guide.GetMethod('Classify',$static)
$label=$guide.GetMethod('Label',$static)
$explain=$guide.GetMethod('Explain',$static)
$checks=0
function Check($condition,$name){if(!$condition){throw "FAILED $name"};$script:checks++;Write-Output "PASS $name"}
Check ($tweaks.Count -gt 100) "Catalog contains $($tweaks.Count) tweak entries"
Check (($tweaks.Setting.Id|Sort-Object -Unique).Count -eq $tweaks.Count) 'Unique recovery setting identifiers'
$results=foreach($t in $tweaks){
  $level=$classify.Invoke($null,@($t.PSObject.BaseObject))
  [pscustomobject]@{Id=$t.Setting.Id;Category=$t.Category;Level=$level.ToString();Label=$label.Invoke($null,@($level));Explanation=$explain.Invoke($null,@($t.PSObject.BaseObject));Deliberate=$t.Deliberate}
}
Check (@($results|Where-Object {!$_.Label -or !$_.Category -or !$_.Explanation}).Count -eq 0) 'All entries categorized and guidance described'
foreach($id in @('no-smartscreen','no-vbs-policy','no-restore-policy','auto-update','store-app-updates','bluetooth-service','biometrics-service')){
  Check (($results|Where-Object Id -eq $id).Level -eq 'Avoid') "$id excluded from routine recommendations"
}
Check (($results|Where-Object Id -eq 'game-mode').Level -eq 'Recommended') 'Game Mode recommended, no guarantee of FPS'
Check (($results|Where-Object Id -eq 'extensions').Level -eq 'Recommended') 'File extension visibility recommended'
Check (($results|Where-Object Id -eq 'disable-mpo').Level -eq 'Situational') 'MPO diagnostic workaround is situational'
Check (($results|Where-Object Id -eq 'performance-power-throttling').Level -eq 'Situational') 'Global background throttling policy is situational'
$presets=@($catalog.GetField('Presets',$static).GetValue($null))
$avoid=@($results|Where-Object Level -eq 'Avoid'|Select-Object -ExpandProperty Id)
foreach($p in $presets){ Check (@($p.Ids | Where-Object {$_ -in $avoid}).Count -eq 0) "Preset $($p.Name) excludes discouraged settings" }
$results|Group-Object Level|Sort-Object Name|Select-Object Name,Count|Format-Table -AutoSize
"$checks checks passed"
