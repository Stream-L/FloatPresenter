param(
    [Parameter(Mandatory, Position = 0)][string]$InputPath,
    [Parameter(Mandatory, Position = 1)][string]$OutputPath,
    [switch]$Slides
)
$ErrorActionPreference = 'Stop'
$inputFile = (Resolve-Path -LiteralPath $InputPath).Path
$outputFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$options = @('--from=gfm', '--to=html5', '--standalone', '--embed-resources', '--resource-path', (Split-Path -Parent $inputFile))
if ($Slides) {
    $options += @('--lua-filter', (Join-Path (Split-Path -Parent $PSScriptRoot) 'tools/markdown-slides.lua'))
}
$label = [IO.Path]::GetFileNameWithoutExtension($inputFile)
& pandoc @options '--metadata' "pagetitle=$label" $inputFile '--output' $outputFile
if ($LASTEXITCODE -ne 0) { throw "Pandoc failed ($LASTEXITCODE)" }