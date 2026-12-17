param([string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $project 'dist/FloatPresenter'
}
$outputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$references = @('WPF/WindowsBase.dll', 'WPF/PresentationCore.dll', 'WPF/PresentationFramework.dll',
    'System.Xaml.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Xml.Linq.dll', 'Microsoft.CSharp.dll') |
    ForEach-Object { "/reference:$(Join-Path $framework $_)" }
$sources = Get-ChildItem -LiteralPath (Join-Path $project 'src') -File -Filter '*.cs' | Select-Object -ExpandProperty FullName
$icon = Join-Path $project 'assets/app.ico'
$demo = Join-Path $project 'assets/Demo.xml'
$exe = Join-Path $outputDirectory 'FloatPresenter.exe'

& (Join-Path $framework 'csc.exe') /nologo /target:winexe /codepage:65001 "/out:$exe" "/win32icon:$icon" "/resource:$icon,app.ico" "/resource:$demo,course.xml" @references @sources
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }

foreach ($folder in @('assets/fonts', 'docs', 'examples', 'tools')) {
    Copy-Item -LiteralPath (Join-Path $project $folder) -Destination $outputDirectory -Recurse -Force
}
Copy-Item -LiteralPath (Join-Path $project 'README.md') -Destination $outputDirectory
Write-Output $exe
