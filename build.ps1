param(
    [string]$Version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'release-version.txt') -Raw).Trim(),
    [string]$Repository = '',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
if ($Version -cnotmatch '\A(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z' -or
    ($Version.Split('.') | Where-Object { [int]$_ -gt 65534 })) {
    throw 'Version must be major.minor.patch with components from 0 to 65534.'
}
if ($Repository -and $Repository -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9][A-Za-z0-9_.-]{0,99}\z') {
    throw 'Repository must be the GitHub owner/name.'
}

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$scratch = Join-Path $output ('build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
try {
    $info = Join-Path $scratch 'BuildInfo.cs'
    @"
[assembly: System.Reflection.AssemblyVersion("$Version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$Version.0")]
namespace G502Battery
{
    internal static class BuildInfo
    {
        internal const string Repository = "$Repository";
    }
}
"@ | Set-Content -LiteralPath $info -Encoding UTF8
    $manifest = Join-Path $scratch 'app.manifest'
    (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'app.manifest') -Raw).Replace('version="1.2.0.0"', "version=`"$Version.0`"") |
        Set-Content -LiteralPath $manifest -Encoding UTF8
    $source = @('Program.cs','BatteryReader.cs','HidConnection.cs','TaskbarPanel.cs','PanelSettings.cs','PanelDrawing.cs','SettingsWindow.cs','GitHubUpdates.cs') |
        ForEach-Object { Join-Path $PSScriptRoot $_ }
    $references = @('/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll',
        '/reference:System.Windows.Forms.dll','/reference:System.Runtime.Serialization.dll','/reference:System.Xml.dll',
        "/reference:$wpf\WindowsBase.dll","/reference:$wpf\UIAutomationClient.dll","/reference:$wpf\UIAutomationTypes.dll")
    $executable = Join-Path $output 'G502Battery.exe'
    $icon = Join-Path $PSScriptRoot 'assets/G502Battery.ico'
    & $compiler /nologo /target:winexe /platform:anycpu /unsafe+ /optimize+ /warnaserror+ /codepage:65001 "/win32manifest:$manifest" "/win32icon:$icon" "/out:$executable" @references @source $info
    if ($LASTEXITCODE -ne 0) { throw "C# compilation failed with exit code $LASTEXITCODE." }
    Get-Item -LiteralPath $executable
} finally {
    foreach ($file in @('BuildInfo.cs', 'app.manifest')) {
        $path = Join-Path $scratch $file
        if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path }
    }
    if (-not (Get-ChildItem -LiteralPath $scratch -Force)) { Remove-Item -LiteralPath $scratch }
}
