# SPDX-License-Identifier: MPL-2.0
param(
    [string]$PluginPath = "$PSScriptRoot/../bin/Release/netstandard2.1/SilkSongGodHome.dll",
    [string]$ChallengePath = "$PSScriptRoot/Fixtures/yonca_ve_cark.json",
    [string]$BundlesRoot,
    [string]$AssetsDll = "$env:USERPROFILE\.nuget\packages\assetstools.net\3.0.6\lib\netstandard2.1\AssetsTools.NET.dll"
)

$ErrorActionPreference = 'Stop'
$plugin = [System.Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $PluginPath).Path)
$codec = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeJsonCodec', $true)
$layout = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeDancerSpec', $true)
$sources = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeEnemySources', $true)
foreach ($id in 'Stick Insect','Stick Insect Charger','Grass Goomba') {
    if (!$sources::NativeBurrow($id) -or $sources::Risk($id) -ne 'ground') { throw "Burrow entry $id" }
}
if ($sources::NativeBurrow('Bone Hunter') -or $sources::Risk('Bone Spitter') -ne 'lava' -or
    $sources::Risk('Song Automaton Ball') -ne 'wall') { throw 'Incorrect entrance or habitat' }
$atlas = $codec::Deserialize((Get-Content "$PSScriptRoot/Fixtures/high_halls_atlas.json" -Raw -Encoding utf8))
if (!$atlas.TotalEnemyCount -or $sources::PlacementIssue($atlas)) { throw 'Invalid High Halls Atlas' }
foreach ($wave in $atlas.Waves) {
    foreach ($spawn in $wave.Spawns) {
        $id = $spawn.JournalId
        if (!$sources::Contains($id) -or $sources::Risk($id)) { throw "Unstable atlas entry $id" }
        if ($layout::NeedsLayout($id) -and $wave.Spawns.Count -ne 1) { throw "Shared boss wave $id" }
    }
}
$room = $codec::Deserialize((Get-Content -LiteralPath $ChallengePath -Raw -Encoding utf8))
$copy = $codec::Deserialize($codec::Serialize($room.Clone()))
if ($copy.Waves.Count -ne 3 -or $copy.TotalEnemyCount -ne 3) { throw 'Expected three encounters' }
if ($layout::Finished($false, 'Dancer Death') -or !$layout::Finished($true, 'Dancer Death') -or
    !$layout::Finished($false, 'Final Kill') -or $layout::Finished($true, 'Dancers Stunned')) { throw 'Invalid phase detection' }
if ($layout::FitCentre(1, 19, 10, 40) -ne 21 -or $layout::FitCentre(40, 16, 10, 40) -ne 30.5 -or
    $layout::FitCentre(20, 19, 10, 22) -ne 16) { throw 'Bad formation bounds' }
