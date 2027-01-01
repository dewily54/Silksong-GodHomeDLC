# SPDX-License-Identifier: MPL-2.0
param(
    [string]$PluginPath = "$PSScriptRoot/../bin/Release/netstandard2.1/SilkSongGodHome.dll",
    [string]$ChallengePath = "$PSScriptRoot/Fixtures/can_kusatmasi.json"
)

$ErrorActionPreference = 'Stop'
$plugin = [System.Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $PluginPath).Path)
$codec = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeJsonCodec', $true)
$editType = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeSpawnEdit', $true)
$room = $codec::Deserialize((Get-Content -LiteralPath $ChallengePath -Raw -Encoding utf8))
$before = $codec::Serialize($room)
$wave = $room.Waves[3]
$original = $wave.Spawns[2]
if ($original.JournalId -ne 'Song Handmaiden') { throw 'Expected a Clawmaiden in test fixture' }

# Cancel discards the working copy, even after swapping the creature.
$cancel = [Activator]::CreateInstance($editType, [object[]]@($wave, 2))
$cancel.Spawn.X = 35
$cancel.ReplaceCreature('Other', 'Different', 'OtherScene', 'OtherObject')
if ($codec::Serialize($room) -cne $before) { throw 'Edit leaked into the draft before Apply' }

$edit = [Activator]::CreateInstance($editType, [object[]]@($wave, 2))
$spawn = $edit.Spawn
$spawn.X = 25.5
$spawn.Y = 9.75
$spawn.FacingRight = !$original.FacingRight
if ($spawn.PositionStep -ne 0.5 -or $spawn.EntranceTime -ne 1) { throw 'Missing legacy spawn defaults' }
$spawn.PositionStep = 0.1
$spawn.EntranceTime = 3.5
$spawn.Delay = 1.25
$spawn.HpMultiplier = 1.75
$spawn.SpawnStyle = 2
$spawn.Reinforcement = $true
$spawn.IsVoid = $true
$replacement = $room.Waves[1].Spawns[0]
$edit.ReplaceCreature($replacement.JournalId, $replacement.DisplayName, $replacement.DonorScene, $replacement.SourceObjectName)
if (!$edit.Apply() -or $cancel.Apply()) { throw 'Expected a single commit to the selected slot' }
$spawn.X = -100
$copy = $codec::Deserialize($codec::Serialize($room))
$saved = $copy.Waves[3].Spawns[2]
foreach ($key in 'JournalId','DisplayName','DonorScene','SourceObjectName') {
    if ($saved.$key -cne $replacement.$key) { throw "Incorrect creature field $key" }
}
if ($saved.X -ne 25.5 -or $saved.Y -ne 9.75 -or $saved.Delay -ne 1.25 -or
    [Math]::Abs($saved.PositionStep - 0.1) -gt 0.001 -or $saved.EntranceTime -ne 3.5 -or
    $saved.HpMultiplier -ne 1.75 -or $saved.SpawnStyle -ne 2 -or !$saved.IsVoid -or
    !$saved.Reinforcement -or $saved.FacingRight -eq $original.FacingRight) { throw 'Lost spawn options' }
$copy.Waves[3].Spawns[2] = $original
if ($codec::Serialize($copy) -cne $before) { throw 'Another slot or wave changed' }
Write-Output 'Passed spawn editing, cancel, replacement, stale edit and JSON round trip'
