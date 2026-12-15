#Requires -Version 7.0

[CmdletBinding(DefaultParameterSetName = 'Package', SupportsShouldProcess)]
param(
    [Parameter(Mandatory, ParameterSetName = 'Package')]
    [ValidatePattern('^v[0-9][0-9A-Za-z._-]*$')]
    [string] $Tag,

    [Parameter(Mandatory, ParameterSetName = 'Package')]
    [string] $OutputDirectory,

    [Parameter(Mandatory, ParameterSetName = 'Publish')]
    [string] $Archive,

    [Parameter(Mandatory, ParameterSetName = 'Publish')]
    [ValidatePattern('^[0-9A-Za-z_]+$')]
    [string] $SteamUser,

    [Parameter(ParameterSetName = 'Publish')]
    [string] $SteamCmd = 'steamcmd.exe',

    [Parameter(ParameterSetName = 'Publish')]
    [ValidatePattern('^[^"\r\n\\]*$')]
    [string] $ChangeNote
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$modName = 'rimworld-ppi'
$packageId = 'faustman.personapsycastinfusion'
$workshopId = '3856789558'
$contentPaths = @('About', 'Assemblies', 'Compat', 'Defs', 'Languages', 'LoadFolders.xml', 'Textures')
$requiredFiles = @('About/About.xml', 'Assemblies/PersonaPsycastInfusion.dll', 'Compat/VPE/Assemblies/PpiVpe.dll', 'LoadFolders.xml')

function Assert-ModArchive([string] $Path) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        foreach ($file in $requiredFiles) {
            $entry = $zip.GetEntry($file)
            if ($null -eq $entry -or $entry.Length -eq 0) {
                throw "Missing or empty file in release ZIP: $file"
            }
        }

        $reader = [IO.StreamReader]::new($zip.GetEntry('About/About.xml').Open())
        try {
            [xml] $metadata = $reader.ReadToEnd()
            if ($metadata.ModMetaData.packageId -ne $packageId) {
                throw "About.xml in this ZIP must have package ID $packageId."
            }
        }
        finally {
            $reader.Dispose()
        }
    }
    finally {
        $zip.Dispose()
    }
}

if ($PSCmdlet.ParameterSetName -eq 'Package') {
    $repo = Split-Path -Parent $PSScriptRoot
    $output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
    [IO.Directory]::CreateDirectory($output) | Out-Null
    $destination = Join-Path $output "$modName-$Tag.zip"
    $temporaryZip = Join-Path $output "$([guid]::NewGuid()).zip"
    try {
        git -C $repo archive --format=zip --output=$temporaryZip HEAD -- @contentPaths ':(exclude)About/PublishedFileId.txt' ':(exclude,glob)**/Source/**'
        if ($LASTEXITCODE -ne 0) {
            throw "git archive failed with exit code $LASTEXITCODE."
        }

        Assert-ModArchive $temporaryZip
        [IO.File]::Move($temporaryZip, $destination, $true)
        $destination
    }
    finally {
        [IO.File]::Delete($temporaryZip)
    }

    return
}

$archivePath = (Resolve-Path -LiteralPath $Archive).ProviderPath
Assert-ModArchive $archivePath

if (-not $PSCmdlet.ShouldProcess("Workshop item $workshopId", "Publish $archivePath")) {
    return
}

$steamCmdPath = (Get-Command -Name $SteamCmd -CommandType Application).Source
if (-not $ChangeNote) {
    $ChangeNote = 'Release ' + [IO.Path]::GetFileNameWithoutExtension($archivePath)
    if ($ChangeNote -match '["\r\n\\]') {
        throw 'Pass -ChangeNote without quotation marks, backslashes, or line breaks.'
    }
}

$staging = [IO.Directory]::CreateTempSubdirectory('rimworld-workshop-')
try {
    $content = Join-Path $staging.FullName 'content'
    [IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $content)
    $vdf = Join-Path $staging.FullName 'update.vdf'
    $vdfContentPath = $content.Replace('\', '/')

    @"
"workshopitem"
{
    "appid" "294100"
    "publishedfileid" "$workshopId"
    "contentfolder" "$vdfContentPath"
    "changenote" "$ChangeNote"
}
"@ | Set-Content -LiteralPath $vdf -Encoding utf8NoBOM

    $steamOutput = & $steamCmdPath '+@ShutdownOnFailedCommand' '1' '+login' $SteamUser '+workshop_build_item' $vdf '+quit' |
        ForEach-Object { Write-Host $_; $_ }
    if ($LASTEXITCODE -ne 0 -or ($steamOutput -join "`n") -notmatch 'Committing update[.\s]*Success\b|Success\.\s*Published\s*File\s*Id') {
        throw "SteamCMD did not confirm the update for Workshop item $workshopId. Check its output before retrying."
    }
}
finally {
    $staging.Delete($true)
}