$legacy = $codec::Deserialize('{"Waves":[{"Spawns":[{"JournalId":"Clover Dancer","SourceObjectName":"Dancer A"}]}]}')
if ($legacy.Waves[0].Spawns[0].FormationWidth -ne 19) { throw 'Legacy dancer default' }
$boss = $legacy.Waves[0].Spawns[0]
$arena = $layout::Resolve($boss, 5, 55)
if ($arena.Left -ne 5 -or $arena.Right -ne 55) { throw 'Legacy room must use entire arena' }
$boss.ArenaLeft = 11.5
$boss.ArenaRight = 44.5
$saved = $codec::Deserialize($codec::Serialize($legacy.Clone())).Waves[0].Spawns[0]
$arena = $layout::Resolve($saved, 5, 55)
if ($arena.Centre(-100) -ne 22.5 -or $arena.Centre(100) -ne 33.5 -or $arena.Centre(29) -ne 29) {
    throw 'Targets must track Hornet within the saved boundaries'
}
$small = $layout::Resolve($saved, 20, 28)
if ($small.Span -ne 8 -or $small.Centre(1) -ne 24) { throw 'Compact arena fit' }
$boss.FormationWidth = 27
$custom = $codec::Deserialize($codec::Serialize($legacy.Clone())).Waves[0].Spawns[0]
if ($layout::Resolve($custom, 5, 55).Span -ne 27) { throw 'Width above 19 was lost' }
$boss.FullPattern = $true
$custom = $codec::Deserialize($codec::Serialize($legacy.Clone())).Waves[0].Spawns[0]
$full = $layout::Resolve($custom, 5, 55)
if ($full.Span -ne 33 -or $full.Centre(0) -ne 28 -or $full.Centre(55) -ne 28) { throw 'Full width should keep a fixed centre' }
foreach ($id in 'Bone Beast','Blueblood Whale','Bone Hunter Trapper','Splinter Queen','Song Golem','Cloverstag White','Hunter Queen','Clover Dancer') {
    if ($sources::Contains($id) -or !$sources::Unsupported($id)) { throw "Not a standalone template: $id" }
}
foreach ($id in 'Lace','lace','Lost Lace','Song Knight','Roachkeeper Chef','Slab Fly Broodmother','Crawfather','Cogwork Dancers','Clockwork Dancer') {
    if ($sources::Contains($id) -or !$sources::Unsupported($id)) { throw "Boss available in Forge: $id" }
}
foreach ($id in 'Pilgrim 03 Song','Song Pilgrim 03','Roachkeeper Chef Tiny','Slab Fly Large','Song Heavy Sentry') {
    if (!$sources::Contains($id) -or $sources::Unsupported($id)) { throw "Regular enemy blocked: $id" }
}
foreach ($name in 'Alert Range','Wake Range','Unalert Range','Aggro Range','Rewake Range','Wake Range OffWall') {
    if (!$sources::IsAwarenessRange($name)) { throw "Missed detection sensor: $name" }
}
foreach ($name in 'Attack Range','Dodge Range','Slash Range','Throw Range','Wake Effect','Charge Range') {
    if ($sources::IsAwarenessRange($name)) { throw "Unrelated sensor overridden: $name" }
}
if ($sources::DisplayName('Pilgrim 03 Song','Pilgrim03 Song') -cne 'Choir Bellbearer') { throw 'Compact record name' }
$old = $codec::Deserialize('{"Waves":[{"Spawns":[{"JournalId":"Pilgrim 03 Song","DisplayName":"Pilgrim 03 Song","IsVoid":true},{"JournalId":"Pilgrim 03 Song","DisplayName":"Custom"},{"JournalId":"Lace","DonorScene":"Dock_03"}]}]}')
$roundTrip = $codec::Deserialize($codec::Serialize($old))
$names = $roundTrip.Waves[0].Spawns
if ($names[0].DisplayName -cne 'Choir Bellbearer' -or $names[0].JournalId -cne 'Pilgrim 03 Song' -or
    !$names[0].IsVoid -or $names[1].DisplayName -cne 'Custom' -or $names[2].JournalId -cne 'Lace' -or
    $sources::PlacementIssue($roundTrip) -notlike 'W1*currently unsupported') { throw 'Legacy name or boss validation regression' }
