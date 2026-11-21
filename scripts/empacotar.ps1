param([string]$OutputDirectory = 'artifacts')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = Split-Path -Parent $PSScriptRoot
Push-Location $repo
try {
    $alteracoes = git status --porcelain --untracked-files=normal -- src tests scripts .github global.json Directory.Build.props Restopdv.PrintAgent.slnx
    if ($LASTEXITCODE -ne 0 -or $alteracoes) { throw 'Fontes ou pipeline sem commit. Congele a versão antes de empacotar para distribuição.' }
    $saida = [IO.Path]::GetFullPath((Join-Path $repo $OutputDirectory))
    if (-not $saida.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'A saída deve ficar dentro do repositório.' }
    if (Test-Path -LiteralPath $saida) { throw 'A pasta de saída já existe. Use uma pasta nova para evitar arquivos antigos no pacote.' }
    $publicacao = Join-Path $saida 'publish'
    $release = Join-Path $saida 'release'
    New-Item -ItemType Directory -Path $release -Force | Out-Null
    dotnet publish src/Restopdv.PrintAgent/Restopdv.PrintAgent.csproj -c Release -r win-x64 --self-contained true --no-restore -p:PublishSingleFile=true -p:PublishTrimmed=false -p:PublishAot=false -p:ContinuousIntegrationBuild=true -o $publicacao
    if ($LASTEXITCODE -ne 0) { throw 'Falha no publish.' }
    [xml]$projeto = Get-Content 'src/Restopdv.PrintAgent/Restopdv.PrintAgent.csproj' -Raw
    if ([string]$projeto.Project.PropertyGroup.IncludeNativeLibrariesForSelfExtract -ne 'true') { throw 'O EXE distribuído deve incluir bibliotecas nativas do runtime.' }
    $versao = [string]$projeto.Project.PropertyGroup.Version
    $exe = Join-Path $publicacao 'Restopdv.PrintAgent.exe'
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    if ($info.ProductVersion.Split('+')[0] -cne $versao) { throw 'A versão do executável não corresponde ao projeto.' }
    # Lista explícita: nunca incluir configurações pessoais, tokens, logs ou binários de testes.
    $pacote = Join-Path $saida 'package'
    New-Item -ItemType Directory -Path (Join-Path $pacote 'Assets') -Force | Out-Null
    Copy-Item -LiteralPath $exe -Destination (Join-Path $pacote 'Restopdv.PrintAgent.exe')
    Copy-Item -LiteralPath (Join-Path $publicacao 'appsettings.json') -Destination $pacote
    Copy-Item -LiteralPath (Join-Path $publicacao 'Assets/restopdv.ico') -Destination (Join-Path $pacote 'Assets')
    Copy-Item -LiteralPath 'docs/USO.md' -Destination (Join-Path $pacote 'LEIA-ME.md')
    Copy-Item -LiteralPath $exe -Destination (Join-Path $release 'Restopdv.PrintAgent-win-x64.exe')
    Compress-Archive -Path (Join-Path $pacote '*') -DestinationPath (Join-Path $release 'Restopdv.PrintAgent-win-x64.zip')
    $commit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Não foi possível identificar o commit.' }
    @{ version=$versao; commit=$commit; runtime='win-x64'; selfContained=$true; nativeLibrariesBundled=$true; signed=$false } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $release 'build-info.json') -Encoding utf8NoBOM
    Get-ChildItem -LiteralPath $release -File | Sort-Object Name | ForEach-Object { '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name } | Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding utf8NoBOM
    Write-Output "Pacote $versao validado em $release"
} finally { Pop-Location }
