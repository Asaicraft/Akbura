[CmdletBinding()]
param(
    [string] $RuntimeIdentifier = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier,
    [string] $PackageVersion,
    [string] $PackageSource,
    [string] $RuntimeFrameworkVersion
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/Akbura.AotTest/Akbura.AotTest.csproj'
$output = Join-Path $root "artifacts/aot/$RuntimeIdentifier"
$arguments = @(
    'publish', $project, '--configuration', 'Release',
    '--runtime', $RuntimeIdentifier, '--output', $output
)
if ($PackageVersion) {
    $arguments += "-p:AkburaPackageVersion=$PackageVersion"
}
if ($PackageSource) {
    if (!$PackageVersion) { throw 'Specify -PackageVersion to test a package.' }
    $arguments += "-p:RestoreAdditionalProjectSources=$((Resolve-Path -LiteralPath $PackageSource).Path)"
}
if ($RuntimeFrameworkVersion) {
    $arguments += "-p:RuntimeFrameworkVersion=$RuntimeFrameworkVersion"
}

& dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw "Native AOT publish failed with exit code $LASTEXITCODE." }

$name = if ($IsWindows) { 'Akbura.AotTest.exe' } else { 'Akbura.AotTest' }
& (Join-Path $output $name) --require-native
if ($LASTEXITCODE -ne 0) { throw "Native AOT test failed with exit code $LASTEXITCODE." }