$blocked = $copy.Clone()
$blocked.Waves[0].Spawns[0].JournalId = 'Bone Hunter'
if ($sources::PlacementIssue($blocked) -notlike 'W2*currently unsupported' -or $sources::PlacementIssue($copy) -notlike 'W1*currently unsupported') {
    throw 'Blocked encounters must be caught before changing scenes'
}
if ($sources::Risk('Coral Goombas') -ne 'wall' -or $sources::Risk('Pond Skater') -ne 'water' -or
    $sources::Risk('Mitefly') -ne 'path' -or $sources::Risk('Bone Hunter') -or !$sources::Contains('Mitefly')) {
    throw 'Risk classification must warn without disabling placement'
}
foreach ($hero in 0..40) {
    foreach ($target in -1,0,20,40,45) {
        $x = $layout::SafeStagX($target, $hero, 0, 40)
        if ($x -lt 1.5 -or $x -gt 38.5 -or [Math]::Abs($hero - $x) -lt 5) { throw 'Unsafe teleport' }
    }
}
if ([Math]::Abs($layout::SafeStagX(14, 14, 10, 18) - 14) -lt 3) { throw 'Unsafe narrow teleport' }
$order = $copy.Clone()
$order.MoveWave(0, 2)
if ($order.Waves[2].Spawns[0].JournalId -ne 'Clover Dancer') { throw 'Move right' }
$order.MoveWave(2, 0)
if ($order.InsertAfter(0) -ne 1 -or $order.Waves[1].Spawns.Count -or $order.Waves[2].Spawns[0].JournalId -ne 'Cloverstag White') { throw 'Move left / insert after selection' }
$saved.ArenaRight = -1
if ($layout::Resolve($saved, 5, 55).Left -ne 5) { throw 'Invalid range did not fall back' }
foreach ($i in 0..2) {
    $spawn = $copy.Waves[$i].Spawns[0]
    if (!$layout::NeedsLayout($spawn.JournalId) -or $spawn.FormationWidth -ne @(16,19,19)[$i] -or
        @($sources::Candidates($spawn.JournalId, $null)) -notcontains $spawn.DonorScene) { throw "Invalid encounter $i" }
}
'Passed encounter serialization, legacy placement, terrain bounds and terminal phases'
if (!$BundlesRoot) { return }

