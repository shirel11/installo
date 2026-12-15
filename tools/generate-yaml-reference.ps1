<#
.SYNOPSIS
  Generates docs/yaml-reference.md from schema/installo.schema.json.
.DESCRIPTION
  Lists every key with its type, required flag, default, allowed values and description.
  The schema is the single source of truth: edit the schema, then run this script and commit both files.
  Works in Windows PowerShell 5.1 and PowerShell 7+.
.PARAMETER Schema  Path of the JSON Schema. Default: schema/installo.schema.json in the repository.
.PARAMETER Output  Path of the Markdown file. Default: docs/yaml-reference.md in the repository.
.PARAMETER Check   Do not write. Exit with code 1 when the existing output file differs from what would be generated.
#>
param(
    [string] $Schema,
    [string] $Output,
    [switch] $Check
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Schema) { $Schema = Join-Path $root 'schema/installo.schema.json' }
if (-not $Output) { $Output = Join-Path $root 'docs/yaml-reference.md' }

$schemaJson = Get-Content -LiteralPath $Schema -Raw -Encoding UTF8 | ConvertFrom-Json
$defs = $schemaJson.'$defs'

function Test-Has($node, [string] $name) {
    return ($null -ne $node) -and ($node -isnot [string]) -and ($null -ne $node.PSObject.Properties[$name])
}

function Get-RefName($node) {
    if (Test-Has $node '$ref') { return ($node.'$ref' -split '/')[-1] }
    return $null
}

function Format-Value($value) {
    if ($value -is [bool]) { return $value.ToString().ToLowerInvariant() }
    if ($value -is [string]) { return '"' + $value + '"' }
    return [string]$value
}

function Get-TypeText($node) {
    $ref = Get-RefName $node
    if ($ref) {
        $target = $defs.$ref
        if ((Test-Has $target 'enum') -and -not (Test-Has $target 'properties')) { return "[$ref](#$($ref.ToLowerInvariant()))" }
        return "object ([$ref](#$($ref.ToLowerInvariant())))"
    }
    if (Test-Has $node 'oneOf') {
        $parts = @($node.oneOf | ForEach-Object { Get-TypeText $_ })
        $parts = $parts | Where-Object { $_ } | Select-Object -Unique
        if (@($node.oneOf | Where-Object { (Test-Has $_ 'required') -and -not (Test-Has $_ 'type') }).Count -eq @($node.oneOf).Count) { return $null }
        return ($parts -join ' or ')
    }
    if (Test-Has $node 'const') { return 'constant' }
    if ((Test-Has $node 'enum') -and -not (Test-Has $node 'type')) { return 'enum' }
    $type = $node.type
    if ($type -is [array]) { return (($type | ForEach-Object { [string]$_ }) -join ' or ') }
    switch ($type) {
        'array' {
            if (Test-Has $node 'items') { return 'list of ' + (Get-TypeText $node.items) }
            return 'list'
        }
        'object' {
            if ((Test-Has $node 'additionalProperties') -and ($node.additionalProperties -isnot [bool])) {
                return 'map of text to ' + (Get-TypeText $node.additionalProperties)
            }
            return 'object'
        }
        default { if ($type) { return [string]$type } else { return 'any' } }
    }
}

function Get-AllowedText($node) {
    $parts = @()
    $target = $node
    $ref = Get-RefName $node
    if ($ref) { $target = $defs.$ref; if (Test-Has $target 'enum') { return "see [$ref](#$($ref.ToLowerInvariant()))" } }
    if (Test-Has $target 'const') { $parts += ('`' + (Format-Value $target.const) + '`') }
    if (Test-Has $target 'enum') { $parts += ((@($target.enum | ForEach-Object { [string]$_ } | Select-Object -Unique) | ForEach-Object { '`' + $_ + '`' }) -join ', ') }
    if (Test-Has $target 'pattern') { $parts += ('pattern `' + ($target.pattern -replace '\|', '\|') + '`') }
    if (Test-Has $target 'minLength') { $parts += "min length $($target.minLength)" }
    if (Test-Has $target 'minItems') { $parts += "at least $($target.minItems) item(s)" }
    if (Test-Has $target 'minProperties') { $parts += "at least $($target.minProperties) entry" }
    if (Test-Has $target 'oneOf') {
        foreach ($alt in $target.oneOf) {
            $sub = Get-AllowedText $alt
            if ($sub -and $sub -ne '-') { $parts += $sub }
        }
    }
    if (Test-Has $target 'items') {
        $sub = Get-AllowedText $target.items
        if ($sub -and $sub -ne '-') { $parts += "items: $sub" }
    }
    if ((Test-Has $target 'additionalProperties') -and ($target.additionalProperties -isnot [bool])) {
        $sub = Get-AllowedText $target.additionalProperties
        if ($sub -and $sub -ne '-') { $parts += "values: $sub" }
    }
    $parts = $parts | Select-Object -Unique
    if (@($parts).Count -eq 0) { return '-' }
    return ($parts -join '; ')
}

