param([string]$PayloadDirectory,[string]$IsccPath,[ValidateSet('x64','arm64')][string]$Architecture='x64')
$ErrorActionPreference='Stop'
$projectRoot=Split-Path $PSScriptRoot -Parent
$pointer=if($Architecture -eq 'x64'){'latest-installer-payload.txt'}else{"latest-installer-payload-$Architecture.txt"}
if(!$PayloadDirectory){$PayloadDirectory=(Get-Content "$projectRoot/artifacts/$pointer" -Raw).Trim()}
if(!$IsccPath){$IsccPath="$projectRoot/artifacts/tools/InnoSetup/ISCC.exe"}
$releaseDirectory=if($Architecture -eq 'x64'){"$projectRoot/artifacts/releases"}else{"$projectRoot/artifacts/releases/$Architecture"}
$manifestName=if($Architecture -eq 'x64'){'release-manifest.json'}else{"release-manifest-$Architecture.json"}
$manifest=Get-Content "$releaseDirectory/$manifestName" -Raw | ConvertFrom-Json
if($manifest.Architecture -ne $Architecture){throw 'Installer test architecture does not match the payload.'}
$fixture=Join-Path $projectRoot ('artifacts/install-test-'+[guid]::NewGuid().ToString('N'))
$install=Join-Path $fixture '中文 安装目录'
$testId='{6869BFEF-78AC-4D2E-9420-316BCBCBE318}'
$uninstallRegistry="HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/${testId}_is1"
if(Test-Path -LiteralPath $uninstallRegistry){throw 'A previous test installation exists; refusing to overwrite it.'}
New-Item -ItemType Directory -Path $fixture -Force | Out-Null
# A distinct product ID protects the user's actual New7z uninstall registration.
& $IsccPath /Q "/DAppVersion=$($manifest.Version)" "/DBuildId=$($manifest.BuildId)" "/DPayloadDir=$PayloadDirectory" "/DReleaseDir=$fixture" "/DTargetArchitecture=$Architecture" '/DInstallerAppId={{6869BFEF-78AC-4D2E-9420-316BCBCBE318}' '/DSetupBaseName=New7z-IntegrationTest' "$projectRoot/installer/New7z.iss"
if($LASTEXITCODE){throw 'Cannot compile isolated test installer.'}
$SetupPath=Join-Path $fixture 'New7z-IntegrationTest.exe'
$checks=[Collections.Generic.List[string]]::new()
$archiveExtensions=@('.7z','.001','.002','.lzma','.lzma86','.xz','.txz','.zip','.wim','.apfs','.ar','.arj','.cab','.chm','.cpio','.cramfs','.dmg','.ext','.fat','.gpt','.hfs','.ihex','.iso','.lzh','.lha','.mbr','.msi','.nsis','.ntfs','.qcow2','.rar','.rpm','.squashfs','.udf','.uefi','.vdi','.vhd','.vhdx','.vmdk','.xar','.z','.gz','.tgz','.bz2','.tbz','.tbz2','.tar','.gzip','.bzip2','.zst','.zstd','.tzst','.lz4')
$classicVerbNames=@('Open','SmartExtract','ExtractTo','ExtractHere','Test','Create','Create7z','CreateZip','CreateTar')
$classicClassIds=@('{642CF40A-831E-42A9-AC63-F5A0ABDD5C19}','{642CF40A-831E-42A9-AC63-F5A0ABDD5C1A}','{642CF40A-831E-42A9-AC63-F5A0ABDD5C1B}','{642CF40A-831E-42A9-AC63-F5A0ABDD5C1C}','{642CF40A-831E-42A9-AC63-F5A0ABDD5C1D}','{642CF40A-831E-42A9-AC63-F5A0ABDD5C1E}','{642CF40A-831E-42A9-AC63-F5A0ABDD5C1F}','{642CF40A-831E-42A9-AC63-F5A0ABDD5C20}','{642CF40A-831E-42A9-AC63-F5A0ABDD5C21}')
$registry=[Microsoft.Win32.Registry]::CurrentUser
$ownKeys=@('Software\Classes\Applications\New7z.App.exe','Software\Classes\CLSID\{642CF40A-831E-42A9-AC63-F5A0ABDD5C17}','Software\Classes\CLSID\{642CF40A-831E-42A9-AC63-F5A0ABDD5C18}','Software\Classes\*\shell\New7z','Software\Classes\Directory\shell\New7z','Software\Classes\New7z.Archive','Software\New7z\Capabilities')
$ownKeys+='Software\Classes\CLSID\{642CF40A-831E-42A9-AC63-F5A0ABDD5C22}'
foreach($type in @('*','Directory')){$ownKeys+="Software\Classes\$type\shell\New7z.Hash"}
$ownKeys+=@($classicClassIds | ForEach-Object {"Software\Classes\CLSID\$_"})
foreach($type in @('*','Directory')){foreach($name in $classicVerbNames){$ownKeys+="Software\Classes\$type\shell\New7z.$name"}}
$ownKeys+=@($archiveExtensions | ForEach-Object {"Software\Classes\New7z$_"})
$backups=@()
foreach($path in $ownKeys){
 $key=$registry.OpenSubKey($path)
 if($key){$key.Dispose();$backup=Join-Path $fixture ('registry-'+$backups.Count+'.reg');& reg.exe export "HKCU\$path" $backup /y | Out-Null;if($LASTEXITCODE){throw 'Cannot snapshot existing integration.'};$backups+=,[pscustomobject]@{Path=$path;File=$backup}}
}
# Snapshot only our values in shared Windows keys, never the whole shared key.
$valueBackups=@()
$sharedValues=@([pscustomobject]@{Path='Software\RegisteredApplications';Name='New7z'})
$sharedValues+=@($archiveExtensions | ForEach-Object {[pscustomobject]@{Path="Software\Classes\$_\OpenWithProgids";Name='New7z.Archive'}})
$sharedValues+=@([pscustomobject]@{Path='Software\New7z\Explorer';Name='HideWindowsCompressMenu'},[pscustomobject]@{Path='Software\New7z\Explorer';Name='Language'},[pscustomobject]@{Path='Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked';Name='{7AE6900F-6EB0-44A2-9CA1-DB2F7EF352AF}'})
foreach($entry in $sharedValues){
 $key=$registry.OpenSubKey($entry.Path);$had=$key -and $key.GetValueNames().Contains($entry.Name)
 $valueBackups+=,[pscustomobject]@{Path=$entry.Path;Name=$entry.Name;Had=$had;Value=$(if($had){$key.GetValue($entry.Name)});Kind=$(if($had){$key.GetValueKind($entry.Name)})}
 if($key){$key.Dispose()}
}
$oldPackages=@(Get-AppxPackage -Name New7z.ContextMenu)
$valueBackups | Export-Clixml -LiteralPath (Join-Path $fixture 'original-shared-values.clixml')
$oldPackages | Export-Clixml -LiteralPath (Join-Path $fixture 'original-packages.clixml')
$installedStatePath=Join-Path $env:LOCALAPPDATA 'Programs/New7z/installation.json'
$originalState=if(Test-Path -LiteralPath $installedStatePath){Get-Content $installedStatePath -Raw | ConvertFrom-Json}
$shortcut=Join-Path ([Environment]::GetFolderPath('Programs')) 'New7z.lnk'
$shortcutBackup=Join-Path $fixture 'New7z.lnk.backup'
if(Test-Path -LiteralPath $shortcut){Copy-Item -LiteralPath $shortcut -Destination $shortcutBackup}
function Preferences([switch]$ExceptCompressMenu) {
 $key=$registry.OpenSubKey('Software\New7z\Explorer')
 if(!$key){if($ExceptCompressMenu){return ''};return '<absent>'}
 try{$names=@($key.GetValueNames() | Sort-Object);if($ExceptCompressMenu){$names=@($names | Where-Object {$_ -ne 'HideWindowsCompressMenu' -and $_ -ne 'Language'})};return (@($names | ForEach-Object {"$_=$($key.GetValue($_))"}) -join ';')}finally{$key.Dispose()}
}
$appProcess=$null
# Legacy menu values are mirrored on app start and on every preference change, so
# the baseline has to be taken after the installed app has run once, right before
# the upgrade; values written earlier would otherwise look like a regression.
function Capture-Preferences{$script:preferencesBefore=Preferences -ExceptCompressMenu}
function Check([bool]$Condition,[string]$Name){if(!$Condition){throw "FAIL: $Name"};$checks.Add($Name);Write-Host "PASS $Name"}
function Wait-Integration([datetime]$SinceUtc){
 $statePath=Join-Path $install 'installation.json'
 $errorPath=Join-Path $install 'integration-error.txt'
 $deadline=[datetime]::UtcNow.AddSeconds(300)
 while([datetime]::UtcNow -lt $deadline){
  if(Test-Path -LiteralPath $errorPath){
   if((Get-Item -LiteralPath $errorPath).LastWriteTimeUtc -ge $SinceUtc){throw ('Shell integration failed: '+[IO.File]::ReadAllText($errorPath))}
  }
  if(Test-Path -LiteralPath $statePath){
   if((Get-Item -LiteralPath $statePath).LastWriteTimeUtc -ge $SinceUtc){return}
  }
  Start-Sleep -Milliseconds 500
 }
 throw 'Shell integration did not finish within 300 seconds.'
}
function Run-Setup([string]$Extra,[string]$Log){
 $arguments='/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOICONS /NOCLOSEAPPLICATIONS /DIR="'+$install+'" /TASKS="shellmenu,fileassoc" /LOG="'+(Join-Path $fixture $Log)+'" '+$Extra
 $startUtc=[datetime]::UtcNow
 $process=Start-Process -FilePath $SetupPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
 if(!$process.WaitForExit(120000)){throw 'Installer timed out.'}
 Check ($process.ExitCode -eq 0) "setup exit code ($Log)"
 Wait-Integration $startUtc
}
function Uninstall {
 if(!(Test-Path -LiteralPath $uninstallRegistry)){return}
 $uninstaller=Join-Path $install 'Uninstall/unins000.exe'
 if(Test-Path -LiteralPath $uninstaller){
  $process=Start-Process -FilePath $uninstaller -ArgumentList ('/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="'+(Join-Path $fixture 'uninstall.log')+'"') -WindowStyle Hidden -PassThru
  if(!$process.WaitForExit(60000)){throw 'Uninstaller timed out.'}
  if($process.ExitCode -ne 0){throw "Uninstall failed: $($process.ExitCode)"}
 }
}
try{
 $activityFolder=Join-Path $env:LOCALAPPDATA 'New7z';New-Item -ItemType Directory -Path $activityFolder -Force | Out-Null
 $activityPath=Join-Path $activityFolder 'activity.lock'
 $activity=[IO.FileStream]::new($activityPath,[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::ReadWrite)
 try{
  $blocked=Start-Process -FilePath $SetupPath -ArgumentList ('/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="'+$install+'" /LOG="'+(Join-Path $fixture 'blocked-install.log')+'"') -WindowStyle Hidden -PassThru
  if(!$blocked.WaitForExit(60000)){throw 'Blocked installer timed out.'}
  Check ($blocked.ExitCode -ne 0) 'installer refuses to interrupt an active task'
  Check (!(Test-Path -LiteralPath "$install/Versions")) 'blocked installation leaves runtime files untouched'
 }finally{$activity.Dispose()}
 # The test owns a temporary registry namespace after taking restorable snapshots.
 # Otherwise a foreign legacy ProgID correctly survives our scoped uninstall.
 foreach($path in $ownKeys){$registry.DeleteSubKeyTree($path,$false)}
 Run-Setup '' 'install-modern.log'
 $state=Get-Content -LiteralPath "$install/installation.json" -Raw | ConvertFrom-Json
 Check ($state.Version -eq $manifest.Version) 'installation state records the installed version'
 Check ($state.MenuMode -in @('modern','classic')) 'menu mode recorded'
 $runtime=$state.RuntimeDirectory
 Check ($runtime.StartsWith($install+'\',[StringComparison]::OrdinalIgnoreCase)) 'runtime is inside selected directory'
 foreach($file in @('New7z.App.exe','New7z.Core.dll','resources.pri','MainWindow.xbf','ShellTaskWindow.xbf','7z.dll','New7z.Native.dll','New7z.Shell.dll','Assets/New7z.ico','Licenses/Source/7z2605-src.7z','Licenses/New7z-MIT.txt','Installer/Integrate-Shell.ps1')){Check (Test-Path -LiteralPath (Join-Path $runtime $file)) "installed $file"}
 if($state.MenuMode -eq 'modern'){
  Check (!(Test-Path -LiteralPath 'HKCU:/Software/Classes/Directory/shell/New7z')) 'modern menu does not add a duplicate classic entry'
  Check (!(Test-Path -LiteralPath 'HKCU:/Software/Classes/CLSID/{642CF40A-831E-42A9-AC63-F5A0ABDD5C18}')) 'modern menu does not register the classic COM class'
 } else {
  $server=Get-ItemPropertyValue -LiteralPath 'HKCU:/Software/Classes/CLSID/{642CF40A-831E-42A9-AC63-F5A0ABDD5C19}/InprocServer32' -Name '(default)'
  Check ($server -eq "$runtime\New7z.Shell.dll") 'compatible COM uses separate class and installed DLL'
  Check ((Get-ItemPropertyValue -LiteralPath 'HKCU:/Software/Classes/Directory/shell/New7z.SmartExtract' -Name ExplorerCommandHandler) -eq '{642CF40A-831E-42A9-AC63-F5A0ABDD5C1A}') 'classic flat verb uses the installed handler'
 }
 Check ((Get-ItemPropertyValue -LiteralPath 'HKCU:/Software/RegisteredApplications' -Name New7z) -eq 'Software\New7z\Capabilities') 'Windows Default Apps registration'
 Check ((Get-ItemPropertyValue -LiteralPath 'HKCU:/Software/Classes/New7z.7z/shell/open/command' -Name '(default)') -eq ('"'+$runtime+'\New7z.App.exe" "%1"')) 'archive open command quotes Unicode and space paths'
 foreach($extension in $archiveExtensions){
  Check ((Get-ItemPropertyValue -LiteralPath 'HKCU:/Software/New7z/Capabilities/FileAssociations' -Name $extension) -eq "New7z$extension") "default-app capability $extension"
  $key=$registry.OpenSubKey("Software\Classes\$extension\OpenWithProgids")
  try{Check ($key.GetValueNames().Contains("New7z$extension")) "Open With registration $extension"}finally{$key.Dispose()}
  $expectedIcon=if(Test-Path -LiteralPath "$runtime\Assets\Formats\$($extension.Substring(1)).ico"){"$runtime\Assets\Formats\$($extension.Substring(1)).ico"}else{"$runtime\Assets\New7z.ico"}
  Check ((Get-ItemPropertyValue -LiteralPath "HKCU:/Software/Classes/New7z$extension/DefaultIcon" -Name '(default)') -eq $expectedIcon) "format icon $extension"
 }
 $repairScript="$runtime/Installer/Integrate-Shell.ps1"
 if($state.MenuMode -eq 'modern'){
  $legacyClass=$registry.CreateSubKey('Software\Classes\CLSID\{642CF40A-831E-42A9-AC63-F5A0ABDD5C18}\InprocServer32')
  try{$legacyClass.SetValue('',"$install\legacy\New7z.Shell.dll")}finally{$legacyClass.Dispose()}
  $legacyMenu=$registry.CreateSubKey('Software\Classes\Directory\shell\New7z')
  try{$legacyMenu.SetValue('ExplorerCommandHandler','{642CF40A-831E-42A9-AC63-F5A0ABDD5C18}')}finally{$legacyMenu.Dispose()}
  & "$env:WINDIR/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $repairScript -Action Repair -InstallRoot $install -RuntimeDirectory $runtime
  $flatMenuPresent=@($classicVerbNames | Where-Object {Test-Path -LiteralPath "HKCU:/Software/Classes/Directory/shell/New7z.$_"}).Count -gt 0
  Check ($LASTEXITCODE -eq 0 -and !(Test-Path -LiteralPath 'HKCU:/Software/Classes/Directory/shell/New7z') -and !$flatMenuPresent -and !(Test-Path -LiteralPath 'HKCU:/Software/Classes/CLSID/{642CF40A-831E-42A9-AC63-F5A0ABDD5C18}')) 'settings repair removes the duplicate classic menu in modern mode'
 } else {
  $registry.DeleteSubKeyTree('Software\Classes\Directory\shell\New7z',$false)
  & "$env:WINDIR/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $repairScript -Action Repair -InstallRoot $install -RuntimeDirectory $runtime
  Check ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath 'HKCU:/Software/Classes/Directory/shell/New7z.SmartExtract') -and !(Test-Path -LiteralPath 'HKCU:/Software/Classes/Directory/shell/New7z')) 'settings repair restores the flat folder menu'
 }
 $registry.DeleteSubKeyTree('Software\New7z\Capabilities',$false)
 & "$env:WINDIR/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $repairScript -Action Associate -InstallRoot $install -RuntimeDirectory $runtime
 Check ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath 'HKCU:/Software/New7z/Capabilities/FileAssociations')) 'settings repair restores Default Apps capabilities'
 $source=Join-Path $fixture 'source';New-Item -ItemType Directory -Path $source | Out-Null
 Set-Content -LiteralPath "$source/中文 说明.txt" -Value 'Published app text and image verification.' -Encoding utf8
 Copy-Item -LiteralPath "$projectRoot/图标/logo.png" -Destination "$source/预览.png"
 $archive=Join-Path $fixture '验证.7z'
 & "$projectRoot/7zSdk/bin/x64/7zr.exe" a $archive $source -mx=1 | Out-Null
 if($LASTEXITCODE){throw 'Verification archive creation failed.'}
 $reportPath=Join-Path $fixture 'published-ui.json'
 $start=[Diagnostics.ProcessStartInfo]::new("$runtime/New7z.App.exe")
 $start.WorkingDirectory=$runtime;$start.UseShellExecute=$false;$start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
 foreach($arg in @('--verify-ui',$archive,$reportPath)){$start.ArgumentList.Add($arg)}
 $start.Environment['PATH']="$env:WINDIR\System32;$env:WINDIR";$start.Environment['DOTNET_ROOT']=Join-Path $fixture 'no-dotnet';$start.Environment['DOTNET_MULTILEVEL_LOOKUP']='0'
 $appProcess=[Diagnostics.Process]::Start($start)
 if(!$appProcess.WaitForExit(45000)){throw 'Published UI diagnostic timed out.'}
 Check ($appProcess.ExitCode -eq 0 -and (Test-Path $reportPath)) 'installed app starts with bundled runtime and no SDK on PATH'
 $appProcess=$null;$report=Get-Content $reportPath -Raw | ConvertFrom-Json
 if($report.Result -ne 'PASS'){throw ('Published UI diagnostics failed: '+$report.Error)}
 Check ($report.ArchiveBinding -and $report.Text -and $report.Image) 'trimmed settings, XAML bindings, text and image preview'
 # --verify-ui deliberately skips normal startup side effects. Start the app normally
 # before checking language persistence; a clean runner has no pre-existing preference.
 $normalStart=[Diagnostics.ProcessStartInfo]::new("$runtime/New7z.App.exe")
 $normalStart.WorkingDirectory=$runtime;$normalStart.UseShellExecute=$false;$normalStart.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
 $appProcess=[Diagnostics.Process]::Start($normalStart)
 $menuLanguage=$null
 for($attempt=0;$attempt -lt 100;$attempt++){
  $appProcess.Refresh()
  if($appProcess.HasExited){throw 'Installed app exited during normal startup.'}
  $menuLanguage=(Get-ItemProperty -LiteralPath 'HKCU:/Software/New7z/Explorer' -Name Language -ErrorAction SilentlyContinue).Language
  if($appProcess.MainWindowHandle -ne [IntPtr]::Zero -and $menuLanguage -in @('zh','en')){break}
  Start-Sleep -Milliseconds 100
 }
 Check ($menuLanguage -in @('zh','en')) 'app records Explorer menu language'
 if(!$appProcess.CloseMainWindow() -or !$appProcess.WaitForExit(10000)){throw 'Installed app did not close after normal startup verification.'}
 Capture-Preferences
 $oldRuntime=Join-Path $install 'Versions/0.0.9-oldtest'
 New-Item -ItemType Directory -Path $oldRuntime -Force | Out-Null
 Set-Content -LiteralPath (Join-Path $oldRuntime 'old.txt') -Value 'old version'
 $dumpDir=Join-Path $env:LOCALAPPDATA 'CrashDumps'
 $testDump=Join-Path $dumpDir 'New7z.App.exe.999999.dmp'
 New-Item -ItemType Directory -Path $dumpDir -Force | Out-Null
 Set-Content -LiteralPath $testDump -Value 'test dump'
 Run-Setup '/CLASSICMENU=1' 'upgrade-classic.log'
 Check (!(Test-Path -LiteralPath $oldRuntime)) 'upgrade removes previous runtime directories'
 Check (!(Test-Path -LiteralPath $testDump)) 'upgrade removes New7z crash dumps'
 $state=Get-Content -LiteralPath "$install/installation.json" -Raw | ConvertFrom-Json
 Check ($state.MenuMode -eq 'classic') 'compatible-only install works without modern package'
 for($i=0;$i -lt $classicVerbNames.Count;$i++){
  foreach($type in @('*','Directory')){
   $handler=Get-ItemPropertyValue -LiteralPath "HKCU:/Software/Classes/$type/shell/New7z.$($classicVerbNames[$i])" -Name ExplorerCommandHandler
   Check ($handler -eq $classicClassIds[$i]) "classic first-level menu $type $($classicVerbNames[$i])"
  }
 }
 Check ((Get-ItemPropertyValue -LiteralPath $uninstallRegistry -Name DisplayVersion) -eq $manifest.Version) 'upgrade retains one test uninstall registration'
 Check (((Get-ItemProperty -LiteralPath 'HKCU:/Software/New7z/Explorer' -Name Language -ErrorAction SilentlyContinue).Language) -eq $menuLanguage) 'upgrade preserves Explorer menu language'
 $activity=[IO.FileStream]::new($activityPath,[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::ReadWrite)
 try{
  $blocked=Start-Process -FilePath (Join-Path $install 'Uninstall/unins000.exe') -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -WindowStyle Hidden -PassThru
  if(!$blocked.WaitForExit(60000)){throw 'Blocked uninstaller timed out.'}
  Check ($blocked.ExitCode -ne 0 -and (Test-Path -LiteralPath "$runtime/New7z.App.exe")) 'uninstaller refuses to interrupt an active task'
 }finally{$activity.Dispose()}
 Uninstall
 Check (!(Test-Path -LiteralPath $uninstallRegistry)) 'uninstall removes only test product registration'
 foreach($path in @('HKCU:/Software/Classes/*/shell/New7z','HKCU:/Software/Classes/Directory/shell/New7z','HKCU:/Software/Classes/New7z.Archive','HKCU:/Software/New7z/Capabilities')){Check (!(Test-Path -LiteralPath $path)) "uninstall removes $path"}
 foreach($type in @('*','Directory')){foreach($name in $classicVerbNames){Check (!(Test-Path -LiteralPath "HKCU:/Software/Classes/$type/shell/New7z.$name")) "uninstall removes flat menu $type $name"}}
 foreach($classId in $classicClassIds){Check (!(Test-Path -LiteralPath "HKCU:/Software/Classes/CLSID/$classId")) "uninstall removes flat menu class $classId"}
 foreach($extension in $archiveExtensions){Check (!(Test-Path -LiteralPath "HKCU:/Software/Classes/New7z$extension")) "uninstall removes ProgID $extension"}
 $key=$registry.OpenSubKey('Software\RegisteredApplications');try{Check (!$key.GetValueNames().Contains('New7z')) 'uninstall removes owned Default Apps entry'}finally{$key.Dispose()}
 Check (!(Test-Path -LiteralPath "$runtime/New7z.App.exe")) 'uninstall removes installed executable'
 Check ((Preferences -ExceptCompressMenu) -eq $preferencesBefore) 'upgrade and uninstall preserve menu preferences'
 Check (((Get-ItemProperty -LiteralPath 'HKCU:/Software/New7z/Explorer' -Name Language -ErrorAction SilentlyContinue).Language) -eq $menuLanguage) 'uninstall preserves Explorer menu language'
 $compressPreference=$registry.OpenSubKey('Software\New7z\Explorer')
 try{$compressValue=if($compressPreference){$compressPreference.GetValue('HideWindowsCompressMenu')}else{$null}}finally{if($compressPreference){$compressPreference.Dispose()}}
 Check ($null -eq $compressValue -or $compressValue -eq 0) 'uninstall clears the Windows compression menu preference'
}finally{
 if($appProcess){$appProcess.Refresh();if(!$appProcess.HasExited){Stop-Process -Id $appProcess.Id -ErrorAction SilentlyContinue}}
 try{Uninstall}finally{
  foreach($path in $ownKeys){$registry.DeleteSubKeyTree($path,$false)}
  foreach($backup in $backups){& reg.exe import $backup.File | Out-Null;if($LASTEXITCODE){throw 'Cannot restore original integration.'}}
  foreach($entry in $valueBackups){
   if($entry.Had){$key=$registry.CreateSubKey($entry.Path);try{$value=$entry.Value;if($null -eq $value -and $entry.Kind -in @([Microsoft.Win32.RegistryValueKind]::None,[Microsoft.Win32.RegistryValueKind]::Binary)){$value=[byte[]]@()};$key.SetValue($entry.Name,$value,$entry.Kind)}finally{$key.Dispose()}}
   else{$key=$registry.OpenSubKey($entry.Path,$true);if($key){try{$key.DeleteValue($entry.Name,$false)}finally{$key.Dispose()}}}
  }
  foreach($package in $oldPackages){
   $currentPackage=Get-AppxPackage -Name New7z.ContextMenu | Where-Object {$_.PackageFullName -eq $package.PackageFullName -and $_.InstallLocation -eq $package.InstallLocation -and $_.Status -eq 'Ok'} | Select-Object -First 1
   if($currentPackage){continue}
   if((Split-Path $package.InstallLocation -Leaf) -eq 'ShellIdentity'){$external=Split-Path $package.InstallLocation -Parent;$identity=Join-Path $package.InstallLocation 'AppxManifest.xml'}
   elseif($originalState -and $originalState.PackageFullName -eq $package.PackageFullName){$external=$originalState.RuntimeDirectory;$identity=Join-Path $external 'ShellIdentity/AppxManifest.xml'}
   elseif($package.InstallLocation -eq (Join-Path $projectRoot 'artifacts/shell-package')){$external=Join-Path $projectRoot 'artifacts/app';$identity=Join-Path $package.InstallLocation 'AppxManifest.xml'}
   else{throw "Cannot locate original package runtime: $($package.InstallLocation)"}
   Add-AppxPackage -Register $identity -ExternalLocation $external -ErrorAction Stop
  }
  if(Test-Path -LiteralPath $shortcutBackup){Copy-Item -LiteralPath $shortcutBackup -Destination $shortcut -Force}
 }
}
[pscustomobject]@{Result='PASS';Checks=$checks;Fixture=$fixture;Installer=$SetupPath;OriginalIntegrationRestored=$true} | ConvertTo-Json -Depth 4 | Tee-Object -FilePath "$projectRoot/docs/installer-tests.json"
