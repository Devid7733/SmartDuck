$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The .NET Framework C# compiler is required. Run this script on Windows with .NET Framework 4.8 installed.'
}

Push-Location $PSScriptRoot
try {
    $null = New-Item -ItemType Directory -Path dist -Force
    $common = @('/nologo', '/warnaserror+', '/optimize+', '/target:winexe', '/win32icon:SmartDuck.ico',
        '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/resource:LICENSE,LICENSE')

    & $compiler @common /out:dist\SmartDuck.exe /reference:System.Web.Extensions.dll SmartDuck.cs
    if ($LASTEXITCODE -ne 0) { throw 'SmartDuck compilation failed.' }

    & $compiler @common /out:dist\SmartDuck-Setup.exe /resource:dist\SmartDuck.exe,SmartDuck.exe `
        /resource:SmartDuck.ico,SmartDuck.ico /resource:assets\default-config.json,config.json SmartDuckSetup.cs
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }

    Copy-Item -LiteralPath SmartDuck.ico -Destination dist -Force
    Copy-Item -LiteralPath LICENSE -Destination dist\SmartDuck-LICENSE.txt -Force
    if (-not (Test-Path -LiteralPath dist\config.json)) {
        Copy-Item -LiteralPath assets\default-config.json -Destination dist\config.json
    }
    Write-Output 'Built dist\SmartDuck.exe and dist\SmartDuck-Setup.exe.'
} finally {
    Pop-Location
}
