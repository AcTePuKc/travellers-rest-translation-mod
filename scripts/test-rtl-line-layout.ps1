param([string]$GameDir = 'F:\SteamLibrary\steamapps\common\Travellers Rest\Windows')
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameDir 'TravellersRest_Data/Managed'
$refs = @('UnityEngine.CoreModule.dll', 'Unity.TextMeshPro.dll') | ForEach-Object { Join-Path $managed $_ }
foreach ($ref in $refs) { [void][Reflection.Assembly]::LoadFrom($ref) }
$compileRefs = $refs + @((Join-Path $PSHOME 'ref/netstandard.dll'), (Join-Path $PSHOME 'ref/System.Runtime.dll'))
Add-Type -Path (Join-Path $PSScriptRoot '../src/TravellersRestTranslationMod/RtlLineLayout.cs') -ReferencedAssemblies $compileRefs
$helper = ([AppDomain]::CurrentDomain.GetAssemblies() | ForEach-Object { $_.GetType('TravellersRestTranslationMod.RtlLineLayout') } | Where-Object { $_ })[0]
function New-TestInfo([bool]$hardBreak, [bool]$arabic, [bool]$largeLastLine) {
    $info = [TMPro.TMP_TextInfo]::new()
    $info.lineCount = 3
    $info.characterCount = 6
    $info.lineInfo = [TMPro.TMP_LineInfo[]]::new(3)
    $mesh = [Activator]::CreateInstance([TMPro.TMP_MeshInfo])
    $mesh.vertices = [UnityEngine.Vector3[]]::new(24)
    $info.meshInfo[0] = $mesh
    for ($line = 0; $line -lt 3; $line++) {
        $bounds = [TMPro.TMP_LineInfo]::new()
        $bounds.firstCharacterIndex = $line * 2
        $bounds.lastCharacterIndex = $line * 2 + 1
        $bounds.baseline = -20 * $line
        $bounds.ascender = $bounds.baseline + 8
        $bounds.descender = $bounds.baseline - 2
        if ($largeLastLine -and $line -eq 2) { $bounds.descender -= 5 }
        $info.lineInfo[$line] = $bounds
        for ($j = 0; $j -lt 2; $j++) {
            $i = $line * 2 + $j
            $character = [TMPro.TMP_CharacterInfo]::new()
            $character.character = if ($arabic) { [char]0xFE8D } else { [char]'A' }
            if ($hardBreak -and $i -eq 1) { $character.character = [char]10 }
            $character.isVisible = $character.character -ne [char]10
            $character.vertexIndex = $i * 4
            $character.baseLine = $bounds.baseline
            $info.characterInfo[$i] = $character
            for ($corner = 0; $corner -lt 4; $corner++) { $info.meshInfo[0].vertices[$i*4+$corner].y = $bounds.baseline }
        }
    }
    return $info
}
$info = New-TestInfo $false $true $false
$helper.GetMethod('Apply').Invoke($null, @($info))
if ($info.characterInfo[0].baseLine -ne -40 -or $info.characterInfo[4].baseLine -ne 0 -or $info.meshInfo[0].vertices[0].y -ne -40) { throw 'Soft wrap order or mesh failed' }
Write-Output 'PASS soft wrap order and mesh vertices'
$helper.GetMethod('Apply').Invoke($null, @($info))
if ($info.characterInfo[0].baseLine -ne -40 -or $info.meshInfo[0].vertices[0].y -ne -40) { throw 'Repeated layout flipped geometry back' }
Write-Output 'PASS repeated layout is idempotent'
$info = New-TestInfo $false $true $false
for ($line = 0; $line -lt 3; $line++) {
    $bounds = $info.lineInfo[$line]
    $extents = $bounds.lineExtents
    $maximum = $extents.max
    $maximum.x = 100 - 30 * $line
    $extents.max = $maximum
    $bounds.lineExtents = $extents
    $info.lineInfo[$line] = $bounds
}
$helper.GetMethod('Apply').Invoke($null, @($info))
if ($info.lineInfo[2].lineExtents.max.x -ne 100 -or $info.characterInfo[4].origin -ne 60 -or $info.meshInfo[0].vertices[16].x -ne 60) { throw 'Short first reading line is not right aligned' }
Write-Output 'PASS short lines align to paragraph right edge'
$info = New-TestInfo $true $true $false
$helper.GetMethod('Apply').Invoke($null, @($info))
if ($info.characterInfo[0].baseLine -ne 0 -or $info.characterInfo[2].baseLine -ne -40 -or $info.characterInfo[4].baseLine -ne -20) { throw 'Explicit paragraph boundary failed' }
Write-Output 'PASS explicit paragraph boundary'
$info = New-TestInfo $false $false $false
$helper.GetMethod('Apply').Invoke($null, @($info))
if ($info.characterInfo[0].baseLine -ne 0 -or $info.characterInfo[4].baseLine -ne -40) { throw 'Latin text changed' }
Write-Output 'PASS Latin text unchanged'
$info = New-TestInfo $false $true $true
$helper.GetMethod('Apply').Invoke($null, @($info))
if ($info.lineInfo[2].ascender -ne 8 -or $info.lineInfo[0].descender -ne -47 -or $info.lineInfo[2].descender -le $info.lineInfo[1].ascender) { throw 'Variable size line boxes overlap' }
Write-Output 'PASS variable size line heights'