Add-Type -Path $AssetsDll
$manager = [AssetsTools.NET.Extra.AssetsManager]::new()
function Read-SceneObject([long]$Id) { ,$manager.GetBaseField($instance,$instance.file.GetAssetInfo($Id)) }
function Read-Component($Object,[string]$Field) {
    foreach ($ref in $Object['m_Component.Array'].Children) {
        $component = Read-SceneObject $ref['component.m_PathID'].AsLong
        if (!$component[$Field].IsDummy) { ,$component }
    }
}
function Get-ChildMap($Object) {
    $map = @{}
    $transform = Read-Component $Object 'm_Father'
    foreach ($ref in $transform['m_Children.Array'].Children) {
        $child = Read-SceneObject $ref['m_PathID'].AsLong
        $childId = $child['m_GameObject.m_PathID'].AsLong
        $map[(Read-SceneObject $childId)['m_Name'].AsString] = $childId
    }
    return $map
}
function Assert-States($Object, $Name, $Required) {
    $fsm = Read-Component $Object fsm | Where-Object { $_['fsm.name'].AsString -eq $Name }
    if (!$fsm) { throw "No $Name on $($Object['m_Name'].AsString)" }
    $states = $fsm['fsm.states.Array'].Children | ForEach-Object { $_['name'].AsString }
    foreach ($key in $Required) {
        if ($states -cnotcontains $key) { throw "Missing $key in $Name on $scene" }
    }
}
foreach ($wave in $copy.Waves) {
    $spawn = $wave.Spawns[0]
    $scene = $spawn.DonorScene
    $bundle = $manager.LoadBundleFile((Join-Path $BundlesRoot "$scene.bundle"), $true)
    $instance = $manager.LoadAssetsFileFromBundle($bundle, 1, $false)
    $target = $null
    foreach ($item in $instance.file.GetAssetsOfType(1)) {
        $obj = Read-SceneObject $item.PathId
        if ($obj['m_Name'].AsString -ceq $spawn.SourceObjectName) { $target = $obj; break }
    }
    if (!$target) { throw "Missing source on $scene" }
    if ($layout::IsPair($spawn.JournalId)) {
        $children = Get-ChildMap $target
        foreach ($key in @('Dancer A', 'Dancer B', 'Centre', 'Dive Patterns') + (1..12 | ForEach-Object { "Pos$_" })) {
            if (!$children.ContainsKey($key)) { throw "Missing $key in $scene" }
        }
        Assert-States $target 'Control' @('Init','Deactivate Positions','Beat Start','Windup 1','Dancers Stunned','Dancer Death','End')
        Assert-States $target 'Beat Control' @('Beat','Pause')
        Assert-States $target 'Control' @('Sequence 1A 1','Dive Pattern','Combo Look')
        if ($spawn.JournalId -eq 'Clover Dancer') {
            $storm = Get-ChildMap (Read-SceneObject $children['Tornado_Spin'])
            Assert-States (Read-SceneObject $storm['Centre Damager']) 'hornet_multi_wounder' @('Hit')
        }
        foreach ($key in 'Dancer A','Dancer B') {
            $actor = Read-SceneObject $children[$key]
            Assert-States $actor 'Control' @('Init','Stun Stagger','Death Stagger')
            if ($spawn.JournalId -eq 'Clover Dancer') {
                Assert-States $actor 'Control' @('Death Stagger','Green Prince Death')
                $box = Read-Component $actor 'm_Size' | Select-Object -First 1
                $foot = $box['m_Size.y'].AsFloat / 2 - $box['m_Offset.y'].AsFloat
                if ($foot -lt 3 -or $foot -gt 3.2) { throw "Unexpected dancer foot offset $foot" }
            }
            $control = Read-Component $actor fsm | Where-Object { $_['fsm.name'].AsString -eq 'Control' }
            $partner = $control['fsm.variables.gameObjectVariables.Array'].Children | Where-Object { $_['name'].AsString -eq 'Partner' }
            $other = if ($key -eq 'Dancer A') { 'Dancer B' } else { 'Dancer A' }
            if ($partner['value.m_PathID'].AsLong -ne $children[$other]) { throw "Missing partner on $scene" }
        }
    } else {
        $parent = Read-SceneObject (Read-Component $target 'm_Father')['m_Father.m_PathID'].AsLong
        $children = Get-ChildMap (Read-SceneObject $parent['m_GameObject.m_PathID'].AsLong)
        if (!$children['Below Range'] -or !$children['Tele Points']) { throw 'Missing stag arena dependencies' }
        if ((Get-ChildMap (Read-SceneObject $children['Tele Points'])).Count -lt 5) { throw 'Teleport targets missing' }
        Assert-States $target 'Control' @('Init','Roar End','Get Tele Point')
        Assert-States $target 'Cast Control' @('Init','Idle')
    }
    "Verified $scene encounter structure"
}
$bundle = $manager.LoadBundleFile((Join-Path $BundlesRoot 'Memory_Ant_Queen.bundle'), $true)
$instance = $manager.LoadAssetsFileFromBundle($bundle, 1, $false)
$queen = $null
foreach ($item in $instance.file.GetAssetsOfType(1)) {
    $obj = Read-SceneObject $item.PathId
    if ($obj['m_Name'].AsString -ceq 'Hunter Queen Boss') { $queen = $obj; break }
}
Assert-States $queen Control @('Init','BG Dance','Entry Fall','Entry Land','Start Idle','Jump Back','Dash Grind','Spin Aim')
$parent = Read-SceneObject (Read-Component $queen 'm_Father')['m_Father.m_PathID'].AsLong
$children = Get-ChildMap (Read-SceneObject $parent['m_GameObject.m_PathID'].AsLong)
foreach ($name in 'Wall Range L','Wall Range R','Wallslide Range','Arena Centre','Grind Spikes L','Grind Spikes R') {
    if (!$children.ContainsKey($name)) { throw "Missing Queen marker $name" }
}
$spin = (Get-ChildMap $queen)['SpinSlash 1']
Assert-States (Read-SceneObject $spin) FSM @('Hit','Parried Recover','Bell Bind Hit')
'Verified Karmelita entrance, markers and multi-hit attack'
$journal = Get-ChildItem (Split-Path $BundlesRoot) -Recurse -Filter journalrecords.bundle | Select-Object -First 1
if ($journal) {
    $bundle = $manager.LoadBundleFile($journal.FullName, $true)
    $instance = $manager.LoadAssetsFileFromBundle($bundle, 0, $false)
    $clockwork = $false
    foreach ($item in $instance.file.GetAssetsOfType(114)) {
        if ((Read-SceneObject $item.PathId)['m_Name'].AsString -ceq 'Clockwork Dancer') { $clockwork = $true; break }
    }
    if (!$clockwork) { throw 'Clockwork Dancer portrait source missing' }
    'Verified Clockwork Dancer journal record'
}
foreach ($fixture in @(
    @('Ant_04_mid', 'Bone Hunter', 'Init', 'Ambush Ready', 'Activate'),
    @('Ant_04_mid', 'Bone Hunter Child', 'Init', 'Ambush Ready', 'Activate'),
    @('Dust_12', 'Dustroach', 'Attack Air', 'Grab Start', 'Grab Cancel'),
    @('Bone_East_04c', 'Slab Fly Large Cage', 'Stomp', 'Stomp Land', 'Catch Start'),
    @('Hang_17b', 'Song Knight', 'Init', 'Become Active', 'Battle Start'),
    @('Bone_East_12', 'Lace Boss1', 'Init', 'Capture Hero', 'Start Battle'),
    @('Memory_Ant_Queen', 'Hunter_Queen_ground_spear_grind (1)', 'Idle', 'Antic', 'Activate')
)) {
    $scene = $fixture[0]
    $bundle = $manager.LoadBundleFile((Join-Path $BundlesRoot "$scene.bundle"), $true)
    $instance = $manager.LoadAssetsFileFromBundle($bundle, 1, $false)
    $target = $null
    foreach ($item in $instance.file.GetAssetsOfType(1)) {
        $obj = Read-SceneObject $item.PathId
        if ($obj['m_Name'].AsString -ceq $fixture[1]) { $target = $obj; break }
    }
    if (!$target) { throw "Missing $($fixture[1])" }
    Assert-States $target 'Control' $fixture[2..4]
    "Verified $($fixture[1]) control states"
}
$manager.UnloadAll()

