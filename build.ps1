param(
    [switch]$Test,
    [string]$ProfilePath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The .NET Framework C# compiler is missing.' }
if ($ProfilePath) { $ProfilePath = (Resolve-Path -LiteralPath $ProfilePath).Path }

# Only the inputs shipped in the application participate in version changes.
function Get-AppFingerprint {
    $hashes = foreach ($inputPath in ($sources + 'assets\KeyWindow.ico' + 'resources\HudTemplates.bin' + 'resources\HudScenes.bin')) {
        (Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::ASCII.GetBytes(($hashes -join '|'))
        return [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','')
    } finally { $sha.Dispose() }
}

$stage = Join-Path $PSScriptRoot ('build\stage-' + [guid]::NewGuid().ToString('N'))
$versionPath = Join-Path $PSScriptRoot 'Version.cs'
$exePath = Join-Path $PSScriptRoot 'KeyWindow.exe'
$stagedVersion = Join-Path $stage 'Version.cs'
$stagedExe = Join-Path $stage 'KeyWindow.exe'
$oldVersion = Join-Path $stage 'previous.cs'
$oldExe = Join-Path $stage 'previous.exe'
Push-Location -LiteralPath $PSScriptRoot
try {
    $sources = @('App.cs','Appearance.cs','Editor.cs','Engine.cs','Profile.cs','AimSession.cs','WindowSession.cs','ActivityLog.cs','Tray.cs','StopSchedule.cs','ParkingRecovery.cs','Diagnostics.cs','ScheduledReturn.cs','ReturnKeyDialog.cs','UpdateCheck.cs')
    $sources += 'HudPolicy.cs','HudCapture.cs','HudDetector.cs','HudMonitor.cs'
    $sources += 'HudSettings.cs','HudSettingsDialog.cs','HudPreview.cs','HudSnapshot.cs','HudScene.cs','HudOverlay.cs','HudOsd.cs'
    $options = @('/nologo','/codepage:65001','/warnaserror+','/optimize+','/reference:System.Net.Http.dll')
    $resources = @('/win32icon:assets\KeyWindow.ico','/resource:assets\KeyWindow.ico,KeyWindow.ico','/resource:resources\HudTemplates.bin,HudTemplates.bin')
    $resources += '/resource:resources\HudScenes.bin,HudScenes.bin'
    $previous = [IO.File]::ReadAllText($versionPath)
    if ($previous -notmatch 'const string Number = "(\d+\.\d+\.\d+)";') { throw 'Missing version in Version.cs' }
    $number = $Matches[1]
    if ($previous -notmatch 'Source SHA256: ([0-9a-f]{64})') { throw 'Missing fingerprint in Version.cs' }
    $lastHash = $Matches[1]
    $hash = Get-AppFingerprint
    $changed = $hash -ne $lastHash
    $metadata = $previous
    if ($changed) {
        $v = [version]$number
        # Keep the last two components as decimal digits, carrying into the major version.
        $major, $minor, $patch = $v.Major, $v.Minor, ($v.Build + 1)
        if ($patch -ge 10) { $patch = 0; $minor++ }
        if ($minor -ge 10) { $minor = 0; $major++ }
        $next = '{0}.{1}.{2}' -f $major,$minor,$patch
        $metadata = $previous.Replace($lastHash,$hash).Replace('"' + $number + '"','"' + $next + '"')
        $number = $next
    }
    [void][IO.Directory]::CreateDirectory($stage)
    [IO.File]::WriteAllText($stagedVersion,$metadata)
    & $compiler @options @resources /target:winexe "/out:$stagedExe" @sources $stagedVersion
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($stagedExe)
    if ($info.FileVersion -ne $number -or $info.ProductVersion -ne $number -or
        $info.ProductName -ne 'KeyWindow' -or [Reflection.AssemblyName]::GetAssemblyName($stagedExe).Version.ToString() -ne "$number.0") {
        throw 'The compiled version does not match Version.cs.'
    }
    if ($Test) {
        foreach ($name in 'HudTests','HudSettingsTests','HudOsdTests','ReturnConfirmationTests','WindowTests','FormTests','CrossProcess','SequenceTests','SessionTests','StartupTests','ReceiverTests','AimScheduleTests','ActivityTests','ParkingTests','StopScheduleTests','TrayTests','RecoveryTests','DiagnosticsTests','ReturnKeyDialogTests','ScheduledReturnTests','UpdateTests') {
            & $compiler @options @resources /target:exe "/out:tests\$name.exe" "/main:KeyWindow.$name" @sources $stagedVersion tests\TestProfiles.cs tests\TestHud.cs "tests\$name.cs"
            if ($LASTEXITCODE -ne 0) { throw "Test build failed for $name" }
            & ".\tests\$name.exe"
            if ($LASTEXITCODE -ne 0) { throw "Failed $name" }
        }
        & $compiler @options /target:exe /out:tests\ProfileTests.exe Profile.cs tests\TestProfiles.cs tests\ProfileTests.cs
        if ($LASTEXITCODE -ne 0) { throw 'Profile test build failed.' }
        if ($ProfilePath) { & '.\tests\ProfileTests.exe' $ProfilePath }
        else { & '.\tests\ProfileTests.exe' }
        if ($LASTEXITCODE -ne 0) { throw 'Profile tests failed.' }
    }
    if ((Get-AppFingerprint) -ne $hash -or [IO.File]::ReadAllText($versionPath) -cne $previous) {
        throw 'Build inputs changed. Please rebuild.'
    }
    # Publish only after compilation and any requested tests have passed.
    if ($changed) { [IO.File]::Replace($stagedVersion,$versionPath,$oldVersion) }
    try {
        if (Test-Path -LiteralPath $exePath) { [IO.File]::Replace($stagedExe,$exePath,$oldExe) }
        else { Move-Item -LiteralPath $stagedExe -Destination $exePath }
    } catch {
        if ($changed) { [IO.File]::Replace($oldVersion,$versionPath,$stagedVersion) }
        throw
    }
    Write-Output "Built KeyWindow.exe $number"
} finally {
    Pop-Location
    foreach ($file in $stagedExe,$stagedVersion,$oldExe,$oldVersion) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    if (Test-Path -LiteralPath $stage) { [IO.Directory]::Delete($stage,$false) }
}
