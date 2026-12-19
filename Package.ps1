$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$files=@(
    @('Watch','APP','SYSWATCH.EXE|SystemWatch.exe','build\SystemWatch.exe'),
    @('Guide','APP','Guide.txt','Guide.txt'),
    @('Notices','APP','Notices.txt','Notices.txt'),
    @('Apache','APP','APACHE.TXT|Apache-2.0.txt','vendor\Apache-2.0.txt'),
    @('Mozilla','APP','MPL.TXT|MPL-2.0.txt','vendor\MPL-2.0.txt'),
    @('Probe','SENSORS','CpuProbe.dll','build\CpuProbe.dll'),
    @('Runtime','SENSORS','CPUCONF.JSN|CpuProbe.runtimeconfig.json','src\CpuProbe.runtimeconfig.json'),
    @('Libre','SENSORS','LIBRE.DLL|LibreHardwareMonitorLib.dll','vendor\LibreHardwareMonitorLib.dll'),
    @('Hid','SENSORS','HidSharp.dll','vendor\HidSharp.dll'),
    @('Manage','NETDIR','MGMT.DLL|System.Management.dll','vendor\System.Management.dll'),
    @('License','APP','LICENSE.TXT','LICENSE')
)
$ddf=@('.OPTION EXPLICIT','.Set CabinetNameTemplate=media.cab','.Set DiskDirectoryTemplate=build','.Set Cabinet=ON','.Set Compress=ON','.Set CompressionType=MSZIP','.Set MaxDiskSize=0','.Set InfFileName=build\media.inf','.Set RptFileName=build\media.rpt')
foreach($f in $files){$ddf+='"'+$f[3]+'" '+$f[0]}
$ddf | Set-Content build\cab.ddf -Encoding ASCII
& "$env:SystemRoot\System32\makecab.exe" /V1 /F build\cab.ddf | Out-Null
if($LASTEXITCODE){throw 'Cabinet build failed'}
function Invoke-InstallerMethod($obj,$method,[object[]]$parameters){
    $obj.GetType().InvokeMember($method,'InvokeMethod',$null,$obj,$parameters)
}
function Set-InstallerProperty($obj,$name,[object[]]$parameters){
    $obj.GetType().InvokeMember($name,'SetProperty',$null,$obj,$parameters)
}
$installer=New-Object -ComObject WindowsInstaller.Installer
$base="$pwd\build"
$msi="$base\SystemWatch.msi"
$db=Invoke-InstallerMethod $installer OpenDatabase @($msi,3)
function Add-Table($name,$columns,$types,$keys,$rows){
    $data=@($columns,$types,("$name|"+$keys))+$rows
    $data | ForEach-Object {$_.Replace('|',"`t").Replace('~','|')} | Set-Content "$base\$name.idt" -Encoding ASCII
    try{Invoke-InstallerMethod $db Import @($base,"$name.idt")}catch{throw "Cannot create $name. $_"}
}
$product='{7E5E8617-CA32-4181-81CC-B31469E0C3C2}'
$upgrade='{CDEBF321-BB66-41AB-98A8-EB87FF61DCC0}'
Add-Table Property 'Property|Value' 's72|l0' Property @(
    "ProductCode|$product","UpgradeCode|$upgrade",'ProductName|SystemWatch','ProductVersion|1.0.0','Manufacturer|SystemWatch',
    'ProductLanguage|1033','ALLUSERS|1','ARPNOMODIFY|1','INSTALLLEVEL|1','SecureCustomProperties|OLDPRODUCTS;NEWPRODUCTS;PRIORWATCH',
    'ARPCOMMENTS|SSD and performance overlays. Toggle with Ctrl + Shift + Alt + ;'
)
Add-Table Directory 'Directory|Directory_Parent|DefaultDir' 's72|S72|l255' Directory @(
    'TARGETDIR||SourceDir','ProgramFiles64Folder|TARGETDIR|.','APP|ProgramFiles64Folder|SYSWATCH~SystemWatch',
    'SENSORS|APP|Sensors','RUNTIMES|SENSORS|runtimes','WIN|RUNTIMES|win','LIB|WIN|lib','NETDIR|LIB|net10.0'
)
Add-Table Feature 'Feature|Feature_Parent|Title|Description|Display|Level|Directory_|Attributes' 's38|S38|L64|L255|I2|i2|S72|i2' Feature @('Core||SystemWatch|SystemWatch and sensor support|1|1|APP|0')
$components=@();$featureComponents=@();$entries=@();$seq=0
foreach($f in $files){
    $seq++
    $key=$f[0]
    $id='{2BB9D347-F98D-4187-83E8-57000000'+$seq.ToString('0000')+'}'
    $components+="$key|$id|$($f[1])|256||$key"
    $featureComponents+="Core|$key"
    $item=Get-Item -LiteralPath $f[3]
    $version=''
    if($key -in 'Watch','Probe'){$version='1.0.0.0'}
    $entries+="$key|$key|$($f[2].Replace('|','~'))|$($item.Length)|$version||512|$seq"
}
Add-Table Component 'Component|ComponentId|Directory_|Attributes|Condition|KeyPath' 's72|S38|s72|i2|S255|S72' Component $components
Add-Table FeatureComponents 'Feature_|Component_' 's38|s72' 'Feature_|Component_' $featureComponents
Add-Table File 'File|Component_|FileName|FileSize|Version|Language|Attributes|Sequence' 's72|s72|l255|i4|S72|S20|I2|i2' File $entries
Add-Table Media 'DiskId|LastSequence|DiskPrompt|Cabinet|VolumeLabel|Source' 'i2|i2|L64|S255|S32|S72' DiskId @("1|$seq||#media.cab||")
Add-Table Registry 'Registry|Root|Key|Name|Value|Component_' 's72|i2|l255|L255|L0|s72' Registry @('Autostart|2|Software\Microsoft\Windows\CurrentVersion\Run|SystemWatch|"[#Watch]"|Watch')
Add-Table ServiceInstall 'ServiceInstall|Name|DisplayName|ServiceType|StartType|ErrorControl|LoadOrderGroup|Dependencies|StartName|Password|Arguments|Component_|Description' 's72|s255|L255|i4|i4|i4|S255|S255|S255|S255|S255|s72|L255' ServiceInstall @('SystemWatch|SystemWatch|SystemWatch|16|2|32769|||||service|Watch|Local SSD, processor and frame monitoring for SystemWatch.')
Add-Table ServiceControl 'ServiceControl|Name|Event|Arguments|Wait|Component_' 's72|l255|i2|L255|I2|s72' ServiceControl @('SystemWatch|SystemWatch|163||1|Watch')
Add-Table Upgrade 'UpgradeCode|VersionMin|VersionMax|Language|Attributes|Remove|ActionProperty' 's38|S20|S20|S255|i4|S255|s72' 'UpgradeCode|VersionMin|VersionMax|Language|Attributes' @("$upgrade|0.0.0|1.0.0||256||OLDPRODUCTS","$upgrade|1.0.0|||258||NEWPRODUCTS")
Add-Table RegLocator 'Signature_|Root|Key|Name|Type' 's72|i2|s255|S255|I2' Signature_ @('WatchService|2|SYSTEM\CurrentControlSet\Services\SystemWatch|ImagePath|18')
Add-Table AppSearch 'Property|Signature_' 's72|s72' 'Property|Signature_' @('PRIORWATCH|WatchService')
Add-Table LaunchCondition 'Condition|Description' 's255|l255' Condition @(
    'Installed OR (VersionNT64 AND (VersionNT64 >= 1000 OR WindowsBuild >= 9600))|SystemWatch requires 64-bit Windows 10 or 11.',
    'Installed OR NOT NEWPRODUCTS|A newer SystemWatch is installed.',
    'Installed OR OLDPRODUCTS OR NOT PRIORWATCH|Another SystemWatch service is installed. Remove it first.'
)
$actions=@('FindRelatedProducts|25','AppSearch|50','LaunchConditions|100','CostInitialize|800','FileCost|900','CostFinalize|1000','MigrateFeatureStates|1200','InstallValidate|1400','InstallInitialize|1500','RemoveExistingProducts|1510','ProcessComponents|1600','UnpublishFeatures|1800','StopServices|1900','DeleteServices|2000','RemoveRegistryValues|2600','RemoveFiles|3500','InstallFiles|4000','WriteRegistryValues|5000','InstallServices|5800','StartServices|5900','RegisterUser|6000','RegisterProduct|6100','PublishFeatures|6300','PublishProduct|6400','InstallFinalize|6600')
Add-Table InstallExecuteSequence 'Action|Condition|Sequence' 's72|S255|I2' Action @($actions | ForEach-Object {$_.Replace('|','||')})
Add-Table InstallUISequence 'Action|Condition|Sequence' 's72|S255|I2' Action @('FindRelatedProducts||25','AppSearch||50','LaunchConditions||100','CostInitialize||800','FileCost||900','CostFinalize||1000','ExecuteAction||1300')
$view=Invoke-InstallerMethod $db OpenView @('INSERT INTO `_Streams` (`Name`,`Data`) VALUES (?,?)')
$record=Invoke-InstallerMethod $installer CreateRecord @(2)
Set-InstallerProperty $record StringData @(1,'media.cab')
Invoke-InstallerMethod $record SetStream @(2,"$base\media.cab")
Invoke-InstallerMethod $view Execute @($record)
Invoke-InstallerMethod $view Close @()
$summary=$db.GetType().InvokeMember('SummaryInformation','GetProperty',$null,$db,@(20))
$props=@{1=1252;2='Installation Database';3='SystemWatch';4='SystemWatch';7='x64;1033';9=([guid]::NewGuid().ToString('B').ToUpperInvariant());14=500;15=2;18='SystemWatch Setup'}
foreach($n in $props.Keys){Set-InstallerProperty $summary Property @($n,$props[$n])}
Invoke-InstallerMethod $summary Persist @()
Invoke-InstallerMethod $db Commit @()
