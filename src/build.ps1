[CmdletBinding()]
param([switch]$Test,[switch]$Probe,[switch]$Package,[string]$OutDir=(Join-Path $PSScriptRoot '..\dist'))
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(-not [Environment]::Is64BitOperatingSystem){throw 'Windows x64 required'}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
$OutDir=[IO.Path]::GetFullPath($OutDir)
$build=Join-Path $OutDir 'build'
$null=New-Item -ItemType Directory -Path $build -Force
$env:TEMP=$env:TMP=$build
$shared=@('Core.cs','Windows.cs','Storage.cs','Assistant.cs','Protocol.cs','Window.cs','Control.cs')
function Invoke-CampusCompile([string]$Name,[string[]]$Sources,[string]$Target='exe') {
 $output=Join-Path $build $Name
 & $compiler /nologo /optimize+ /platform:x64 /codepage:65001 /warn:4 /warnaserror+ /r:System.Security.dll /r:System.Web.Extensions.dll /win32manifest:app.manifest "/win32icon:$build\Campus.ico" "/target:$Target" "/out:$output" @Sources
 if($LASTEXITCODE -ne 0){throw "Compile failed $Name"}
}
function Invoke-CampusTest([string]$Name) {
 Push-Location $build
 try {
  & (Join-Path $build $Name) | Tee-Object -FilePath "$Name.log"
  if ($LASTEXITCODE -ne 0){throw "Test failed $Name"}
 } finally { Pop-Location }
}
Push-Location $PSScriptRoot
try {
 & (Join-Path $PSScriptRoot 'Icon.ps1') (Join-Path $build 'Campus.ico')
 Invoke-CampusCompile 'Campus21.exe' ($shared+'Program.cs') 'winexe'
 if($Test){
  Invoke-CampusCompile 'Tests.exe' @('Core.cs','Tests.cs')
  Invoke-CampusTest 'Tests.exe'
  Invoke-CampusCompile 'Integration.exe' ($shared+'Integration.cs')
  Invoke-CampusTest 'Integration.exe'
  Invoke-CampusCompile 'LayoutTest.exe' ($shared+'LayoutTest.cs')
  Invoke-CampusTest 'LayoutTest.exe'
 }
 if($Probe){
  Invoke-CampusCompile 'Probe.exe' @('Core.cs','Windows.cs','Probe.cs')
  Invoke-CampusTest 'Probe.exe'
 }
 $exe=Join-Path $OutDir 'Campus21.exe'
 Copy-Item -LiteralPath (Join-Path $build 'Campus21.exe') -Destination $exe -Force
 if($Package){
  $docs=@('使用说明.md','验收报告.md') | ForEach-Object {Join-Path $PSScriptRoot $_}
  Compress-Archive -LiteralPath (@($exe)+$docs) -DestinationPath (Join-Path $OutDir 'Campus-2.1-win-x64.zip') -Force
  Compress-Archive -LiteralPath $PSScriptRoot -DestinationPath (Join-Path $OutDir 'Campus-2.1-source.zip') -Force
 }
 Get-FileHash -LiteralPath $exe
} finally {
 Pop-Location
 $env:TEMP=$oldTemp
 $env:TMP=$oldTmp
}
