#Requires -Version 7.2
param([Parameter(Mandatory)][string]$Archive)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$file = Get-Item -LiteralPath $Archive
if ($file.Name -cnotmatch '^KeyWindow-(\d+\.\d+\.\d+)\.zip$') { throw '배포 파일 이름을 확인하세요.' }
$version = $Matches[1]
$tag = "v$version"
$repo = $env:GITHUB_REPOSITORY
$sha = $env:GITHUB_SHA
if (!$env:GH_TOKEN -or !$repo -or $sha -notmatch '^[0-9a-f]{40}$' -or $env:GITHUB_REF -ne 'refs/heads/main') {
    throw '배포는 GitHub Actions의 main 브랜치에서 실행하세요.'
}

$hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$notes = @"
**$($file.Name)** 파일을 내려받아 압축을 풀고 KeyWindow.exe를 실행하세요.

기본 예제는 ini/연속키 예제.ini에 있습니다. 사용법은 README.md에서 확인하세요.

[빌드에 사용한 커밋](https://github.com/$repo/commit/$sha) · SHA-256
$hash
"@

$api = "https://api.github.com/repos/$repo/releases"
$headers = @{ Authorization = "Bearer $env:GH_TOKEN"; Accept = 'application/vnd.github+json' }
$release = Invoke-RestMethod "$api/tags/$tag" -Headers $headers -SkipHttpErrorCheck -StatusCodeVariable status
if ($status -eq 404) {
    gh release create $tag $file.FullName --repo $repo --target $sha --title "KeyWindow $version" --notes $notes
    if ($LASTEXITCODE -ne 0) { throw '릴리스 생성에 실패했습니다.' }
} elseif ($status -eq 200) {
    if ($release.immutable) { throw '이 릴리스에는 파일을 교체할 수 없습니다.' }
    $old = $release.assets | Where-Object name -CEQ $file.Name
    if (!$old -or $old.digest -ne "sha256:$hash") {
        # 기존 파일은 새 업로드의 해시를 확인한 후에만 교체한다.
        $id = [guid]::NewGuid().ToString('N')
        $name = if ($old) { "pending-$id.zip" } else { $file.Name }
        $upload = "https://uploads.github.com/repos/$repo/releases/$($release.id)/assets?name=$name"
        $new = Invoke-RestMethod $upload -Headers $headers -Method Post -InFile $file.FullName -ContentType 'application/zip'
        if ($new.state -ne 'uploaded' -or $new.digest -ne "sha256:$hash") {
            Invoke-RestMethod "$api/assets/$($new.id)" -Headers $headers -Method Delete
            throw '새 ZIP의 해시를 확인하지 못했습니다.'
        }
        if ($old) {
            function Rename-ReleaseAsset($asset, $newName) {
                $body = @{ name = $newName } | ConvertTo-Json
                Invoke-RestMethod "$api/assets/$($asset.id)" -Headers $headers -Method Patch -Body $body -ContentType 'application/json' | Out-Null
            }
            Rename-ReleaseAsset $old "previous-$id.zip"
            try { Rename-ReleaseAsset $new $file.Name }
            catch {
                Rename-ReleaseAsset $old $file.Name
                Invoke-RestMethod "$api/assets/$($new.id)" -Headers $headers -Method Delete
                throw
            }
            Invoke-RestMethod "$api/assets/$($old.id)" -Headers $headers -Method Delete
        }
    }
    gh release edit $tag --repo $repo --notes $notes
    if ($LASTEXITCODE -ne 0) { throw '릴리스 설명을 갱신하지 못했습니다.' }
} else {
    throw "릴리스를 조회하지 못했습니다. HTTP $status"
}

$published = Invoke-RestMethod "$api/tags/$tag" -Headers $headers
$asset = $published.assets | Where-Object name -CEQ $file.Name
if (!$asset -or $asset.digest -ne "sha256:$hash") { throw '게시된 ZIP의 해시가 다릅니다.' }
Write-Output $asset.browser_download_url
