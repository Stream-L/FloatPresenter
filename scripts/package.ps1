param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.1.0',
    [string]$InnoCompiler = 'ISCC.exe',
    [string]$ChineseMessages
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $project 'dist'
& (Join-Path $PSScriptRoot 'build.ps1')

$setup = Join-Path $project 'packaging/FloatPresenter.iss'
$options = @("/DReleaseVersion=$Version", "/O$dist")
if ($ChineseMessages) {
    $language = (Resolve-Path -LiteralPath $ChineseMessages).Path
    $options += "/DChineseMessages=$language"
}
& $InnoCompiler @options $setup
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)" }

$installer = Join-Path $dist "FloatPresenter-$Version-windows-x64-setup.exe"
if (!(Test-Path -LiteralPath $installer -PathType Leaf)) { throw 'Installer not found' }
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $([IO.Path]::GetFileName($installer))" | Set-Content -Encoding Ascii -LiteralPath "$installer.sha256"
Write-Output $installer
