#requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Destination = (Join-Path $PSScriptRoot '../artifacts'),
    [string] $PackageSource,
    [ValidatePattern('^10\.0\.\d+$')]
    [string] $RuntimeVersion = '10.0.12'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/AgentCanvas/AgentCanvas.fsproj'
$version = dotnet msbuild $project -getProperty:Version -nologo
if ($LASTEXITCODE -ne 0 -or $version -notmatch '^\d+\.\d+\.\d+([-.][a-zA-Z0-9.-]+)?$') {
    throw "Cannot read project version: $version"
}
$name = "AgentCanvas-$version-win-x64"
$output = Join-Path ([IO.Path]::GetFullPath($Destination, $PWD.Path)) $name
$zip = "$output.zip"
foreach ($path in @($output, $zip, "$zip.sha256")) {
    if (Test-Path -LiteralPath $path) { throw "Already exists: $path. Choose a fresh -Destination." }
}

$runtime = "-p:RuntimeFrameworkVersion=$RuntimeVersion"
$restoreOptions = @()
if ($PackageSource) {
    $restoreOptions = @('--source', (Resolve-Path -LiteralPath $PackageSource).Path, '-p:NuGetAudit=false')
}
dotnet restore $project -r win-x64 $runtime @restoreOptions
if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
dotnet publish $project --no-restore -c Release -r win-x64 --self-contained true $runtime -p:DebugType=None -p:DebugSymbols=false -o $output
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

# Use resolved deployment dependencies, not the test projects or the entire cache.
$assets = Get-Content -Raw -LiteralPath (Join-Path $root 'src/AgentCanvas/obj/project.assets.json') | ConvertFrom-Json -AsHashtable
$deps = Get-Content -Raw -LiteralPath (Join-Path $output 'AgentCanvas.deps.json') | ConvertFrom-Json -AsHashtable
foreach ($framework in @('NETCore', 'AspNetCore')) {
    if (-not $deps.libraries.Contains("runtimepack.Microsoft.$framework.App.Runtime.win-x64/$RuntimeVersion")) {
        throw "Missing $framework runtime $RuntimeVersion."
    }
}
$licenseDir = (New-Item -ItemType Directory -Path (Join-Path $output 'licenses')).FullName
Copy-Item -LiteralPath (Join-Path $root 'docs/quick-start.md') -Destination (Join-Path $output '使用说明.md')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'licenses/Apache-2.0.txt') -Destination $licenseDir
$mit = $null
$lines = @(
    "AgentCanvas $version (Windows x64) - third-party components"
    'License texts and package notices are in the licenses folder.'
    'MIT terms apply with each respective copyright listed below.'
    ''
)
foreach ($entry in ($deps.libraries.Keys | Sort-Object)) {
    if ($deps.libraries[$entry].type -eq 'project') { continue }
    $package = $entry -replace '^runtimepack\.', ''
    $id, $revision = $package.Split('/')
    $spec = $assets.packageFolders.Keys | ForEach-Object {
        Join-Path $_ "$($package.ToLowerInvariant())/$($id.ToLowerInvariant()).nuspec"
    } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    if (-not $spec) { throw "Missing metadata for $package." }
    $metadata = ([xml](Get-Content -Raw -LiteralPath $spec)).package.metadata
    $license = $metadata.license.InnerText
    if ($license -notin @('MIT', 'Apache-2.0', 'LICENSE')) { throw "Check license for $package." }
    $lines += "$id $revision | $license | $($metadata.authors) | $($metadata.copyright)".TrimEnd(' ', '|')
    $files = Get-ChildItem -LiteralPath (Split-Path -Parent $spec) -File |
        Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)(\.txt)?$'
    if ($license -eq 'LICENSE' -and 'LICENSE' -notin $files.Name) { throw "Missing license for $package." }
    foreach ($file in $files) {
        Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $licenseDir "$id-$($file.BaseName).txt")
        if ($id -eq 'Microsoft.NETCore.App.Runtime.win-x64' -and $file.BaseName -eq 'LICENSE') {
            $terms = Get-Content -Raw -LiteralPath $file.FullName
            $offset = $terms.IndexOf('Permission is hereby granted')
            if ($offset -lt 0) { throw 'Check the runtime MIT license text.' }
            $mit = $terms.Substring($offset).Trim()
        }
    }
}
if (-not $mit) { throw 'Missing MIT terms.' }
$lines + @('', 'MIT terms', $mit) | Set-Content -LiteralPath (Join-Path $output 'THIRD-PARTY-NOTICES.txt') -Encoding utf8

$payload = @(Get-ChildItem -LiteralPath $output -File -Recurse -Force)
foreach ($file in $payload) {
    if ($file.Name -match '(\.db(-.*)?|\.pdb|\.log|\.trx|\.agentcanvaslib|\.excalidrawlib|\.toml)$|^AgentCanvas\.(Tests|Acceptance)' -or
        ($file.Extension -eq '.exe' -and $file.Name -notin @('AgentCanvas.exe', 'createdump.exe'))) {
        throw "Unexpected payload file: $($file.Name)"
    }
}
if ('AgentCanvas.exe' -notin $payload.Name) { throw 'Missing executable.' }

# Check the uncompressed bytes of every entry against the runnable folder.
[IO.Compression.ZipFile]::CreateFromDirectory($output, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    if ($archive.Entries.Count -ne $payload.Count) { throw 'Incomplete archive.' }
    foreach ($file in $payload) {
        $relative = [IO.Path]::GetRelativePath($output, $file.FullName).Replace('\', '/')
        $entry = $archive.GetEntry("$name/$relative")
        if (-not $entry -or $entry.Length -ne $file.Length) { throw "Bad entry: $relative" }
        $stream = $entry.Open()
        try { $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        if ($digest -ne (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash) { throw "Bad hash for $relative." }
    }
} finally { $archive.Dispose() }
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
"$hash  $name.zip" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
[pscustomobject]@{ File = $zip; Entries = $payload.Count; Bytes = (Get-Item -LiteralPath $zip).Length; SHA256 = $hash }
