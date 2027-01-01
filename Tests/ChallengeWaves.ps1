# SPDX-License-Identifier: MPL-2.0
param(
    [string]$ChallengePath,
    [string]$PluginPath = "$PSScriptRoot/../bin/Release/netstandard2.1/SilkSongGodHome.dll"
)

$ErrorActionPreference = 'Stop'
$plugin = [System.Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $PluginPath).Path)
$codec = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeJsonCodec', $true)
$trackerType = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeWaveProgress', $true)

function Test-ChallengeProgress([string]$Json) {
    $source = ConvertFrom-Json -InputObject $Json
    $draft = $codec::Deserialize($Json)
    $room = $codec::Deserialize($codec::Serialize($draft.Clone()))
    if ($room.Waves.Count -ne $source.Waves.Count) { throw 'Wave count changed during save/load' }
    $tracker = [Activator]::CreateInstance($trackerType)
    if ($tracker.TryEnd() -or $tracker.TryBegin(1, [int[]]@(42))) { throw 'Started out of order' }
    $nextId = 1
    $wave = 0
    foreach ($original in $source.Waves) {
        $spawns = $room.Waves[$source.Waves.IndexOf($original)].Spawns
        if ($spawns.Count -ne $original.Spawns.Count) { throw 'Spawn count changed' }
        if (!$spawns.Count) { continue }
        $opening = [System.Collections.Generic.List[int]]::new()
        $reserves = [System.Collections.Generic.List[int]]::new()
        for ($i = 0; $i -lt $spawns.Count; $i++) {
            $expected = $original.Spawns[$i]
            $actual = $spawns[$i]
            $expectedStyle = if ($expected.SpawnStyle -eq 2) { 2 } else { 0 }
            if ($actual.JournalId -cne $expected.JournalId -or
                $actual.Delay -ne [float]$expected.Delay -or $actual.SpawnStyle -ne $expectedStyle -or
                $actual.Reinforcement -ne [bool]$expected.Reinforcement) {
                throw "Spawn data changed at wave $wave, slot $i"
            }
            if ($actual.Reinforcement) { $reserves.Add($nextId++) }
            else { $opening.Add($nextId++) }
        }
        $firstId = $nextId - $spawns.Count
        $ids = $opening.ToArray() + $reserves.ToArray() -as [int[]]
        if (!$tracker.TryBegin($wave, $opening.ToArray(), $reserves.ToArray())) { throw "Wave $wave failed to start" }
        if ($tracker.TryBegin($wave, $ids) -or $tracker.TryBegin($wave + 1, $ids)) { throw 'Overlapping waves' }
        $tracker.ConfirmDeath(-100) # unrelated summon
        $tracker.ConfirmDeath($firstId - 1) # previous wave
        $tracker.ConfirmDeath($nextId) # future wave
        $trigger = [Math]::Ceiling($opening.Count / 2)
        if ($opening.Count -and $reserves.Count) { $tracker.ConfirmDeath($reserves[0]) }
        for ($i = 0; $i -lt $ids.Length; $i++) {
            $shouldRelease = $reserves.Count -gt 0 -and $trigger -gt 0 -and $i -eq $trigger
            if ($tracker.TryReleaseReinforcements() -ne $shouldRelease -or $tracker.TryReleaseReinforcements()) {
                throw "Incorrect reinforcement timing at wave $wave after $i kills"
            }
            $pending = if ($i -lt $trigger) { $reserves.Count } else { 0 }
            if ($tracker.Pending -ne $pending) { throw "Incorrect reserve count in wave $wave" }
            if ($tracker.Remaining -ne $ids.Length - $i -or $tracker.TryEnd()) {
                throw "Premature end at wave $wave, slot $i"
            }
            $tracker.ConfirmDeath($ids[$i])
            $tracker.ConfirmDeath($ids[$i])
        }
        if (!$tracker.TryEnd() -or $tracker.TryEnd() -or $tracker.TryBegin($wave, $ids)) {
            throw "Wave $wave did not end exactly once"
        }
        $wave++
    }
    Write-Output "Passed $wave nonempty waves, $($room.TotalEnemyCount) spawns"
}

Test-ChallengeProgress '{"Waves":[{"Spawns":[{"JournalId":"A"},{"JournalId":"A","Delay":3.5,"SpawnStyle":1}]},{"Spawns":[]},{"Spawns":[{"JournalId":"B","SpawnStyle":2}]}]}'
Test-ChallengeProgress '{"Waves":[{"Spawns":[{"JournalId":"B","Reinforcement":true},{"JournalId":"A"},{"JournalId":"A"},{"JournalId":"A"}]},{"Spawns":[{"JournalId":"B","Reinforcement":true}]}]}'
# All starters die in one frame, before the runner gets to dispatch the reserves.
$burst = [Activator]::CreateInstance($trackerType)
if (!$burst.TryBegin(0, [int[]]@(1,2), [int[]]@(3))) { throw 'Burst test failed to start' }
$burst.ConfirmDeath(1)
$burst.ConfirmDeath(2)
if ($burst.TryEnd() -or !$burst.TryReleaseReinforcements() -or $burst.TryEnd()) { throw 'Burst skipped reserves' }
$burst.ConfirmDeath(3)
if (!$burst.TryEnd()) { throw 'Burst wave stuck' }
if ($ChallengePath) {
    Test-ChallengeProgress (Get-Content -Raw -LiteralPath $ChallengePath)
}
