# 빌드된 실행 파일과 배포용으로 지정한 파일만 압축한다.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$files = @('README.md', 'CHANGELOG.md', 'ini/연속키 예제.ini')
git -C $root ls-files --error-unmatch -- @files | Out-Null
if ($LASTEXITCODE -ne 0) { throw '배포 파일이 Git에 등록되어 있지 않습니다.' }

# 개인 설정과 미등록 파일은 제외하고, 하위 폴더를 포함해 추적 중인 이미지만 추가한다.
# Windows PowerShell에서도 Git이 출력한 한글 경로를 UTF-8로 읽는다.
$encoding = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $assets = @(git -C $root -c core.quotepath=false ls-files -- assets/)
    if ($LASTEXITCODE -ne 0) { throw 'Git에서 배포 이미지 목록을 읽지 못했습니다.' }
} finally { [Console]::OutputEncoding = $encoding }
$files += @($assets | Where-Object { $_ -match '\.(png|ico|jpe?g|gif|webp)$' })

$exe = Get-Item -LiteralPath (Join-Path $root 'KeyWindow.exe')
$version = $exe.VersionInfo.ProductVersion
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $exe.VersionInfo.ProductName -cne 'KeyWindow' -or
    $exe.VersionInfo.FileVersion -cne $version) {
    throw 'KeyWindow 실행 파일의 버전을 확인하세요.'
}

$files = @('KeyWindow.exe') + $files
$build = Join-Path $root 'build'
[void][IO.Directory]::CreateDirectory($build)
$path = Join-Path $build "KeyWindow-$version.zip"
$temp = Join-Path $build ([guid]::NewGuid().ToString('N') + '.zip')
try {
    $zip = [IO.Compression.ZipFile]::Open($temp, 'Create', [Text.Encoding]::UTF8)
    try {
        foreach ($name in $files) {
            $source = Join-Path $root $name
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source, $name)
        }
    } finally { $zip.Dispose() }

    $zip = [IO.Compression.ZipFile]::OpenRead($temp)
    try {
        if ($zip.Entries.Count -ne $files.Count) { throw '압축 파일 수가 다릅니다.' }
        foreach ($name in $files) {
            $stream = $zip.GetEntry($name).Open()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $root $name) -Algorithm SHA256).Hash) {
                throw "압축 파일 검증 실패 ($name)"
            }
        }
    } finally { $zip.Dispose() }
    Move-Item -LiteralPath $temp -Destination $path -Force
    Get-Item -LiteralPath $path
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
