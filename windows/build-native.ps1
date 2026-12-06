#requires -Version 7.0
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'artifacts\native'),
    # Optional portable linker setup. Normally Visual Studio Build Tools is detected by .NET.
    [string] $LinkerPath,
    [string] $NativeLibraryPath
)
$ErrorActionPreference = 'Stop'
$arguments = @(
    'publish', (Join-Path $PSScriptRoot 'DesktopDance.csproj'),
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-o', $OutputDirectory
)
$previousLib = $env:LIB
try {
    if ($LinkerPath) {
        if (-not (Test-Path -LiteralPath $LinkerPath -PathType Leaf)) { throw "Linker not found: $LinkerPath" }
        $arguments += '-p:IlcUseEnvironmentalTools=true'
        $arguments += "-p:CppLinker=$LinkerPath"
    }
    if ($NativeLibraryPath) { $env:LIB = $NativeLibraryPath }
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Native AOT publish failed: $LASTEXITCODE" }
    $exe = Join-Path $OutputDirectory 'DesktopDance.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw "Publish did not produce $exe" }
    $file = Get-Item -LiteralPath $exe
    "Native AOT: {0} ({1:N2} MiB)" -f $file.FullName, ($file.Length / 1MB)
}
finally { $env:LIB = $previousLib }