function Get-DefaultText($node) {
    if (Test-Has $node 'default') { return ('`' + (Format-Value $node.default) + '`') }
    return '-'
}

function Get-Description($node) {
    $ref = Get-RefName $node
    $text = ''
    if (Test-Has $node 'description') { $text = [string]$node.description }
    elseif ($ref -and (Test-Has $defs.$ref 'description')) { $text = [string]$defs.$ref.description }
    return ($text -replace '\|', '\|' -replace '<', '&lt;' -replace '\r?\n', ' ').Trim()
}

function Escape-Cell([string] $text) { return ($text -replace '\|', '\|') }

# Collect the order of definitions and where each one is used.
$order = New-Object System.Collections.Generic.List[string]
$usedBy = @{}

function Find-Refs($node, [string] $where) {
    if ($null -eq $node -or $node -is [string] -or $node -is [bool] -or $node -is [int]) { return }
    $ref = Get-RefName $node
    if ($ref) {
        if (-not $usedBy.ContainsKey($ref)) { $usedBy[$ref] = New-Object System.Collections.Generic.List[string] }
        if (-not $usedBy[$ref].Contains($where)) { $usedBy[$ref].Add($where) }
        if (-not $order.Contains($ref)) {
            $order.Add($ref)
            Find-Refs $defs.$ref $where
        }
        return
    }
    foreach ($key in 'items', 'additionalProperties') {
        if (Test-Has $node $key) { Find-Refs $node.$key $where }
    }
    if (Test-Has $node 'oneOf') { foreach ($alt in $node.oneOf) { Find-Refs $alt $where } }
    if (Test-Has $node 'properties') {
        foreach ($p in $node.properties.PSObject.Properties) {
            $childWhere = if ($where) { "$where.$($p.Name)" } else { $p.Name }
            Find-Refs $p.Value $childWhere
        }
    }
}

Find-Refs $schemaJson ''

$sb = New-Object System.Text.StringBuilder
function Add-Line([string] $line = '') { [void]$sb.Append($line).Append("`n") }

# Objects written inline in the schema (not through $ref): the value itself, the items of a list, and the alternatives of a oneOf.
# Each one gets its own table after the table of the parent, so keys such as bundle.offline or a custom prerequisite's arguments are documented.
function Get-InlineObjects($value, [string] $path) {
    $found = New-Object System.Collections.Generic.List[object]
    $label = {
        param($alt)
        if (Test-Has $alt 'required') { return ' with ' + (($alt.required | ForEach-Object { '`' + $_ + '`' }) -join ' and ') }
        return ''
    }
    if (Test-Has $value 'properties') { $found.Add(@{ Heading = $path; Path = $path; Node = $value }) }
    if (Test-Has $value 'oneOf') {
        foreach ($alt in $value.oneOf) {
            if (Test-Has $alt 'properties') { $found.Add(@{ Heading = $path + (& $label $alt); Path = $path; Node = $alt }) }
        }
    }
    if (Test-Has $value 'items') {
        $items = $value.items
        if (Test-Has $items 'properties') { $found.Add(@{ Heading = $path + '[]'; Path = $path + '[]'; Node = $items }) }
        if (Test-Has $items 'oneOf') {
            foreach ($alt in $items.oneOf) {
                if (Test-Has $alt 'properties') { $found.Add(@{ Heading = $path + '[]' + (& $label $alt); Path = $path + '[]'; Node = $alt }) }
            }
        }
    }
    return $found
}

