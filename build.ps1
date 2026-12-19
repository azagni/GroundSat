# GroundSat - script di compilazione per Windows
#   .\build.ps1            compila e lancia i test
#   .\build.ps1 run        compila e avvia l'applicazione
#   .\build.ps1 publish    crea GroundSat.exe singolo e autosufficiente
#
# La piattaforma è passata esplicitamente: se nell'ambiente esiste una variabile PLATFORM
# (alcuni PC HP la impostano a "HPD") dotnet la usa per la soluzione e la compilazione fallisce.

param([ValidateSet('test', 'run', 'publish')][string]$Target = 'test')

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$plat = '-p:Platform=Any CPU'

switch ($Target) {
    'test' {
        dotnet test GroundSat.slnx $plat
    }
    'run' {
        dotnet run --project src/GroundSat.App/GroundSat.App.csproj $plat
    }
    'publish' {
        $out = Join-Path $env:USERPROFILE 'build\GroundSat\publish\win-x64'
        dotnet publish src/GroundSat.App/GroundSat.App.csproj -c Release -r win-x64 $plat -o $out
        Write-Host "Eseguibile: $out\GroundSat.exe"
    }
}
exit $LASTEXITCODE
