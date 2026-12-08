param([switch]$Check)

$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$package = Join-Path $repository 'VContainer/Assets/VContainer'
$version = (Get-Content -LiteralPath (Join-Path $package 'package.json') -Raw | ConvertFrom-Json).version
$target = Join-Path $package 'CodeGen/VContainer.SourceGenerator.dll'

Push-Location $repository
try {
    dotnet build VContainer.SourceGenerator -c Release --no-incremental "-p:Version=$version" '-p:ContinuousIntegrationBuild=true' '-p:DebugType=None' '-p:IncludeSourceRevisionInInformationalVersion=false' "-p:PathMap=$repository=/_/"
    if ($LASTEXITCODE -ne 0) { throw 'Source generator build failed.' }
    $source = Join-Path $repository 'VContainer.SourceGenerator/bin/Release/netstandard2.0/VContainer.SourceGenerator.dll'
    if ($Check) {
        if (!(Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $target).Hash) {
            throw 'The packaged source generator differs from its source. Run scripts/sync-source-generator.ps1 and commit the DLL.'
        }
    }
    else {
        New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $source -Destination $target
    }
}
finally {
    Pop-Location
}
