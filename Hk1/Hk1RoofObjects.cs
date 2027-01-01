// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Linq;
using HutongGames.PlayMaker.Actions;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using UnityEngine;

namespace SilkSongGodHome.Hk1
{
    /// <summary>
    /// Bridges HK1's GG_Atrium_Roof upper-bench shortcut lever (gg_roof_lever -> GG Fall Platform)
    /// to Silksong's needle IHitResponder and VinePlatform.CutDown(), persisting the opened state
    /// inside GodhomeSlotProgress.RoofShortcutOpened.
    /// </summary>
    public sealed class Hk1RoofPlatform : MonoBehaviour
    {
        private PlayMakerFSM _lever;
        private bool _opened;

        public static void Prepare(GameObject[] roots)
        {
            if (roots == null || roots.Length == 0) return;

            GameObject button = roots.FirstOrDefault(r => r != null && r.name == "gg_roof_lever");
            if (button == null)
            {
                foreach (var r in roots)
                {
                    if (r == null) continue;
                    var tf = r.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t != null && t.name == "gg_roof_lever");
                    if (tf != null) { button = tf.gameObject; break; }
                }
            }
            if (button == null) return;

            PlayMakerFSM control = button.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f != null && f.FsmName == "Switch Control");
            PlayMakerFSM cut = button.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f != null && f.FsmName == "Cut Vine Plat");
            GameObject platform = cut?.FsmVariables?.FindFsmGameObject("Vine Plat Cut")?.Value;
            if (platform == null)
            {
                platform = roots.FirstOrDefault(r => r != null && r.name == "GG Fall Platform");
            }
            if (control == null || platform == null) return;

            if (platform.GetComponent<Hk1RoofPlatform>() == null)
            {
                platform.AddComponent<Hk1RoofPlatform>()._lever = control;
            }

            // HK1's Idle state listens for old damages_enemy ReceivedDamage; Silksong needle hits use IHitResponder!
            var idle = control.Fsm?.GetState("Idle");
            if (idle?.Actions != null)
            {
                foreach (var action in idle.Actions.OfType<ReceivedDamage>())
                {
                    action.Enabled = false;
                }
            }

            var responder = control.gameObject.GetComponent<Hk1RoofLever>() ?? control.gameObject.AddComponent<Hk1RoofLever>();
            responder.Control = control;
            GodhomePlugin.Log.LogInfo("[Godhome HK1] Wired GG_Atrium_Roof shortcut lever (gg_roof_lever -> GG Fall Platform).");
        }

        private IEnumerator Start()
        {
            yield return null;
            if (_lever == null) yield break;

            var activated = _lever.FsmVariables?.FindFsmBool("Activated");
            bool savedOpen = GodhomeManager.Instance?.CurrentProgress?.RoofShortcutOpened == true;
            if (!_opened && (savedOpen || (activated != null && activated.Value)))
            {
                RestoreLanded();
                _opened = true;
                SaveShortcutOpened();
                if (activated != null) activated.Value = true;
                try { _lever.SetState("Activated"); } catch { }
            }
        }

        // Invoked by HK1's Cut Vine Plat FSM via SendMessage("Cut")
        public void Cut()
        {
            if (_opened) return;
            _opened = true;

            var vine = GetComponent<VinePlatform>();
            if (vine != null)
            {
                try { vine.CutDown(); }
                catch { RestoreLanded(); }
            }
            else
            {
                RestoreLanded();
            }

            SaveShortcutOpened();
            GodhomePlugin.Log.LogInfo("[Godhome HK1] Activated GG_Atrium_Roof bench shortcut platform and saved state!");
        }

        private static void SaveShortcutOpened()
        {
            var mgr = GodhomeManager.Instance;
            if (mgr?.CurrentProgress != null && !mgr.CurrentProgress.RoofShortcutOpened)
            {
                mgr.CurrentProgress.RoofShortcutOpened = true;
                GodhomeStorage.Save(mgr.CurrentProgress);
            }
        }

        private void RestoreLanded()
        {
            if (transform.Find("Activated Plat") == null) return;
            SetChild("Plat Sprite", false);
            SetChild("Activated Plat", true);
            var col = GetComponent<Collider2D>();
            if (col != null) col.enabled = false;
            SetChild("Landing Box", false);
        }

        private void SetChild(string childName, bool active)
        {
            Transform child = transform.Find(childName);
            if (child != null) child.gameObject.SetActive(active);
        }
    }

    /// <summary>
    /// Accepts Hornet's needle hits on GG_Atrium_Roof's gg_roof_lever and advances HK1's Switch Control FSM.
    /// </summary>
    public sealed class Hk1RoofLever : MonoBehaviour, IHitResponder
    {
        public PlayMakerFSM Control;

        public IHitResponder.HitResponse Hit(HitInstance hit)
        {
            if (Control == null || !hit.IsFirstHit || !hit.IsNailDamage)
                return IHitResponder.Response.None;

            if (Control.ActiveStateName != "Idle")
                return IHitResponder.Response.None;

            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsInGodhomeFight)
                return IHitResponder.Response.None;

            try { Control.SetState("Player Data?"); } catch { }
            return IHitResponder.Response.GenericHit;
        }
    }

    /// <summary>
    /// Bridges GG_Atrium_Roof's secret hot-spring breakable wall (Breakable Wall_Silhouette) to Hornet's needle.
    /// </summary>
    public sealed class Hk1RoofSpringWall : MonoBehaviour, IHitResponder
    {
        private PlayMakerFSM _control;

        public static void Prepare(GameObject[] roots)
        {
            if (roots == null || roots.Length == 0) return;
            GameObject wall = roots.FirstOrDefault(r => r != null && r.name == "Breakable Wall_Silhouette");
            if (wall == null) return;
            PlayMakerFSM fsm = wall.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f != null && f.FsmName == "breakable_wall_v2");
            if (fsm == null || fsm.Fsm?.GetState("Hit") == null) return;

            if (wall.GetComponent<Hk1RoofSpringWall>() == null)
            {
                wall.AddComponent<Hk1RoofSpringWall>()._control = fsm;
            }
        }

        public bool HitOncePerAttack => true;

        public IHitResponder.HitResponse Hit(HitInstance hit)
        {
            if (_control == null || !hit.IsFirstHit || !hit.IsNailDamage || !_control.isActiveAndEnabled)
                return IHitResponder.Response.None;

            if (_control.ActiveStateName != "Idle")
                return IHitResponder.Response.None;

            var hero = HeroController.instance;
            if (hero == null || hero.transform.position.x >= transform.position.x)
                return IHitResponder.Response.None;

            try { _control.SetState("Hit"); } catch { }
            return IHitResponder.Response.GenericHit;
        }
    }
}
