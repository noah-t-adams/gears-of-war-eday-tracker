<#
.SYNOPSIS
Lists the missing lore collectibles in a Gears of War: E-Day campaign save.

.EXAMPLE
.\Find-EDayCollectibles.ps1

.EXAMPLE
.\Find-EDayCollectibles.ps1 -SavePath 'C:\Backups\TCAccountProgressionSavepoint.sav' -AsJson

.NOTES
Keep EDayCollectibles.csv beside this script. The catalog contains item IDs
from the Windows game and map links from https://edaynetwork.com/collectibles-map.
The script reads local files and requires no network connection.
#>
[CmdletBinding()]
param(
    [string] $SavePath = (Join-Path $env:LOCALAPPDATA 'Packages\Microsoft.Fairlightbasegame_8wekyb3d8bbwe\SystemAppData\wgs'),
    [switch] $AsJson
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# A one-byte encoding keeps regex indexes aligned with offsets in the Unreal save.
$binaryEncoding = [Text.Encoding]::GetEncoding(28591)
$accountClass = '/Script/TCAccountProgress.TCAccountProgressSubsystem'

function Read-AccountSave {
    param([System.IO.FileInfo] $File)

    $File.Refresh()
    $lastWrite = $File.LastWriteTimeUtc
    $bytes = [IO.File]::ReadAllBytes($File.FullName)
    if ($bytes.Length -lt 4 -or [Text.Encoding]::ASCII.GetString($bytes, 0, 4) -cne 'GVAS') {
        return
    }

    $data = $binaryEncoding.GetString($bytes)
    if ($data.Contains($accountClass)) {
        $File.Refresh()
        if (-not $File.Exists -or $File.Length -ne $bytes.Length -or $File.LastWriteTimeUtc -ne $lastWrite) {
            throw 'The account save changed while it was being read. Try again once the game finishes saving.'
        }
        [pscustomobject]@{ File = $File; Bytes = $bytes; Data = $data }
    }
}

function Get-CollectedIds {
    param($Save, [hashtable] $CatalogById)

    # UE 5.6 tagged ArrayProperty containing TCAccountProgressCollectibleState structs.
    $arrayPattern = 'CollectibleStates\x00\x0E\x00\x00\x00ArrayProperty\x00(?<size>.{4})\x0F\x00\x00\x00StructProperty\x00\x03\x00\x00\x00\x00(?<count>.{4})'
    $header = [regex]::Match($Save.Data, $arrayPattern, 'Singleline')
    if (-not $header.Success) {
        throw 'The account save has no supported collectible array. The game may have changed its save format.'
    }

    $start = $header.Groups['count'].Index
    $size = [BitConverter]::ToInt32($Save.Bytes, $header.Groups['size'].Index)
    $count = [BitConverter]::ToInt32($Save.Bytes, $start)
    if ($size -lt 4 -or $size -gt ($Save.Bytes.Length - $start) -or $count -lt 0) {
        throw 'The collectible array is incomplete or malformed. Wait for the game to finish saving and try again.'
    }

    $idTag = 'UniqueID\x00.{4}StructProperty\x00.{8}ScriptStruct /Script/CoreUObject\.Guid\x00\x01\x10\x00\x00\x00(?<id>.{16})'
    $statusTag = 'CompletionStatus\x00.{4}IntProperty\x00.{8}int32\x00\x01\x04\x00\x00\x00(?<status>.{4})'
    $payload = $Save.Data.Substring($start, $size)
    $records = [regex]::Matches($payload, $idTag + '.{0,100}?' + $statusTag, 'Singleline')
    if ($records.Count -ne $count) {
        throw "Expected $count collectible records and decoded $($records.Count). This save format needs an updated reader."
    }

    $seen = @{}
    $collected = @{}
    foreach ($record in $records) {
        $id = [BitConverter]::ToString($Save.Bytes, $start + $record.Groups['id'].Index, 16).Replace('-', '')
        $status = [BitConverter]::ToInt32($Save.Bytes, $start + $record.Groups['status'].Index)
        if ($seen.ContainsKey($id) -or $status -notin 0, 1) {
            throw 'The save contains a duplicate ID or an unrecognized collectible status.'
        }
        if (-not $CatalogById.ContainsKey($id)) {
            throw "The save contains collectible ID $id, which is absent from this campaign catalog."
        }
        $seen.Add($id, $true)
        if ($status -eq 1) {
            $collected.Add($id, $true)
        }
    }
    return $collected
}

$catalog = @(Import-Csv -LiteralPath (Join-Path $PSScriptRoot 'EDayCollectibles.csv'))
$catalogById = @{}
foreach ($row in $catalog) {
    if ($row.Id -notmatch '^[0-9A-F]{32}$' -or $catalogById.ContainsKey($row.Id)) {
        throw 'The collectible catalog contains an invalid or duplicate ID.'
    }
    $catalogById.Add($row.Id, $row)
}
if ($catalog.Count -ne 140) {
    throw "Expected 140 campaign collectibles in the catalog and found $($catalog.Count)."
}

$target = Get-Item -LiteralPath $SavePath
$saves = @(if ($target.PSIsContainer) {
    Get-ChildItem -LiteralPath $target.FullName -Recurse -Force -File |
        Where-Object { $_.Name -notlike 'container.*' -and $_.Name -ne 'containers.index' } |
        ForEach-Object { Read-AccountSave $_ }
} else {
    Read-AccountSave $target
})
if ($saves.Count -eq 0) {
    throw 'No account progress save was found. Use -SavePath to select a synced E-Day save folder or a local copy of the account progress file.'
}
if ($saves.Count -gt 1) {
    $candidates = $saves | ForEach-Object { $_.File.FullName }
    throw ("More than one account progress save was found. Use -SavePath to choose one:`n" + ($candidates -join "`n"))
}

$save = $saves[0]
$collected = Get-CollectedIds $save $catalogById
$remaining = @($catalog | Where-Object { -not $collected.ContainsKey($_.Id) } |
    Sort-Object Chapter, Item | Select-Object Chapter, ChapterName, Item, MapUrl)
$report = [pscustomobject]@{
    SaveLastWritten = $save.File.LastWriteTime.ToString('o')
    Collected = $collected.Count
    Total = $catalog.Count
    Remaining = $remaining
}

if ($AsJson) {
    $report | ConvertTo-Json -Depth 4
    return
}

Write-Output ("Campaign collectibles: {0}/{1} recorded, {2} missing" -f $report.Collected, $report.Total, $remaining.Count)
Write-Output ("Save last written: {0:g}" -f $save.File.LastWriteTime)
foreach ($chapter in ($remaining | Group-Object Chapter)) {
    Write-Output ("`n{0} - {1}" -f $chapter.Name, $chapter.Group[0].ChapterName)
    foreach ($item in $chapter.Group) {
        Write-Output ("  {0}" -f $item.Item)
        Write-Output ("    {0}" -f $item.MapUrl)
    }
}
