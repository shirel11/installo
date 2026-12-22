<#
.SYNOPSIS
  Packages the VS Code extension into a .vsix (release and CI).
.DESCRIPTION
  Needs npm ci in src/hosts/vscode and a built src/studio-web/dist. vsce refuses @types/vscode typings newer than
  engines.vscode, so the typings of the oldest supported VS Code are installed first; the type check that runs
  while packaging then verifies the extension against them. package.json and package-lock.json are restored.
.PARAMETER Version  Numeric extension version, for example 1.2.3.
.PARAMETER Output   Path of the .vsix to write.
#>
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version,
    [Parameter(Mandatory)] [string] $Output
)

$ErrorActionPreference = 'Stop'
$folder = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\hosts\vscode'
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Output) | Out-Null
$files = 'package.json', 'package-lock.json' | ForEach-Object { Join-Path $folder $_ }
$originals = $files | ForEach-Object { , [IO.File]::ReadAllBytes($_) }

Push-Location $folder
try {
    $engine = (Get-Content package.json -Raw -Encoding UTF8 | ConvertFrom-Json).engines.vscode.TrimStart('^')
    npm install --save-dev --save-exact --no-audit --no-fund "@types/vscode@$engine"
    if ($LASTEXITCODE -ne 0) { throw "npm install of @types/vscode@$engine failed." }
    npx vsce package $Version --no-git-tag-version --no-update-package-json --out $Output
    if ($LASTEXITCODE -ne 0) { throw 'vsce package failed.' }
}
finally {
    Pop-Location
    for ($i = 0; $i -lt $files.Count; $i++) { [IO.File]::WriteAllBytes($files[$i], $originals[$i]) }
}
