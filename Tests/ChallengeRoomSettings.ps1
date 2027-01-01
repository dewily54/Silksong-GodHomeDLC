# SPDX-License-Identifier: MPL-2.0
param([string]$PluginPath = "$PSScriptRoot/../bin/Release/netstandard2.1/SilkSongGodHome.dll")
$ErrorActionPreference = 'Stop'
$plugin = [System.Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $PluginPath).Path)
$codec = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeJsonCodec', $true)
$old = '{"Id":"legacy","RecommendedLoadout":{"Enabled":true,"CrestId":"Hunter","EquippedTools":["Tool"],"MaxMasks":4,"NeedleLevel":0,"ToolDamageLevel":2,"ToolCapacityLevel":4},"Waves":[{"Spawns":[]}]}'
$room = $codec::Deserialize($old)
$json = $codec::Serialize($room.Clone())
if ($null -ne $room.HeroStart -or $json -match 'HeroStart|CrestId|EquippedTools|MaxMasks') { throw 'Obsolete fields or custom entry on legacy room' }
$levels = $codec::Deserialize($json).RecommendedLoadout
if (!$levels.Enabled -or $levels.NeedleLevel -ne 0 -or $levels.ToolDamageLevel -ne 2 -or $levels.ToolCapacityLevel -ne 4) { throw 'Legacy levels lost' }

$new = '{"Id":"custom","HeroStart":{"X":26.125,"Y":5.75,"FacingRight":false},"RecommendedLoadout":{"Enabled":true,"NeedleLevel":3,"ToolDamageLevel":1,"ToolCapacityLevel":0}}'
$room = $codec::Deserialize($new)
$draft = $room.Clone()
$draft.HeroStart.X = 18
$draft.HeroStart.FacingRight = $true
$draft.RecommendedLoadout.ToolCapacityLevel = 3
$saved = $codec::Deserialize($codec::Serialize($room))
if ($saved.HeroStart.X -ne 26.125 -or $saved.HeroStart.Y -ne 5.75 -or $saved.HeroStart.FacingRight -or $saved.RecommendedLoadout.ToolCapacityLevel -ne 0) { throw 'Hornet start or levels changed through edit copy' }
$saved = $codec::Deserialize($codec::Serialize($draft))
if ($saved.HeroStart.X -ne 18 -or !$saved.HeroStart.FacingRight -or $saved.RecommendedLoadout.ToolCapacityLevel -ne 3) { throw 'Edited start lost' }
$invalid = $codec::Deserialize('{"HeroStart":{"X":22},"RecommendedLoadout":{"NeedleLevel":-1,"ToolDamageLevel":50}}')
if ($null -ne $invalid.HeroStart -or $invalid.RecommendedLoadout.NeedleLevel -ne 0 -or $invalid.RecommendedLoadout.ToolDamageLevel -ne 4) { throw 'Invalid input fallback failed' }
'Passed original entry, custom position, both directions, settings isolation, legacy loadouts and level limits'
