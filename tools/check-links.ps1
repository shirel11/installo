<#
.SYNOPSIS
  Checks that relative links in the repository's Markdown files point to files (and headings) that exist.
.DESCRIPTION
  Skips external links (http, https, mailto), code blocks and the bin, obj, .git, .claude and node_modules folders.
  Exits with code 1 and lists every broken link when something is wrong.
.PARAMETER Root  Repository root. Default: the parent of the tools folder.
#>
param([string] $Root)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
$Root = (Resolve-Path -LiteralPath $Root).Path

function Get-Slug([string] $heading) {
    $text = $heading.Trim().ToLowerInvariant()
    $text = $text -replace '`', ''
    $text = $text -replace '\[([^\]]*)\]\([^)]*\)', '$1'
    $text = [regex]::Replace($text, '[^\p{L}\p{N}\s_-]', '')
    return ($text -replace '\s', '-')
}

$anchorCache = @{}
function Get-Anchors([string] $file) {
    if ($anchorCache.ContainsKey($file)) { return $anchorCache[$file] }
    $slugs = New-Object System.Collections.Generic.HashSet[string]
    $inFence = $false
    foreach ($line in (Get-Content -LiteralPath $file -Encoding UTF8)) {
        if ($line -match '^\s*```') { $inFence = -not $inFence; continue }
        if ($inFence) { continue }
        if ($line -match '^#{1,6}\s+(.*?)\s*#*\s*$') {
            $base = Get-Slug $Matches[1]
            $slug = $base
            $n = 1
            while (-not $slugs.Add($slug)) { $slug = "$base-$n"; $n++ }
        }
    }
    $anchorCache[$file] = $slugs
    return $slugs
}

$skip = '^(.*[\\/])?(bin|obj|\.git|\.claude|node_modules)[\\/]'
$files = Get-ChildItem -LiteralPath $Root -Recurse -File -Filter *.md | Where-Object { $_.FullName.Substring($Root.Length + 1) -notmatch $skip }

$broken = New-Object System.Collections.Generic.List[string]
$count = 0
foreach ($file in $files) {
    $inFence = $false
    $lineNo = 0
    foreach ($line in (Get-Content -LiteralPath $file.FullName -Encoding UTF8)) {
        $lineNo++
        if ($line -match '^\s*```') { $inFence = -not $inFence; continue }
        if ($inFence) { continue }
        $plain = [regex]::Replace($line, '`[^`]*`', '')
        $targets = @()
        foreach ($m in [regex]::Matches($plain, '(?<!!)\[[^\]]*\]\(([^)\s]+)(?:\s+"[^"]*")?\)')) { $targets += $m.Groups[1].Value }
        foreach ($m in [regex]::Matches($plain, '!\[[^\]]*\]\(([^)\s]+)(?:\s+"[^"]*")?\)')) { $targets += $m.Groups[1].Value }
        if ($plain -match '^\s*\[[^\]]+\]:\s*(\S+)') { $targets += $Matches[1] }
        foreach ($target in $targets) {
            if ($target -match '^(https?:|mailto:|<)') { continue }
            $count++
            $path = $target
            $anchor = $null
            if ($path.Contains('#')) { $anchor = $path.Substring($path.IndexOf('#') + 1); $path = $path.Substring(0, $path.IndexOf('#')) }
            if ($path.Contains('?')) { $path = $path.Substring(0, $path.IndexOf('?')) }
            $path = [uri]::UnescapeDataString($path)
            $resolved = if ($path) { Join-Path $file.DirectoryName $path } else { $file.FullName }
            $rel = $file.FullName.Substring($Root.Length + 1)
            if (-not (Test-Path -LiteralPath $resolved)) {
                $broken.Add("${rel}:${lineNo}: missing file '$target'")
                continue
            }
            if ($anchor -and $resolved -like '*.md' -and (Test-Path -LiteralPath $resolved -PathType Leaf)) {
                if (-not (Get-Anchors $resolved).Contains($anchor.ToLowerInvariant())) {
                    $broken.Add("${rel}:${lineNo}: missing heading '#$anchor' in '$path'")
                }
            }
        }
    }
}

if ($broken.Count -gt 0) {
    $broken | ForEach-Object { Write-Host $_ }
    Write-Error "$($broken.Count) broken link(s) found."
    exit 1
}
Write-Host "Checked $count relative link(s) in $(@($files).Count) Markdown file(s): all resolve."
