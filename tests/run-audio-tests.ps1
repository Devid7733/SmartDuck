$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$exe = Join-Path $env:TEMP ("SmartDuckTests-" + [guid]::NewGuid() + ".exe")
Push-Location (Join-Path $PSScriptRoot '..')
try {
    & $compiler /nologo /warnaserror+ /target:exe /main:SmartDuck.AudioTests "/out:$exe" `
        /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll `
        SmartDuck.cs tests\AudioTests.cs
    if ($LASTEXITCODE -ne 0) { throw 'Audio tests failed to compile.' }
    & $exe
    if ($LASTEXITCODE -ne 0) { throw 'Audio regression tests failed.' }
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
}
