param([switch]$Verification)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$references = @('System.Runtime.dll', 'System.Runtime.WindowsRuntime.dll', 'Microsoft.VisualBasic.dll',
    'System.Runtime.InteropServices.WindowsRuntime.dll', 'System.Windows.Forms.dll',
    'System.Drawing.dll', 'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll') |
    ForEach-Object { '/reference:' + (Join-Path $fx $_) }
$references += @('Foundation', 'Globalization', 'Graphics', 'Media', 'Storage', 'Security') |
    ForEach-Object { '/reference:' + (Join-Path $metadata "Windows.$_.winmd") }
$references += @('UIAutomationClient.dll','UIAutomationTypes.dll','WindowsBase.dll') |
    ForEach-Object { '/reference:' + (Join-Path (Join-Path $fx 'WPF') $_) }
$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName
$output = Join-Path $PSScriptRoot 'ScreenLingo.exe'
$entry = @('/target:winexe')
if ($Verification) {
    $output = Join-Path $PSScriptRoot 'ScreenLingo.Verify.exe'
    $entry = @('/target:exe','/main:ScreenLingo.Verify')
    $sources = @($sources) + (Join-Path $PSScriptRoot 'tests\Verify.cs')
}
& (Join-Path $fx 'csc.exe') /nologo $entry /platform:x64 /optimize+ /codepage:65001 ("/win32icon:" + (Join-Path $PSScriptRoot 'src\ScreenLingo.ico')) ("/win32manifest:" + (Join-Path $PSScriptRoot 'src\app.manifest')) ("/out:" + $output) $references $sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Output $output
