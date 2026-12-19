param([ValidateSet('All','Binaries','Msi','Setup','Checksum')][string]$Stage='All')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
New-Item -Type Directory -Force build,dist | Out-Null
$hashes=@{
    'LibreHardwareMonitorLib.dll'='984B539048880D37257A5EDEAB36378152C54943069F400D68A34565292D35DA'
    'System.Management.dll'='01F9360D110863F810431C4D29ADA0FCA89F267343D030E98AA823EA4C0C0EBB'
    'HidSharp.dll'='79F2BC8DDFF102E6DBEDE84B2C211A3AEA2ED675BF762FA0F02ECB65F61EE812'
}
foreach($name in $hashes.Keys){
    if((Get-FileHash -LiteralPath "vendor\$name").Hash -ne $hashes[$name]){throw "Unexpected dependency contents for $name"}
}
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if($Stage -in 'All','Binaries'){
    & $csc /nologo /platform:x64 /target:winexe /r:System.ServiceProcess.dll /r:System.Management.dll /win32icon:src\Watch.ico /out:build\SystemWatch.exe src\Watch.cs src\Sensors.cs src\Telemetry.cs src\Channel.cs src\CpuSources.cs src\Version.cs
    if($LASTEXITCODE){throw 'Monitor build failed'}
    & $csc /nologo /platform:x64 /target:exe /out:build\CpuProbe.dll src\CpuProbe.cs src\Version.cs
    if($LASTEXITCODE){throw 'Sensor build failed'}
}
if($Stage -in 'All','Msi'){
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\Package.ps1"
    if($LASTEXITCODE){throw 'MSI packaging failed'}
}
if($Stage -in 'All','Setup'){
    & $csc /nologo /platform:x64 /target:winexe /win32icon:src\Watch.ico /resource:build\SystemWatch.msi,SystemWatch.msi /out:dist\SystemWatch-Setup-x64.exe src\Version.cs src\Setup.cs
    if($LASTEXITCODE){throw 'Setup build failed'}
}
if($Stage -in 'All','Checksum'){
    Get-FileHash dist\SystemWatch-Setup-x64.exe | ForEach-Object { $_.Hash+'  SystemWatch-Setup-x64.exe' } | Set-Content dist\SHA256.txt -Encoding ASCII
}
