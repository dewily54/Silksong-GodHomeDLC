# SPDX-License-Identifier: MPL-2.0
param(
    [string]$PluginPath = "$PSScriptRoot/../bin/Release/netstandard2.1/SilkSongGodHome.dll",
    [string]$Pack = "$PSScriptRoot/../Challenges/Hard",
    [string]$SourceIndex = "$PSScriptRoot/Fixtures/verified-sources.csv"
)
$ErrorActionPreference = 'Stop'
$plugin = [Reflection.Assembly]::LoadFrom((Resolve-Path $PluginPath).Path)
$codec = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeJsonCodec', $true)
$catalog = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeArenaCatalog', $true)
$sources = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeEnemySources', $true)
$index = @{}
foreach ($row in Import-Csv $SourceIndex) {
    $index["$($row.Scene)/$($row.JournalId)/$($row.Name)"] = $true
}
$index['Cog_Dancers_boss/Cogwork Dancers/Dancer Control'] = $true
foreach ($retired in 'Greymoor_16','Library_13','Shellwood_18','Coral_Judge_Arena',
    'Cog_Dancers','Memory_Coral_Tower','Memory_Ant_Queen','Shadow_18') {
    if ($catalog::GetByIdOrScene('', $retired) -or $catalog::GetByIdOrScene('high_halls_forum', $retired)) {
        throw "Retired scene still accepted $retired"
    }
}
if ($codec::Deserialize('{"ArenaSceneName":"Ant_04"}').ArenaSceneName -ne 'Ant_04_mid' -or
    $codec::Deserialize('{"ArenaId":"slab_gauntlet"}').ArenaSceneName -ne 'Slab_16b') { throw 'Arena migration' }
$waves = $total = $reserves = 0
foreach ($arena in $catalog::AllArenas) {
    $id = "hard_$($arena.Id)"
    $file = Join-Path $Pack "$id.json"
    $room = $codec::Deserialize((Get-Content $file -Raw -Encoding utf8))
    $room = $codec::Deserialize($codec::Serialize($room.Clone()))
    # A new draft has no serialized stage. Its editor frame must match the
    # reference room even with every native camera lock disabled.
    if ([math]::Abs($arena.DefaultCenterX - $room.StageCenterX) -gt 0.01 -or
        [math]::Abs($arena.DefaultCenterY - 8 - $room.StageFloorY) -gt 0.01 -or
        [math]::Abs($arena.DefaultWidth - $room.StageWidth) -gt 0.01) {
        throw "Editor framing mismatch in $id"
    }
    if ($room.Id -cne $id -or $room.ArenaId -cne $arena.Id -or $room.ArenaSceneName -cne $arena.SceneName -or
        $room.StageWidth -lt 8 -or !$room.HeroStart -or $room.Waves.Count -lt 2 -or $sources::PlacementIssue($room)) {
        throw "Invalid room $id"
    }
    foreach ($wave in $room.Waves) {
        $opening = 0
        foreach ($sp in $wave.Spawns) {
            $key = "$($sp.DonorScene)/$($sp.JournalId)/$($sp.SourceObjectName)"
            if ($arena.SceneName -eq 'Dust_Chef' -and $sp.JournalId -notlike 'Roachkeeper Chef*') {
                throw "Unexpected kitchen enemy $key"
            }
            if (!$index[$key] -or $sources::Risk($sp.JournalId) -or !$sources::Contains($sp.JournalId) -or
                $sp.EntranceTime -ne 1 -or $sp.HpMultiplier -le 1 -or
                [Math]::Abs($sp.X - $room.StageCenterX) -ge $room.StageWidth/2 -or
                $sp.Y -le $room.StageFloorY -or $sp.Y -gt $room.StageFloorY+14) { throw "$id / $key" }
            if ($sp.Reinforcement) { $reserves++ } else { $opening++ }
            $total++
        }
        if (!$opening) { throw "Missing opening group $id" }
        $waves++
    }
    & "$PSScriptRoot/ChallengeWaves.ps1" -ChallengePath $file -PluginPath $PluginPath | Out-Null
}
"Passed $($catalog::AllArenas.Count) arenas, $waves waves, $total spawns including $reserves reserves"
