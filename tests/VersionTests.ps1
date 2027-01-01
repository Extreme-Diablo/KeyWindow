# Standalone regression check. Only a private project copy is compiled.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root 'build'
if (-not (Test-Path -LiteralPath $build)) {
    [void](New-Item -ItemType Directory -Path $build)
}
$parent = Get-Item -LiteralPath $build
if (-not $parent.PSIsContainer -or ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Expected a local build directory.'
}
$name = 'version-test-' + [Guid]::NewGuid().ToString('N')
$scratch = (New-Item -ItemType Directory -Path $build -Name $name).FullName
$oldTemp, $oldTmp = $env:TEMP, $env:TMP

function Build-AndReadKeyWindowVersion {
    & $scriptPath | Out-Null
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    $number = $info.ProductVersion
    if ($number -notmatch '^\d+\.\d+\.\d+$' -or $info.FileVersion -ne $number -or
        $info.ProductName -cne 'KeyWindow' -or
        [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString() -ne "$number.0") {
        throw "Invalid file, product or assembly metadata for '$number'."
    }
    return [version]$number
}

try {
    $env:TEMP = $env:TMP = $scratch
    foreach ($file in 'App.cs','Appearance.cs','Editor.cs','Engine.cs','Profile.cs','AimSession.cs','WindowSession.cs','ActivityLog.cs','Tray.cs','StopSchedule.cs','ParkingRecovery.cs','Diagnostics.cs','ScheduledReturn.cs','ReturnKeyDialog.cs','UpdateCheck.cs','HudPolicy.cs','HudCapture.cs','HudDetector.cs','HudMonitor.cs','HudSettings.cs','HudSettingsDialog.cs','HudPreview.cs','HudSnapshot.cs','HudScene.cs','HudOverlay.cs','HudOsd.cs','Version.cs','build.ps1') {
        Copy-Item -LiteralPath (Join-Path $root $file) -Destination $scratch
    }
    $assets = New-Item -ItemType Directory -Path $scratch -Name 'assets'
    Copy-Item -LiteralPath (Join-Path $root 'assets\KeyWindow.ico') -Destination $assets.FullName
    $data = New-Item -ItemType Directory -Path $scratch -Name 'resources'
    Copy-Item -LiteralPath (Join-Path $root 'resources\HudTemplates.bin') -Destination $data.FullName
    Copy-Item -LiteralPath (Join-Path $root 'resources\HudScenes.bin') -Destination $data.FullName
    $scriptPath = Join-Path $scratch 'build.ps1'
    $exe = Join-Path $scratch 'KeyWindow.exe'
    $app = Join-Path $scratch 'App.cs'
    $versionFile = Join-Path $scratch 'Version.cs'

    $base = Build-AndReadKeyWindowVersion
    if ((Build-AndReadKeyWindowVersion) -ne $base) { throw 'Unchanged rebuild bumped the version.' }
    Write-Output "PASS file and product metadata, stable rebuild at $base"

    # A change to embedded correlation data affects runtime recognition.
    foreach ($resource in 'HudTemplates.bin','HudScenes.bin') {
        $inputFile = Join-Path $data.FullName $resource
        $bytes = [IO.File]::ReadAllBytes($inputFile)
        $bytes[-1] = $bytes[-1] -bxor 1
        [IO.File]::WriteAllBytes($inputFile,$bytes)
        $updated = Build-AndReadKeyWindowVersion
        if ($updated -le $base -or (Build-AndReadKeyWindowVersion) -ne $updated) {
            throw "Changes to $resource must advance the app version exactly once."
        }
        Write-Output "PASS embedded $resource bytes participate in version changes"
        $base = $updated
    }

    # Seed the private copy only, keeping its current source fingerprint for each case.
    $cases = [ordered]@{
        '1.0.9' = '1.1.0'
        '1.1.0' = '1.1.1'
        '1.1.9' = '1.2.0'
        '1.9.9' = '2.0.0'
        '9.9.9' = '10.0.0'
    }
    foreach ($from in $cases.Keys) {
        $next = [version]$cases[$from]
        $metadata = [IO.File]::ReadAllText($versionFile)
        $metadata = $metadata -replace 'const string Number = "\d+\.\d+\.\d+";', ('const string Number = "' + $from + '";')
        [IO.File]::WriteAllText($versionFile, $metadata)
        [IO.File]::AppendAllText($app, "`n// Version regression test $from`n")
        $actual = Build-AndReadKeyWindowVersion
        if ($actual -ne $next) { throw "Expected $from -> $next, got $actual." }
        if ((Build-AndReadKeyWindowVersion) -ne $next) { throw "Rebuild changed $next." }
        Write-Output "PASS source edit $from -> $next, stable rebuild"
    }

    $beforeExe = (Get-FileHash -LiteralPath $exe).Hash
    $beforeVersion = (Get-FileHash -LiteralPath $versionFile).Hash
    [IO.File]::AppendAllText($app, "`r`n#error Intentional compile failure`r`n")
    $failed = $false
    try { & $scriptPath | Out-Null } catch { $failed = $true }
    if (-not $failed -or (Get-FileHash -LiteralPath $exe).Hash -ne $beforeExe -or
        (Get-FileHash -LiteralPath $versionFile).Hash -ne $beforeVersion) {
        throw 'Failed compilation did not preserve the last successful build.'
    }
    Write-Output 'PASS failed build preserves the executable and version record'
} finally {
    $env:TEMP, $env:TMP = $oldTemp, $oldTmp
    $dir = Get-Item -LiteralPath $scratch
    if ($dir.Parent.FullName -ne $parent.FullName -or $dir.Name -ne $name -or
        ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Refusing to clean an unexpected directory.'
    }
    Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
