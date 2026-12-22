# Azure Pipelines handler of the Installo build task. Mirrors .github/actions/installo-build/action.yml.
# Inputs arrive as INPUT_<NAME> environment variables. Any error fails the task.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

function Get-TaskInput([string]$Name, [string]$Default = '') {
    $value = [Environment]::GetEnvironmentVariable('INPUT_' + $Name.ToUpperInvariant())
    if ([string]::IsNullOrWhiteSpace($value)) { return $Default }
    return $value.Trim()
}

function Get-TaskFlag([string]$Name) { return (Get-TaskInput $Name 'false') -eq 'true' }

function Invoke-Installo([string[]]$ToolArgs, [string]$Label) {
    & installo @ToolArgs
    if ($LASTEXITCODE -ne 0) { throw "$Label failed with exit code $LASTEXITCODE." }
}

try {
    $project = Get-TaskInput 'project' '.'
    $output = Get-TaskInput 'output'
    $baseline = Get-TaskInput 'baseline'
    $toolVersion = Get-TaskInput 'toolVersion'
    $toolSource = Get-TaskInput 'toolSource'
    $nativeDir = Get-TaskInput 'nativeDir'
    $nativeRepo = Get-TaskInput 'nativeRepo' 'shirel11/installo'
    $nativeTag = Get-TaskInput 'nativeTag'
    $githubToken = Get-TaskInput 'githubToken'
    $tempDir = if ($env:AGENT_TEMPDIRECTORY) { $env:AGENT_TEMPDIRECTORY } else { [IO.Path]::GetTempPath() }

    if ($env:OS -ne 'Windows_NT') {
        throw 'Installo builds MSI packages with Windows Installer and needs a Windows agent.'
    }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw 'The .NET SDK was not found. Add the UseDotNet@2 task (version 10.x) before this task.'
    }

    # Install Installo ("tool update" also installs the tool when it is missing).
    Write-Host 'Installing the Installo.Cli dotnet tool'
    $toolArgs = @('tool', 'update', '--global', 'Installo.Cli')
    if ($toolVersion) { $toolArgs += @('--version', $toolVersion) }
    if ($toolSource) { $toolArgs += @('--add-source', $toolSource) }
    & dotnet @toolArgs
    if ($LASTEXITCODE -ne 0) { throw 'Could not install the Installo.Cli dotnet tool.' }
    $toolsDir = Join-Path $HOME '.dotnet/tools'
    $env:PATH = "$toolsDir;$env:PATH"
    Write-Host "##vso[task.prependpath]$toolsDir"

    # Native binaries. The ones inside the tool match its version, so they win unless nativeDir is set.
    $store = Join-Path $HOME '.dotnet/tools/.store/installo.cli'
    $bundled = Get-ChildItem $store -Recurse -File -Filter Installo.CustomActions.dll -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '[\\/]native[\\/]' }
    $native = $null
    if ($nativeDir) {
        $native = (Resolve-Path -LiteralPath $nativeDir).Path
    } elseif ($bundled) {
        if ($nativeTag) { Write-Host "##vso[task.logissue type=warning]nativeTag is ignored: the installed tool carries its own native binaries." }
        Write-Host 'Using the native binaries packed into the tool.'
    } else {
        $version = (Get-ChildItem $store -Directory | Select-Object -First 1).Name
        $tag = if ($nativeTag) { $nativeTag } else { "v$version" }
        if ($tag -ne "v$version") { Write-Host "##vso[task.logissue type=warning]Native binaries of $tag are used with tool version $version." }
        $native = Join-Path $tempDir 'installo-native'
        New-Item -ItemType Directory -Force -Path $native | Out-Null
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $headers = @{ 'User-Agent' = 'installo-azure-devops-task'; 'Accept' = 'application/vnd.github+json' }
        if ($githubToken) { $headers['Authorization'] = "Bearer $githubToken" }
        $releaseUrl = "https://api.github.com/repos/$nativeRepo/releases/tags/$tag"
        $release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers
        $assets = @($release.assets | Where-Object { $_.name -like 'installo-native-*.zip' })
        if ($assets.Count -eq 0) { throw "Could not find an installo-native zip in the release of $nativeRepo." }
        foreach ($asset in $assets) {
            $zip = Join-Path $native $asset.name
            Invoke-WebRequest -Uri $asset.browser_download_url -Headers @{ 'User-Agent' = 'installo-azure-devops-task' } -OutFile $zip
            Expand-Archive -LiteralPath $zip -DestinationPath $native -Force
        }
    }
    if ($native) {
        $env:INSTALLO_NATIVE_CA_DIR = $native
        $env:INSTALLO_EMBEDDED_UI_DIR = $native
        $env:INSTALLO_BOOTSTRAPPER_DIR = $native
    }

    # Signing variables, set only for this process and masked in the log.
    foreach ($line in ((Get-TaskInput 'signingEnv') -split "`r?`n")) {
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)=(.*)$') {
            Write-Host "##vso[task.setsecret]$($Matches[2])"
            [Environment]::SetEnvironmentVariable($Matches[1], $Matches[2], 'Process')
        }
    }

    if (Get-TaskFlag 'lint') {
        Invoke-Installo @('lint', $project) 'installo lint'
    }

    $started = Get-Date
    $buildArgs = @('build', $project)
    if ($output) { $buildArgs += @('--output', $output) }
    if ($baseline) { $buildArgs += @('--baseline', $baseline) }
    if (Get-TaskFlag 'noSign') { $buildArgs += '--no-sign' }
    if (Get-TaskFlag 'warnaserror') { $buildArgs += '--warnaserror' }
    $extra = Get-TaskInput 'extraArgs'
    if ($extra) { $buildArgs += ($extra -split '\s+' | Where-Object { $_ }) }
    Invoke-Installo $buildArgs 'installo build'

    if ($output) {
        $msi = (Resolve-Path -LiteralPath $output).Path
    } else {
        $full = (Resolve-Path -LiteralPath $project).Path
        $yamlDir = if (Test-Path -LiteralPath $full -PathType Container) { $full } else { Split-Path -Parent $full }
        $msi = Get-ChildItem (Join-Path $yamlDir 'out') -Filter *.msi -File |
            Where-Object { $_.LastWriteTime -ge $started.AddSeconds(-5) } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
        if (-not $msi) { throw 'The build succeeded but the MSI was not found in the out folder. Set the output input.' }
    }

    if (Get-TaskFlag 'validate') {
        Invoke-Installo @('validate', $msi) 'installo validate'
    }

    Write-Host "##vso[task.setvariable variable=msiPath;isOutput=true]$msi"
    $outputs = Join-Path (Split-Path -Parent $msi) 'outputs'
    if (Test-Path -LiteralPath $outputs) { Write-Host "##vso[task.setvariable variable=outputsDir;isOutput=true]$outputs" }
    Write-Host "Built $msi"
}
catch {
    Write-Host "##vso[task.logissue type=error]$($_.Exception.Message)"
    Write-Host '##vso[task.complete result=Failed;]'
    exit 1
}
