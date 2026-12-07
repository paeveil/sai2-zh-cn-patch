[CmdletBinding()]
param(
    [string] $Source = '',
    [string] $Destination = ''
)

$ErrorActionPreference = 'Stop'

if (!$Source) {
    $englishFolder = 'sai2-Alpha-20261206-64bit-en'
    $candidates = @(
        (Join-Path (Split-Path -Parent $PSScriptRoot) $englishFolder)
        (Join-Path $env:USERPROFILE "Downloads\$englishFolder")
    )
    $Source = $candidates | Where-Object {
        Test-Path -LiteralPath (Join-Path $_ 'sai2.exe') -PathType Leaf
    } | Select-Object -First 1
    if (!$Source) {
        throw '找不到英文版。请将已解压的英文版文件夹拖到 Apply-Patch.cmd 上。'
    }
}

$sourceFolder = Get-Item -LiteralPath $Source
if (!$sourceFolder.PSIsContainer) {
    throw '请指定已解压的英文版文件夹。'
}
if (!$Destination) {
    $name = $sourceFolder.Name -replace '-en$', ''
    $Destination = Join-Path $sourceFolder.Parent.FullName "$name-zh-CN"
}
$destinationPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $destinationPath) {
    throw "输出路径已存在，请另选路径。$destinationPath"
}
$parent = Split-Path -Parent $destinationPath
if (!(Test-Path -LiteralPath $parent -PathType Container)) {
    throw "输出路径的上级文件夹不存在。$parent"
}

$sourceExe = Join-Path $sourceFolder.FullName 'sai2.exe'
$sourceIni = Join-Path $sourceFolder.FullName 'sai2.ini'
$sourceInit = Join-Path $sourceFolder.FullName 'init'
if (!(Test-Path -LiteralPath $sourceIni -PathType Leaf) -or
    !(Test-Path -LiteralPath $sourceInit -PathType Container)) {
    throw '原版缺少 sai2.ini 或 init 文件夹，请完整解压英文版压缩包。'
}
$patch = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'patch.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$original = [IO.File]::ReadAllBytes($sourceExe)
$hashAlgorithm = [Security.Cryptography.SHA256]::Create()
try {
    $originalHash = [BitConverter]::ToString($hashAlgorithm.ComputeHash($original)).Replace('-', '')
    if ($original.Length -ne $patch.sourceSize -or $originalHash -ne $patch.sourceSha256) {
        throw 'sai2.exe 版本不匹配。此补丁适用于 2026-12-06 Alpha 64 位原版。'
    }
    $patched = New-Object byte[] $patch.patchedSize
    [Array]::Copy($original, $patched, $original.Length)
    $previousEnd = 0
    foreach ($write in $patch.writes) {
        $offset = [int] $write[0]
        $hex = [string] $write[1]
        $length = [int] ($hex.Length / 2)
        if ($offset -lt $previousEnd -or $hex.Length % 2 -ne 0 -or $offset + $length -gt $patched.Length) {
            throw '补丁数据存在无效的写入范围。'
        }
        for ($i = 0; $i -lt $length; $i++) {
            $patched[$offset + $i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
        }
        $previousEnd = $offset + $length
    }
    $patchedHash = [BitConverter]::ToString($hashAlgorithm.ComputeHash($patched)).Replace('-', '')
    if ($patchedHash -ne $patch.patchedSha256) {
        throw '补丁结果校验失败。请检查 patch.json 是否完整。'
    }
} finally {
    $hashAlgorithm.Dispose()
}

$staging = Join-Path $parent ('.sai2-zh-cn-' + [Guid]::NewGuid().ToString('N'))
[void] [IO.Directory]::CreateDirectory($staging)
try {
    Copy-Item -LiteralPath $sourceInit -Destination $staging -Recurse
    Copy-Item -LiteralPath $sourceIni -Destination $staging
    $history = Join-Path $sourceFolder.FullName 'history.txt'
    if (Test-Path -LiteralPath $history -PathType Leaf) {
        Copy-Item -LiteralPath $history -Destination $staging
    }
    Get-ChildItem -LiteralPath $sourceFolder.FullName -File -Filter '*.slc' |
        Copy-Item -Destination $staging

    # Preserve the source INI's byte encoding while selecting the translated resource table.
    $iniPath = Join-Path $staging 'sai2.ini'
    $iniBytes = [IO.File]::ReadAllBytes($iniPath)
    $iniEncoding = [Text.Encoding]::GetEncoding(28591)
    if ($iniBytes.Length -ge 2 -and $iniBytes[0] -eq 0xFF -and $iniBytes[1] -eq 0xFE) {
        $iniEncoding = [Text.Encoding]::Unicode
    }
    if ($iniBytes.Length -ge 2 -and $iniBytes[0] -eq 0xFE -and $iniBytes[1] -eq 0xFF) {
        $iniEncoding = [Text.Encoding]::BigEndianUnicode
    }
    $ini = $iniEncoding.GetString($iniBytes)
    $locale = [regex]::new('(?im)\[Locale\][^\S\r\n]*\r?$\n?(?:(?!^[ \t]*\[)[\s\S])*')
    $lang = [regex]::new('(?im)^([ \t]*lang[ \t]*=[ \t]*)[^;#\r\n]*')
    if ($locale.IsMatch($ini)) {
        $ini = $locale.Replace($ini, {
            param($section)
            if ($lang.IsMatch($section.Value)) {
                return $lang.Replace($section.Value, '${1}en', 1)
            }
            return ($section.Value -replace '(?i)\[Locale\]', "[Locale]`r`nlang = en")
        }, 1)
    } else {
        $ini += "`r`n[Locale]`r`nlang = en`r`n"
    }
    [IO.File]::WriteAllBytes($iniPath, $iniEncoding.GetBytes($ini))
    [IO.File]::WriteAllBytes((Join-Path $staging 'sai2.exe'), $patched)
    [IO.Directory]::Move($staging, $destinationPath)
} catch {
    $stagedFolder = Get-Item -LiteralPath $staging -ErrorAction SilentlyContinue
    if ($stagedFolder -and $stagedFolder.Parent.FullName -eq $parent -and
        $stagedFolder.Name -match '^\.sai2-zh-cn-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $stagedFolder.FullName -Recurse -Force -ErrorAction SilentlyContinue
    }
    throw
}

Write-Host "汉化版已生成：$destinationPath"
Write-Host '打开新文件夹中的 sai2.exe 即可使用。'
