param([string]$OutDir=(Join-Path $PSScriptRoot 'build'))
$ErrorActionPreference='Stop'
$compiler="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if(!(Test-Path $compiler)){throw 'Install the .NET Framework 4.x x64 development tools.'}
$null=New-Item $OutDir -ItemType Directory -Force
$OutDir=(Resolve-Path $OutDir).Path
function Compile-Sample([string]$name,[string[]]$sources){
  & $compiler /nologo /warnaserror+ /target:exe "/out:$OutDir\$name.exe" @sources
  if($LASTEXITCODE){throw "Compiler failed for $name"}
}
Push-Location $PSScriptRoot
try{
 Compile-Sample FakeLink @('FakeLink.cs')
 Compile-Sample OnlineSample @('OnlineSample.cs','OnlineLink.cs')
 Compile-Sample SampleTests @('SampleTests.cs','OnlineLink.cs')
 Write-Host "Sample built in $OutDir"
 & "$OutDir\SampleTests.exe"
 if($LASTEXITCODE){throw 'Tests failed'}
}finally{Pop-Location}
