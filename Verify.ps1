$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
Add-Type -Path "$pwd\src\MsiTest.cs"
$setup="$pwd\dist\PeekStats-Setup-x64.exe"
$dir="$pwd\build\verify"
New-Item -ItemType Directory -Force $dir | Out-Null
$assembly=[Reflection.Assembly]::LoadFile($setup)
$stream=$assembly.GetManifestResourceStream("PeekStats.msi")
$msi="$dir\payload.msi"
$output=[IO.File]::Create($msi)
try{$stream.CopyTo($output)}finally{$output.Dispose();$stream.Dispose()}
if((Get-FileHash $msi).Hash -ne (Get-FileHash build\PeekStats.msi).Hash){throw 'Embedded MSI mismatch'}
[MsiTest]::ExtractCab($msi,"$dir\payload.cab")
& "$env:SystemRoot\System32\expand.exe" "$dir\payload.cab" '-F:*' $dir | Out-Null
if($LASTEXITCODE){throw 'Cannot extract cabinet'}
$checked=0
foreach($line in (Get-Content build\cab.ddf)){
    if($line -match '^"([^"]+)" (\w+)$'){
        if((Get-FileHash $Matches[1]).Hash -ne (Get-FileHash "$dir\$($Matches[2])").Hash){throw "Mismatch $line"}
        $checked++
    }
}
if($checked -ne 11){throw 'Payload list incomplete'}
Write-Output "Verified $checked embedded files"
[void][MsiTest]::MsiSetInternalUI(2,[IntPtr]::Zero)
[uint32]$h=0
if([MsiTest]::MsiOpenPackageEx($msi,1,[ref]$h)){throw 'Cannot open package'}
try{
    foreach($a in 'LaunchConditions','CostInitialize','FileCost','CostFinalize'){
        $code=[MsiTest]::MsiDoAction($h,$a)
        if($code){throw "$a failed $code"}
    }
    foreach($name in 'APP','NETDIR','ProductName','ServicePackLevel'){
        $str=New-Object Text.StringBuilder 512
        $size=512
        [void][MsiTest]::MsiGetProperty($h,$name,$str,[ref]$size)
        if($name -eq 'ProductName' -and $str.ToString() -cne 'PeekStats'){throw 'Unexpected product name'}
        if($name -eq 'APP' -and $str.ToString() -ne "$env:ProgramFiles\PeekStats\"){throw 'Unexpected install path'}
        if($name -eq 'NETDIR' -and $str.ToString() -ne "$env:ProgramFiles\PeekStats\Sensors\runtimes\win\lib\net10.0\"){throw 'Unexpected runtime path'}
        "$name $str"
    }
}finally{[void][MsiTest]::MsiCloseHandle($h)}
# Recreate the runtime layout exclusively from the embedded cabinet.
$staged="$dir\Sensors"
New-Item -ItemType Directory -Force "$staged\runtimes\win\lib\net10.0" | Out-Null
Copy-Item "$dir\Probe" "$staged\CpuProbe.dll" -Force
Copy-Item "$dir\Runtime" "$staged\CpuProbe.runtimeconfig.json" -Force
Copy-Item "$dir\Manage" "$staged\runtimes\win\lib\net10.0\System.Management.dll" -Force
Copy-Item "$dir\Libre" "$staged\LibreHardwareMonitorLib.dll" -Force
Copy-Item "$dir\Hid" "$staged\HidSharp.dll" -Force
if(Get-Command dotnet -ErrorAction SilentlyContinue){
    dotnet "$staged\CpuProbe.dll" "$staged"
    if($LASTEXITCODE){throw 'Sensor helper failed'}
}
Set-Location build
& $setup --preview | Out-Null
if($LASTEXITCODE){throw 'Preview failed'}
.\PeekStats.exe check | Select-Object -Last 1
if($LASTEXITCODE){throw 'Self-test failed'}