$catalog = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeArenaCatalog', $true)
foreach ($arena in $catalog::AllArenas) {
    $entrances = $encounters = 0
    foreach ($scene in (@($arena.SceneName, $arena.BattleSceneName) | Select-Object -Unique)) {
        $bundle = $manager.LoadBundleFile((Join-Path $BundlesRoot "$scene.bundle"), $true)
        $instance = $manager.LoadAssetsFileFromBundle($bundle, 1, $false)
        foreach ($item in $instance.file.GetAssetsOfType(1)) {
            $obj = Read-SceneObject $item.PathId
            $name = $obj['m_Name'].AsString
            if ($scene -ceq $arena.SceneName -and $name -ceq $arena.EntryGate -and (Read-Component $obj targetScene)) {
                $entrances++
            }
            if ($scene -cne $arena.BattleSceneName -or $name -cne $arena.BattleObjectName) { continue }
            $battle = Read-Component $obj waves
            if (!$battle) { continue }
            $encounters++
            $count = $battle['waves.Array'].Children.Count
            $gates = Read-SceneObject $battle['gates.m_PathID'].AsLong
            $children = Get-ChildMap $gates
            if (!$children.Count -or $count -lt 2) { throw "Missing gates or waves in $scene" }
            if ($scene -eq 'Dust_Chef') {
                $gate = Read-SceneObject $children['grey_lever_gate crowcourt01']
                if (!(Read-Component $gate closeAnim)) { throw 'Kitchen gate is not a Gate' }
            }
            $json = Get-Content "$PSScriptRoot/../Challenges/Hard/hard_$($arena.Id).json" -Raw -Encoding utf8
            if ($codec::Deserialize($json).Waves.Count -ne $count) { throw "Native wave count mismatch $scene" }
        }
        $manager.UnloadAll()
    }
    if ($entrances -ne 1 -or $encounters -ne 1) { throw "Ambiguous entry or battle in $($arena.Id)" }
    "Verified $($arena.Id) entrance, gate group and $count native waves"
}
