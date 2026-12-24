param([switch]$Test, [string]$Target = "AirLyrics.exe")
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$x86=[System.Environment]::GetFolderPath('ProgramFilesX86')
$roslyn=Get-ChildItem -Path "$x86\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe","$env:ProgramFiles\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -ExpandProperty FullName -First 1
$md=Get-ChildItem -Path "$x86\Windows Kits\10\UnionMetadata\10.*\Windows.winmd" | Sort-Object FullName -Descending | Select-Object -ExpandProperty FullName -First 1
if(!$roslyn -or !$md) {throw 'Requires Visual Studio Build Tools (Roslyn) and Windows 10/11 SDK.'}
if (!(Test-Path build)) {New-Item -ItemType Directory -Path build | Out-Null}
$refs=@("System.dll","System.Security.dll","System.Core.dll","System.Runtime.dll","System.Runtime.WindowsRuntime.dll","System.Runtime.InteropServices.WindowsRuntime.dll","System.Threading.Tasks.dll","System.ObjectModel.dll","System.Collections.dll","System.Xml.dll","System.Xml.Linq.dll","System.Web.Extensions.dll","System.Net.Http.dll","System.Drawing.dll","System.Windows.Forms.dll","WPF\PresentationCore.dll","WPF\PresentationFramework.dll","WPF\WindowsBase.dll","System.Xaml.dll") | ForEach-Object { "/reference:$fx\$_" }
$refs+="/reference:$md"
$files=Get-ChildItem -Path .\src\*.cs | Select-Object -ExpandProperty FullName
$flags=@('/nologo','/optimize+','/platform:x64','/langversion:10','/codepage:65001','/utf8output','/deterministic')
if($Test){
    & $roslyn @flags @refs /target:exe /main:AirLyrics.Tests /out:build\Tests.exe @files tests\Tests.cs tests\SpacingTests.cs tests\MenuTests.cs tests\UpgradeTests.cs tests\ClockTests.cs tests\NativeTests.cs tests\PreloadTests.cs tests\AppleWordCacheTests.cs tests\LayerTests.cs tests\KrcTests.cs tests\WordQualityTests.cs tests\AmllWordsTests.cs tests\WordTimingTests.cs tests\PlaybackTests.cs tests\BatchTests.cs tests\BatchReportStoreTests.cs tests\RetrySourceTests.cs tests\RetryQueueTests.cs
    if($LASTEXITCODE){throw 'Tests failed to compile'}
    & .\build\Tests.exe
    if($LASTEXITCODE){throw 'Tests failed'}
} else {
    & $roslyn @flags @refs /target:winexe /main:AirLyrics.Program "/out:$Target" /win32icon:src\AirLyrics.ico /win32manifest:src\App.manifest @files
    if($LASTEXITCODE){throw 'Build failed'}
}
