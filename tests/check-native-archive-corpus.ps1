param(
    [string] $OutputDirectory = 'artifacts/native-determinism',
    [string] $ToolPath
)

$ErrorActionPreference = 'Stop'
$output = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
if (!$ToolPath) {
    $project = Join-Path $PSScriptRoot '../src/ProceduralWorld.Tool'
    $build = Join-Path $output 'tool'
    dotnet build $project -c Release -o $build
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the world exporter.' }
    $ToolPath = Join-Path $build 'ProceduralWorld.Tool.dll'
}

$cases = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'fixtures/native-archive-corpus.json') | ConvertFrom-Json
foreach ($case in $cases) {
    $archive = Join-Path $output "$($case.id).pworld"
    $arguments = $case.args
    dotnet $ToolPath export $archive --schema 2 @arguments
    if ($LASTEXITCODE -ne 0) { throw "Export failed for $($case.id)." }
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    if ($hash -cne $case.archiveSha256) {
        throw "$($case.id) expected $($case.archiveSha256), received $hash."
    }
    $canonical = dotnet $ToolPath inspect $archive --canonical-sha256
    if ($LASTEXITCODE -ne 0 -or $canonical -cne $case.canonicalManifestSha256) {
        throw "$($case.id) canonical manifest expected $($case.canonicalManifestSha256), received $canonical."
    }
}
Write-Output "$($cases.Count) native archives matched on $([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture)."
