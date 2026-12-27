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
    foreach ($file in 'App.cs','Editor.cs','Engine.cs','Profile.cs','AimSession.cs','WindowSession.cs','ActivityLog.cs','Version.cs','build.ps1') {
        Copy-Item -LiteralPath (Join-Path $root $file) -Destination $scratch
    }
    $assets = New-Item -ItemType Directory -Path $scratch -Name 'assets'
    Copy-Item -LiteralPath (Join-Path $root 'assets\KeyWindow.ico') -Destination $assets.FullName
    $scriptPath = Join-Path $scratch 'build.ps1'
    $exe = Join-Path $scratch 'KeyWindow.exe'
    $app = Join-Path $scratch 'App.cs'
    $versionFile = Join-Path $scratch 'Version.cs'

    $base = Build-AndReadKeyWindowVersion
    if ((Build-AndReadKeyWindowVersion) -ne $base) { throw 'Unchanged rebuild bumped the version.' }
    Write-Output "PASS file and product metadata, stable rebuild at $base"

    [IO.File]::AppendAllText($app, "`r`n// Version regression test`r`n")
    $next = [version]::new($base.Major, $base.Minor, ($base.Build + 1))
    if ((Build-AndReadKeyWindowVersion) -ne $next -or (Build-AndReadKeyWindowVersion) -ne $next) {
        throw "Expected one patch increment to $next."
    }
    Write-Output "PASS one patch increment after a source edit, stable rebuild at $next"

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
