$ErrorActionPreference = 'Stop'

Push-Location $PSScriptRoot
try {
    & (Join-Path $PSScriptRoot 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Base build failed.' }

    $manifestPath = Join-Path $PSScriptRoot 'msix\AppxManifest.xml'
    $manifestText = Get-Content -LiteralPath $manifestPath -Raw
    if ($manifestText -match 'REPLACE_WITH_') {
        throw 'Update msix\AppxManifest.xml with your Partner Center Identity Name, Publisher, and PublisherDisplayName first.'
    }

    $makeappx = $env:MAKEAPPX_PATH
    if (-not $makeappx -or -not (Test-Path -LiteralPath $makeappx)) {
        $sdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
        if (Test-Path -LiteralPath $sdkBin) {
            $found = Get-ChildItem -LiteralPath $sdkBin -Recurse -Filter 'makeappx.exe' -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -match '\\x64\\' } |
                Sort-Object FullName -Descending |
                Select-Object -First 1
            if ($found) { $makeappx = $found.FullName }
        }
    }
    if (-not $makeappx -or -not (Test-Path -LiteralPath $makeappx)) {
        foreach ($searchRoot in @((Join-Path $PSScriptRoot 'dist\sdk-tools'), (Join-Path $PSScriptRoot 'tools'))) {
            if (Test-Path -LiteralPath $searchRoot) {
                $localTool = Get-ChildItem -LiteralPath $searchRoot -Recurse -Filter 'makeappx.exe' -ErrorAction SilentlyContinue |
                    Where-Object { $_.FullName -match 'x64' } |
                    Select-Object -First 1
                if ($localTool) { $makeappx = $localTool.FullName; break }
            }
        }
    }
    if (-not $makeappx -or -not (Test-Path -LiteralPath $makeappx)) {
        throw 'makeappx.exe was not found. Install the Windows SDK (or Microsoft.Windows.SDK.BuildTools) or set MAKEAPPX_PATH.'
    }

    $stageDir = Join-Path $PSScriptRoot 'dist\msix-stage'
    if (Test-Path -LiteralPath $stageDir) {
        Remove-Item -LiteralPath $stageDir -Recurse -Force
    }
    $null = New-Item -ItemType Directory -Path (Join-Path $stageDir 'Assets') -Force

    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'dist\SmartDuck.exe') -Destination $stageDir -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'dist\SmartDuck.ico') -Destination $stageDir -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'dist\SmartDuck-LICENSE.txt') -Destination $stageDir -Force
    Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $stageDir 'AppxManifest.xml') -Force
    Copy-Item -Path (Join-Path $PSScriptRoot 'msix\Assets\*.png') -Destination (Join-Path $stageDir 'Assets') -Force

    $makepri = Join-Path (Split-Path -Parent $makeappx) 'makepri.exe'
    if (-not (Test-Path -LiteralPath $makepri)) {
        throw "makepri.exe was not found next to $makeappx."
    }

    $priConfig = Join-Path $PSScriptRoot 'dist\priconfig.xml'
    & $makepri createconfig /cf $priConfig /dq en-US /o
    if ($LASTEXITCODE -ne 0) { throw 'makepri createconfig failed.' }

    $priOut = Join-Path $stageDir 'resources.pri'
    & $makepri new /pr $stageDir /cf $priConfig /mn (Join-Path $stageDir 'AppxManifest.xml') /of $priOut /o
    if ($LASTEXITCODE -ne 0) { throw 'makepri new failed.' }

    $outMsix = Join-Path $PSScriptRoot 'dist\SmartDuck.msix'
    if (Test-Path -LiteralPath $outMsix) {
        Remove-Item -LiteralPath $outMsix -Force
    }

    & $makeappx pack /d $stageDir /p $outMsix /o
    if ($LASTEXITCODE -ne 0) { throw 'makeappx pack failed.' }

    Write-Output "Built $outMsix."
} finally {
    Pop-Location
}
