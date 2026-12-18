# Offline only. No Apple Music session, saved preferences or lyric cache required.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    # Test mode builds only the test executable. Its --live option is deliberately omitted.
    & (Join-Path $root 'build.ps1') -Test
    if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }

    $paths = @(
        "$([Environment]::GetFolderPath('ProgramFilesX86'))\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe"
        "$env:ProgramFiles\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe"
    )
    $compiler = Get-ChildItem -Path $paths -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    if (!$compiler) { throw 'Requires Visual Studio Build Tools with Roslyn.' }

    $flags = @('/nologo', '/optimize+', '/platform:x64', '/langversion:10', '/codepage:65001',
        '/utf8output', '/deterministic', '/target:exe', '/reference:System.Web.Extensions.dll',
        '/reference:System.Net.Http.dll', '/reference:System.Xml.Linq.dll')
    $suites = [ordered]@{
        ParserTests = @('src\Lyrics.cs')
        CloudTests  = @('src\Lyrics.cs', 'src\CloudLyrics.cs')
        OnlineTests = @('src\Online.cs')
    }
    foreach ($suite in $suites.Keys) {
        $files = $suites[$suite] + "tests\$suite.cs"
        $target = Join-Path $root "build\$suite.exe"
        Write-Host "Running $suite (offline)"
        & $compiler @flags "/out:$target" @files
        if ($LASTEXITCODE -ne 0) { throw "$suite failed to compile." }
        & $target
        if ($LASTEXITCODE -ne 0) { throw "$suite failed." }
    }
    Write-Host 'All offline tests passed.'
}
finally {
    Pop-Location
}
