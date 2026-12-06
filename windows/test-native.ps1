#requires -Version 7.0
param(
    [string] $Exe = (Join-Path $PSScriptRoot 'artifacts\native\DesktopDance.exe'),
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'artifacts\tests'),
    [switch] $Live,
    [switch] $Audio
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

# Prove that the delivered executable is an x64 native PE, not an apphost or managed assembly.
$bytes = [IO.File]::ReadAllBytes($Exe)
$peOffset = [BitConverter]::ToInt32($bytes, 0x3c)
if ([BitConverter]::ToUInt32($bytes, $peOffset) -ne 0x4550 -or
    [BitConverter]::ToUInt16($bytes, $peOffset + 4) -ne 0x8664) { throw 'Expected an x64 Windows PE executable' }
$cliDirectory = $peOffset + 24 + 112 + 14 * 8
if ([BitConverter]::ToUInt64($bytes, $cliDirectory) -ne 0) { throw 'Executable contains a CLR header; expected native code' }
$hash = (Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash
@(
    '[PASS] x64 native PE; CLR directory is empty'
    "Size: $($bytes.Length) bytes"
    "SHA256: $hash"
) | Set-Content -LiteralPath (Join-Path $OutputDirectory 'binary.txt') -Encoding utf8

function Start-TestProcess([string] $Mode, [string] $Directory) {
    # Use ProcessStartInfo.ArgumentList to preserve paths containing spaces.
    $info = [Diagnostics.ProcessStartInfo]::new($Exe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.ArgumentList.Add($Mode)
    $info.ArgumentList.Add($Directory)
    $process = [Diagnostics.Process]::Start($info)
    return $process
}
function Invoke-NativeTest([string] $Mode, [string] $Directory, [int] $TimeoutSeconds, [string] $Report) {
    New-Item -ItemType Directory -Path $Directory -Force | Out-Null
    $process = Start-TestProcess $Mode $Directory
    try {
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill()
            $process.WaitForExit()
            throw "$Mode timed out after $TimeoutSeconds seconds"
        }
        $path = Join-Path $Directory $Report
        if (Test-Path -LiteralPath $path) { Get-Content -LiteralPath $path -Encoding utf8 }
        if ($process.ExitCode -ne 0) { throw "$Mode failed with exit code $($process.ExitCode). See $path" }
        if (-not (Test-Path -LiteralPath $path)) { throw "$Mode did not produce its report" }
    }
    finally { $process.Dispose() }
}

Invoke-NativeTest '--selftest' (Join-Path $OutputDirectory 'selftest') 120 'selftest.txt'
if ($Audio) { Invoke-NativeTest '--audiotest' (Join-Path $OutputDirectory 'audio') 45 'audiotest.txt' }
if ($Live) {
    $liveDirectory = Join-Path $OutputDirectory 'live'
    Invoke-NativeTest '--livetest' $liveDirectory 240 'livetest.txt'
    $ready = Join-Path $liveDirectory 'hold-ready.txt'
    if (Test-Path -LiteralPath $ready) { Remove-Item -LiteralPath $ready }
    $hold = Start-TestProcess '--livetest-hold' $liveDirectory
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(90)
        while (-not (Test-Path -LiteralPath $ready) -and -not $hold.HasExited -and [DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 200
        }
        if (-not (Test-Path -LiteralPath $ready)) { throw 'Kill test never reached the dancing state' }
        $hold.Kill()
        if (-not $hold.WaitForExit(15000)) { throw 'Kill test process did not exit' }
        Invoke-NativeTest '--livetest-after' $liveDirectory 30 'livetest-kill.txt'
    }
    finally {
        if (-not $hold.HasExited) { $hold.Kill(); $hold.WaitForExit() }
        $hold.Dispose()
    }
}
Get-Content -LiteralPath (Join-Path $OutputDirectory 'binary.txt')
'All requested Native AOT tests passed.'
