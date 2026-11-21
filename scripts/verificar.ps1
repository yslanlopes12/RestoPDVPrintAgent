param([string]$ExpectedTag)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = Split-Path -Parent $PSScriptRoot
Push-Location $repo
try {
    [xml]$projeto = Get-Content 'src/Restopdv.PrintAgent/Restopdv.PrintAgent.csproj' -Raw
    $versao = [string]$projeto.Project.PropertyGroup.Version
    if ($ExpectedTag -and $ExpectedTag -cne "v$versao") { throw 'Tag e versão do projeto não correspondem.' }
    dotnet restore Restopdv.PrintAgent.slnx --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Falha no restore com lockfile.' }
    dotnet build Restopdv.PrintAgent.slnx -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Falha no build.' }
    $runner = Join-Path $repo 'tests/Restopdv.PrintAgent.Tests/bin/Release/net10.0-windows/win-x64/Restopdv.PrintAgent.Tests.exe'
    & $runner
    if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes do Print Agent.' }
    Write-Output "Verificação aprovada: $versao"
} finally { Pop-Location }
