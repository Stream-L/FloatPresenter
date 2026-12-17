param([string]$OutputName = 'FloatPresenter.exe')
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$references = @('WPF/WindowsBase.dll', 'WPF/PresentationCore.dll', 'WPF/PresentationFramework.dll',
    'System.Xaml.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Xml.Linq.dll', 'Microsoft.CSharp.dll') |
    ForEach-Object { "/reference:$(Join-Path $framework $_)" }
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | Select-Object -ExpandProperty FullName
$icon = Join-Path $PSScriptRoot 'app.ico'
$demo = Join-Path $PSScriptRoot 'Demo.xml'
$output = Join-Path $PSScriptRoot $OutputName
& (Join-Path $framework 'csc.exe') /nologo /target:winexe /codepage:65001 "/out:$output" "/win32icon:$icon" "/resource:$icon,app.ico" "/resource:$demo,course.xml" @references @sources
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }