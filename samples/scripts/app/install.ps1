param(
    [string] $Message = 'no message',
    [string] $Version = ''
)

# Runs as LocalSystem after the files are installed. Writes a small marker file under ProgramData.
$folder = Join-Path $env:ProgramData 'InstalloScriptsDemo'
New-Item -ItemType Directory -Force -Path $folder | Out-Null
"$Message (version $Version) at $([DateTime]::UtcNow.ToString('o'))" | Set-Content -LiteralPath (Join-Path $folder 'ran.txt') -Encoding UTF8
