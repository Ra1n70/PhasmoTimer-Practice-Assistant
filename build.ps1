$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
if (Get-Process -Name PhasmoTimer -ErrorAction SilentlyContinue) { throw 'Close PhasmoTimer before building.' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskSdk=Join-Path $PSScriptRoot 'tools\sdk\dotnet.exe'
if (-not (Test-Path -LiteralPath $taskSdk)) {
    $taskCommand=Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $taskCommand) { throw 'Install the .NET 6 SDK and ensure dotnet is on PATH.' }
    $taskSdk=$taskCommand.Source
}
& $taskSdk build .\src\Desktop\Desktop.csproj -c Release --configfile .\NuGet.Config
if($LASTEXITCODE -ne 0){throw 'Desktop build failed'}
& $taskSdk build .\src\Tests\Tests.csproj -c Release --configfile .\NuGet.Config
if($LASTEXITCODE -ne 0){throw 'Test build failed'}
& $taskSdk .\src\Tests\bin\Release\net6.0\Tests.dll
if($LASTEXITCODE -ne 0){throw 'Tests failed'}
$taskOutput=Join-Path $PSScriptRoot 'src\Desktop\bin\Release\net6.0-windows'
foreach($taskName in @('PhasmoTimer.exe','PhasmoTimer.dll','PhasmoTimer.deps.json','PhasmoTimer.runtimeconfig.json','Core.dll')){
    Copy-Item -LiteralPath (Join-Path $taskOutput $taskName) -Destination $PSScriptRoot -Force
}
Write-Output 'Built and verified PhasmoTimer.exe.'