function Add-ObjectTable($node, [string] $path = '') {
    $requiredNames = @()
    if (Test-Has $node 'required') { $requiredNames = @($node.required) }
    Add-Line '| Key | Type | Required | Default | Allowed values | Description |'
    Add-Line '|---|---|---|---|---|---|'
    foreach ($p in $node.properties.PSObject.Properties) {
        $name = $p.Name
        $value = $p.Value
        $type = Get-TypeText $value
        $req = if ($requiredNames -contains $name) { 'yes' } else { 'no' }
        $line = '| `{0}` | {1} | {2} | {3} | {4} | {5} |' -f $name, (Escape-Cell "$type"), $req, (Get-DefaultText $value), (Get-AllowedText $value), (Get-Description $value)
        Add-Line $line
    }
    Add-Line
    if (Test-Has $node 'oneOf') {
        $groups = @($node.oneOf | Where-Object { Test-Has $_ 'required' } | ForEach-Object { ($_.required | ForEach-Object { '`' + $_ + '`' }) -join ' and ' })
        if ($groups.Count -gt 0) { Add-Line ('Exactly one of these is required: ' + ($groups -join ' or ') + '.'); Add-Line }
    }
    if ((Test-Has $node 'additionalProperties') -and ($node.additionalProperties -is [bool]) -and (-not $node.additionalProperties)) {
        Add-Line 'No other keys are allowed.'
        Add-Line
    }
    foreach ($p in $node.properties.PSObject.Properties) {
        $childPath = if ($path) { "$path.$($p.Name)" } else { $p.Name }
        foreach ($inline in (Get-InlineObjects $p.Value $childPath)) {
            Add-Line ('### ' + $inline.Heading)
            Add-Line
            $inlineDesc = Get-Description $inline.Node
            if ($inlineDesc) { Add-Line $inlineDesc; Add-Line }
            Add-ObjectTable $inline.Node $inline.Path
        }
    }
}

Add-Line '# YAML reference'
Add-Line
Add-Line '> This file is generated from [`schema/installo.schema.json`](../schema/installo.schema.json) by [`tools/generate-yaml-reference.ps1`](../tools/generate-yaml-reference.ps1). Do not edit it by hand: change the schema and run the script again.'
Add-Line
Add-Line ('Schema: {0}' -f (Get-Description $schemaJson))
Add-Line
Add-Line 'Add this line at the top of `installo.yaml` for completion and validation in editors that use the YAML language server:'
Add-Line
Add-Line '```yaml'
Add-Line '# yaml-language-server: $schema=https://raw.githubusercontent.com/shirel11/installo/main/schema/installo.schema.json'
Add-Line '```'
Add-Line
Add-Line 'Paths in the file are relative to the folder that contains `installo.yaml`. Properties are written in square brackets, for example `[INSTALLDIR]`.'
Add-Line
Add-Line '## Sections'
Add-Line
Add-Line '| Section | Kind | Description |'
Add-Line '|---|---|---|'
foreach ($p in $schemaJson.properties.PSObject.Properties) {
    Add-Line ('| [`{0}`](#top-level-keys) | {1} | {2} |' -f $p.Name, (Escape-Cell (Get-TypeText $p.Value)), (Get-Description $p.Value))
}
Add-Line
Add-Line '## Top-level keys'
Add-Line
Add-ObjectTable $schemaJson

foreach ($name in $order) {
    $def = $defs.$name
    Add-Line "## $name"
    Add-Line
    if ($usedBy.ContainsKey($name)) {
        $where = ($usedBy[$name] | ForEach-Object { if ($_) { '`' + $_ + '`' } else { 'top level' } }) -join ', '
        Add-Line "Used by: $where."
        Add-Line
    }
    $desc = Get-Description $def
    if ($desc) { Add-Line $desc; Add-Line }
    if (Test-Has $def 'properties') {
        Add-ObjectTable $def $name
    }
    elseif (Test-Has $def 'enum') {
        Add-Line 'Allowed values:'
        Add-Line
        Add-Line ((($def.enum | ForEach-Object { '`' + $_ + '`' }) -join ', '))
        Add-Line
    }
}

$text = $sb.ToString().TrimEnd("`n") + "`n"

if ($Check) {
    $existing = if (Test-Path -LiteralPath $Output) { (Get-Content -LiteralPath $Output -Raw -Encoding UTF8) -replace "`r`n", "`n" } else { '' }
    if ($existing -ne $text) {
        Write-Error "$Output is out of date. Run tools/generate-yaml-reference.ps1 and commit the result."
        exit 1
    }
    Write-Host "$Output is up to date."
    exit 0
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($Output, $text, $utf8)
Write-Host "Wrote $Output"
