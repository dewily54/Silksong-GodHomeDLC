# SPDX-License-Identifier: MPL-2.0
param(
    [string]$PluginPath = "$PSScriptRoot/../bin/Release/netstandard2.1/SilkSongGodHome.dll",
    [string]$SourceIndex
)

$ErrorActionPreference = 'Stop'
$plugin = [System.Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $PluginPath).Path)
$codec = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeJsonCodec', $true)
$history = [Activator]::CreateInstance($plugin.GetType('SilkSongGodHome.Challenge.ChallengeEditHistory', $true))
$room = $codec::Deserialize('{"Name":"Trial","HeroStart":{"X":3,"Y":4},"Waves":[{"Spawns":[{"JournalId":"Bell Fly","X":7,"Y":8}]},{"Spawns":[]}]}')
$initial = $codec::Serialize($room)
$history.Record($room, 0, $null)
$room.Waves[0].Spawns[0].X = 21
$room.HeroStart.X = 5
$room.RecommendedLoadout.Enabled = $true
$history.Record($room, 1, $null)
$room.Waves.RemoveAt(0)
$restored = $history.Step($room, 0, $false)
if ($history.Wave -ne 1 -or $restored.Waves.Count -ne 2 -or $restored.Waves[0].Spawns[0].X -ne 21) { throw 'Wave deletion undo failed' }
$restored = $history.Step($restored, 1, $false)
if ($history.Wave -ne 0 -or $codec::Serialize($restored) -cne $initial) { throw 'Nested data leaked between snapshots' }
$restored = $history.Step($restored, 0, $true)
if ($restored.HeroStart.X -ne 5 -or !$restored.RecommendedLoadout.Enabled) { throw 'Redo failed' }
$history.Record($restored, 0, 'name')
$restored.Name = 'A'
$history.Record($restored, 0, 'name')
$restored.Name = 'AB'
if ($null -ne $history.Step($restored, 0, $true)) { throw 'A new edit must discard redo' }
$restored = $history.Step($restored, 0, $false)
if ($restored.Name -cne 'Trial') { throw 'Typing was not grouped' }
$history.Clear()
for ($i = 0; $i -lt 70; $i++) {
    $history.Record($restored, 0, $null)
    $restored.Name = "Edit $i"
}
for ($i = 0; $i -lt 64; $i++) { $restored = $history.Step($restored, 0, $false) }
if ($restored.Name -cne 'Edit 5' -or $null -ne $history.Step($restored, 0, $false)) { throw 'History bound failed' }
'Challenge history passed'

$sources = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeEnemySources', $true)
$fallbacks = @($sources::Candidates('bell fly', 'BELLTOWN_04'))
if ($fallbacks.Count -lt 2 -or $fallbacks[0] -cne 'BELLTOWN_04' -or @($fallbacks -eq 'Belltown_04').Count -ne 1) {
    throw 'Preferred scene must be first and not be repeated'
}
if (@($sources::Candidates('Unknown Enemy', 'CustomScene'))[0] -ne 'CustomScene') { throw 'Lost custom donor' }
if ($SourceIndex) {
    $groups = Import-Csv -LiteralPath $SourceIndex | Group-Object JournalId
    $count = 0
    foreach ($group in $groups) {
        $scenes = @($sources::Candidates($group.Name, $null))
        if (!$scenes.Count) { throw "Missing source for $($group.Name)" }
        foreach ($scene in $scenes) {
            if ($group.Group.Scene -notcontains $scene) { throw "Unknown scene $scene for $($group.Name)" }
            $count++
        }
    }
    "Verified $count sources for $($groups.Count) enemies"
}
'Challenge donor selection passed'
