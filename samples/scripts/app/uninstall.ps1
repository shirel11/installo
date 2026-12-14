# Runs as LocalSystem before the files are removed. Deletes the marker file and its folder.
$folder = Join-Path $env:ProgramData 'InstalloScriptsDemo'
Remove-Item -LiteralPath (Join-Path $folder 'ran.txt') -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $folder -Force -ErrorAction SilentlyContinue
