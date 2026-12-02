param(
    [Parameter(Mandatory)]
    [string] $ArchivePath,
    [switch] $GenerateNative,
    [switch] $SchemaTwo
)

$ErrorActionPreference = 'Stop'
$fixture = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'fixtures/golden-world.json') | ConvertFrom-Json
$schema = if ($SchemaTwo) { 2 } else { 1 }

if ($GenerateNative) {
    $project = Join-Path $PSScriptRoot '../src/ProceduralWorld.Bench'
    $size = "$($fixture.worldWidth)x$($fixture.worldHeight)"
    dotnet run --project $project -c Release -- --export $ArchivePath --schema $schema --seed $fixture.seed --shape $fixture.shape --world-size $size --tile-size $fixture.tileSize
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

    if ($null -ne $fixture.collisionSha256) {
        $collisionEntry = $zip.GetEntry('collision.bin')
        if ($null -eq $collisionEntry -or $collisionEntry.Length -ne $manifest.dimensions.width * $manifest.dimensions.height) {
            throw 'Golden archive has no complete collision plane.'
        }
        $collisionStream = $collisionEntry.Open()
        try {
            $collisionHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($collisionStream))
        } finally { $collisionStream.Dispose() }
        if ($collisionHash -cne $fixture.collisionSha256 -or $collisionHash -cne $manifest.collisionSha256) {
            throw "Golden archive collision hash mismatch. Expected $($fixture.collisionSha256), received $collisionHash."
        }
    }
    if ($null -ne $fixture.traversalSha256) {
        $traversalEntry = $zip.GetEntry('metadata/traversal.json')
        if ($null -eq $traversalEntry) { throw 'Golden archive has no traversal table.' }
        $traversalStream = $traversalEntry.Open()
        try {
            $traversalHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($traversalStream))
        } finally { $traversalStream.Dispose() }
        if ($traversalHash -cne $fixture.traversalSha256) {
            throw "Golden archive traversal hash mismatch. Expected $($fixture.traversalSha256), received $traversalHash."
        }
    }
    if ($null -ne $fixture.catalogueSha256) {
        $catalogueEntry = $zip.GetEntry('metadata/catalogues.json')
        if ($null -eq $catalogueEntry) { throw 'Golden archive has no catalogue snapshot.' }
        $catalogueStream = $catalogueEntry.Open()
        try {
            $catalogueHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($catalogueStream))
        } finally { $catalogueStream.Dispose() }
        if ($catalogueHash -cne $fixture.catalogueSha256 -or $catalogueHash -cne $manifest.catalogueSha256) {
            throw "Golden archive catalogue hash mismatch. Expected $($fixture.catalogueSha256), received $catalogueHash."
        }
    }
} finally { $zip.Dispose() }

if ($manifest.schemaVersion -ne $schema -or
    $manifest.options.seed -ne $fixture.seed -or $manifest.options.shape -cne $fixture.shape -or
    $manifest.dimensions.worldWidth -ne $fixture.worldWidth -or $manifest.dimensions.worldHeight -ne $fixture.worldHeight -or
    $manifest.dimensions.tileSize -ne $fixture.tileSize -or !$manifest.layers.hasGameplay) {
    throw 'Golden archive recipe differs from the fixture.'
}

$expectedContentHash = if ($SchemaTwo) { $fixture.schemaTwoContentHash } else { $fixture.contentHash }
if ($manifest.fingerprint -cne $fixture.fingerprint -or $manifest.contentHash -cne $expectedContentHash) {
    throw "Golden archive integrity mismatch. Expected fingerprint $($fixture.fingerprint) and content hash $expectedContentHash, received $($manifest.fingerprint) and $($manifest.contentHash)."
}
if ($SchemaTwo) {
    $archiveHash = (Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash
    if ($archiveHash -cne $fixture.schemaTwoArchiveSha256) {
        throw "Golden ZIP hash mismatch. Expected $($fixture.schemaTwoArchiveSha256), received $archiveHash."
    }
}
Write-Output "Golden fingerprint and archive hashes match for '$ArchivePath'."
