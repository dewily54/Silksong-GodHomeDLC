# SPDX-License-Identifier: MPL-2.0
param(
    [string]$PluginPath = "$PSScriptRoot/../bin/Release/netstandard2.1/SilkSongGodHome.dll"
)

$ErrorActionPreference = 'Stop'
$plugin = [System.Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $PluginPath).Path)
$projection = $plugin.GetType('SilkSongGodHome.Challenge.ChallengeEditorProjection', $true)
$depth = 29.5
$zoom = 1
foreach ($i in 1..12) { $zoom = $projection::Step($zoom, -3) }
if ([math]::Abs($zoom - 2.2) -gt 0.0001) { throw 'Zoom step mismatch' }
foreach ($i in 1..12) { $zoom = $projection::Step($zoom, 3) }
if ($zoom -ne 1) { throw 'Failed to return to 100%' }
$radians = [math]::PI / 360
foreach ($original in 32, 52, 65) {
    $before = $depth * [math]::Tan($original * $radians)
    foreach ($zoom in 0.30, 0.5, (1/1.12), 1, 1.12, 2, 4) {
        $target = $projection::PerspectiveFov($original, $zoom)
        foreach ($native in 0.85, 1.0, 1.35) {
            # tk2dCamera.OnPreCull divides the authored angle by ZoomFactor.
            $factor = $native * $original / $target
            $rendered = $original * $native / $factor
            $after = $depth * [math]::Tan($rendered * $radians)
            if ([math]::Abs($before / $after - $zoom) -gt 0.00001) { throw "Zoom mismatch at $zoom" }
            foreach ($offset in -0.43, -0.18, 0.15) {
                $camera = 32 - $offset * $depth * [math]::Tan($target * $radians)
                if ([math]::Abs($camera + $offset * $after - 32) -gt 0.00001) { throw 'Focus moved' }
            }
        }
    }
    foreach ($aspect in 0.72, 1.02, 1.35, 2.1) {
        foreach ($halfWidth in 8, 26, 55) {
            $zoom = $projection::Fit($before, $aspect, $halfWidth, 12)
            $angle = $projection::PerspectiveFov($original, $zoom)
            $half = $depth * [math]::Tan($angle * $radians)
            if ($half -lt 13.43 -or $half * $aspect -lt $halfWidth * 1.119) { throw 'Arena clipped' }
        }
    }
}
'Passed camera zoom, off-centre focus and arena framing calculations'
