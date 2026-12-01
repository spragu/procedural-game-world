param(
    [Parameter(Mandatory)]
    [string] $ArchivePath,
    [switch] $GenerateNative
)

$ErrorActionPreference = 'Stop'
$fixture = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'fixtures/golden-world.json') | ConvertFrom-Json

if ($GenerateNative) {
    $project = Join-Path $PSScriptRoot '../src/ProceduralWorld.Bench'
    $size = "$($fixture.worldWidth)x$($fixture.worldHeight)"
    dotnet run --project $project -c Release -- --export $ArchivePath --seed $fixture.seed --shape $fixture.shape --world-size $size --tile-size $fixture.tileSize
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ArchivePath).Path)
try {
    $entry = $zip.GetEntry('manifest.json')
    if ($null -eq $entry) { throw 'Golden archive has no manifest.' }
    $reader = [IO.StreamReader]::new($entry.Open())
    try {
        $manifest = $reader.ReadToEnd() | ConvertFrom-Json
    } finally { $reader.Dispose() }
} finally { $zip.Dispose() }

if ($manifest.options.seed -ne $fixture.seed -or $manifest.options.shape -cne $fixture.shape -or
    $manifest.dimensions.worldWidth -ne $fixture.worldWidth -or $manifest.dimensions.worldHeight -ne $fixture.worldHeight -or
    $manifest.dimensions.tileSize -ne $fixture.tileSize -or !$manifest.layers.hasGameplay) {
    throw 'Golden archive recipe differs from the fixture.'
}

foreach ($field in 'fingerprint', 'contentHash') {
    if ($manifest.$field -cne $fixture.$field) {
        throw "Golden archive $field mismatch. Expected $($fixture.$field), received $($manifest.$field)."
    }
}
Write-Output "Golden fingerprint and content hash match for '$ArchivePath'."
