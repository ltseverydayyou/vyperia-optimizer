param([string]$Binary=(Join-Path $PSScriptRoot '..\bin\Release\net48\Vyperia-Optimizer.exe'))
$ErrorActionPreference='Stop'
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path $Binary))
$static=[Reflection.BindingFlags]'Static,Public,NonPublic'
$instance=[Reflection.BindingFlags]'Instance,Public,NonPublic'
$cleanup=$asm.GetType('Vyperia.Optimizer.ProgramCleanup')
$programs=$asm.GetType('Vyperia.Optimizer.DesktopPrograms')
function Check($condition,$name){if(!$condition){throw "FAILED $name"};$script:checks++;Write-Output "PASS $name"}
function Call($type,$name,$values){$type.GetMethod($name,$static).Invoke($null,[object[]]$values)}
$checks=0
$fixtureId='OptimizerQAFixture-'+[guid]::NewGuid().ToString('N')
$install=Join-Path $env:LOCALAPPDATA $fixtureId
$leftover=Join-Path $env:APPDATA $fixtureId
$keyPath="HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$fixtureId"
$backup=$null
$leftBackup=$null
$staleBackup=$null
$sharedKey=$keyPath+"-shared"
$staleKey=$keyPath+"-stale"
$normalKey=$keyPath+"-normal"
$normalFolder=$install+"-normal"
try {
 New-Item -ItemType Directory -Path $install,$leftover|Out-Null
 [IO.File]::WriteAllText((Join-Path $leftover 'sample.txt'),'isolated fixture only')
 $exe=Join-Path $install 'Fixture.exe'
 Add-Type -TypeDefinition 'public static class VyperiaUninstallFixture { public static int Main(string[] args) { if(args.Length==2 && args[0]=="--uninstall-fixture" && System.Text.RegularExpressions.Regex.IsMatch(args[1],"^OptimizerQAFixture-[a-f0-9]{32}-normal$")) { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + args[1], false); return 0; } return 7; } }' -OutputAssembly $exe -OutputType ConsoleApplication
 New-Item $keyPath -Force|Out-Null
 Set-ItemProperty $keyPath DisplayName $fixtureId
 Set-ItemProperty $keyPath Publisher 'Optimizer QA'
 Set-ItemProperty $keyPath DisplayVersion '1.0.0'
 Set-ItemProperty $keyPath InstallLocation $install
 Set-ItemProperty $keyPath DisplayIcon $exe
 Set-ItemProperty $keyPath UninstallString ('"'+$exe+'"')
 $app=(Call $programs Scan @()|Where-Object {$_.Name -eq $fixtureId}|Select-Object -First 1).PSObject.BaseObject
 Check ($null -ne $app) 'Disposable registration detected'
 Check (!(Call $cleanup SafeProductRoot @([string]$env:windir))) 'Windows directory protected'
 Check (!(Call $cleanup SafeProductRoot @([string]$env:LOCALAPPDATA))) 'Shared application root protected'
 $app.Msi=$true
 $blocked=Call $cleanup PreviewForce @($app)
 Check (!($blocked.GetType().GetProperty('Allowed',$instance).GetValue($blocked))) 'MSI force removal blocked'
 $app.Msi=$false
 New-Item $sharedKey -Force|Out-Null
 Set-ItemProperty $sharedKey DisplayName ($fixtureId+" Shared")
 Set-ItemProperty $sharedKey Publisher 'Optimizer QA'
 Set-ItemProperty $sharedKey InstallLocation $install
 Set-ItemProperty $sharedKey UninstallString ('"'+$exe+'"')
 $shared=Call $cleanup PreviewForce @($app)
 Check (!($shared.GetType().GetProperty('Allowed',$instance).GetValue($shared))) 'Shared installation force removal blocked'
 Remove-Item -LiteralPath $sharedKey -Recurse -Force
 $preview=Call $cleanup PreviewForce @($app)
 $allowed=$preview.GetType().GetProperty('Allowed',$instance).GetValue($preview)
 if(!$allowed){
  $reason=$preview.GetType().GetField('Blocked',$instance).GetValue($preview)
  throw "Fixture force preview blocked: $reason"
 }
 Check $allowed 'Exact local fixture force preview allowed'
 $preview=$preview.PSObject.BaseObject
 $backup=Call $cleanup ForceRemove @($app,$preview)
 Check (!(Test-Path -LiteralPath $keyPath)) 'Exact fixture registration removed'
 Check (!(Test-Path -LiteralPath $install) -and (Test-Path -LiteralPath (Join-Path $backup 'Install\Fixture.exe'))) 'Install folder quarantined'
 Check (Test-Path -LiteralPath (Join-Path $backup 'registration.reg')) 'Registry export preserved'
 Check (!(Call $cleanup StillInstalled @($app))) 'Removal verified against inventory'
 $remaining=@(Call $cleanup Scan @($app))
 $eligible=$remaining|Where-Object {$_.Kind -eq 'Folder' -and $_.Path -eq $leftover}
 Check ($null -ne $eligible) 'Exact leftover discovered'
 $arr=[Array]::CreateInstance($asm.GetType('Vyperia.Optimizer.ProgramLeftover'),1)
 $arr.SetValue($eligible.PSObject.BaseObject,0)
 $cleaned=Call $cleanup Clean @($app,$arr)
 $leftBackup=$cleaned.Item1
 Check ($cleaned.Item2.Count -eq 1 -and !(Test-Path -LiteralPath $leftover)) 'Reviewed leftover quarantined'
 New-Item -ItemType Directory -Path $normalFolder|Out-Null
 $normalExe=Join-Path $normalFolder 'Fixture.exe'
 Copy-Item -LiteralPath (Join-Path $backup 'Install\Fixture.exe') -Destination $normalExe
 $normalName=$fixtureId+"-normal"
 New-Item $normalKey -Force|Out-Null
 Set-ItemProperty $normalKey DisplayName $normalName
 Set-ItemProperty $normalKey Publisher 'Optimizer QA'
 Set-ItemProperty $normalKey InstallLocation $normalFolder
 Set-ItemProperty $normalKey DisplayIcon $normalExe
 Set-ItemProperty $normalKey UninstallString ('"'+$normalExe+'" --uninstall-fixture '+$normalName)
 Set-ItemProperty $normalKey QuietUninstallString ('"'+$normalExe+'" --uninstall-fixture '+$normalName)
 $normal=(Call $programs Scan @()|Where-Object {$_.Name -eq $normalName}|Select-Object -First 1).PSObject.BaseObject
 $task=Call $programs Launch @($normal,$true)
 $code=$task.GetAwaiter().GetResult()
 Check ($code -eq 0 -and !(Call $cleanup StillInstalled @($normal))) 'Registered vendor uninstall executed and verified'
 Check (@(Call $cleanup Scan @($normal)|Where-Object {$_.Kind -eq 'Folder' -and $_.Path -eq $normalFolder}).Count -eq 1) 'Vendor-uninstalled fixture leftover discovered'
 $staleName=$fixtureId+"-stale"
 $staleFolder=Join-Path $env:LOCALAPPDATA $staleName
 $staleExe=Join-Path $staleFolder 'Missing.exe'
 New-Item $staleKey -Force|Out-Null
 Set-ItemProperty $staleKey DisplayName $staleName
 Set-ItemProperty $staleKey Publisher 'Optimizer QA'
 Set-ItemProperty $staleKey InstallLocation $staleFolder
 Set-ItemProperty $staleKey DisplayIcon $staleExe
 Set-ItemProperty $staleKey UninstallString ('"'+$staleExe+'"')
 $staleApp=(Call $programs Scan @()|Where-Object {$_.Name -eq $staleName}|Select-Object -First 1).PSObject.BaseObject
 Check (Call $cleanup CanRemoveStale @($staleApp)) 'Verified missing folder and executable identify stale registration'
 $staleBackup=Call $cleanup RemoveStale @($staleApp)
 Check (!(Test-Path -LiteralPath $staleKey) -and (Test-Path -LiteralPath (Join-Path $staleBackup 'registration.reg'))) 'Stale registration removed and exported'
} finally {
 foreach($key in @($keyPath,$sharedKey,$staleKey,$normalKey)){if(Test-Path -LiteralPath $key){Remove-Item -LiteralPath $key -Recurse -Force}}
 foreach($folder in @($install,$leftover,$normalFolder)){if(Test-Path -LiteralPath $folder){Remove-Item -LiteralPath $folder -Recurse -Force}}
 foreach($b in @($backup,$leftBackup,$staleBackup)){if($b -and (Test-Path -LiteralPath $b)){Call $cleanup PurgeBackup @([string]$b)}}
}
Write-Output "$checks uninstaller checks passed"
