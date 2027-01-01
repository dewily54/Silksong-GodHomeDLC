// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using SilkSongGodHome.Data;
using SilkSongGodHome.Util;
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    public class ChallengeBrowserUI : MonoBehaviour
    {
        public static ChallengeBrowserUI Instance { get; private set; }
        public bool IsOpen { get; private set; }
        internal static bool EditingRoomInfo => Instance != null && Instance.IsOpen && Instance._createMode;

        private List<CustomChallengeRoomData> _savedList = new List<CustomChallengeRoomData>();
        private int _selectedIdx;
        private bool _createMode;
        private BossDifficulty _selectedDifficulty = BossDifficulty.Attuned;
        private bool _useRecommendedLoadout = true;
        private string _statusMsg = "";
        private float _statusExpire;

        // Create New state
        private string _newName = "My Challenge";
        private string _newAuthor = "Player";
        private int _newArenaIdx;
        private Vector2 _listScroll;
        private Vector2 _arenaScroll;

        private void Awake()
        {
            Instance = this;
        }

        public void Open()
        {
            ReloadList();
            IsOpen = true;
            _createMode = false;
            Time.timeScale = 0f;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Time.timeScale = 1f;
        }

        private void ReloadList()
        {
            _savedList = ChallengeRoomStorage.LoadAll();
            _selectedIdx = Mathf.Clamp(_selectedIdx, 0, Mathf.Max(0, _savedList.Count - 1));
        }

        private void SetStatus(string msg, float dur = 3.5f)
        {
            _statusMsg = msg ?? "";
            _statusExpire = Time.unscaledTime + dur;
        }

        private void Update()
        {
            if (!IsOpen) return;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
            }
        }

        private void OnGUI()
        {
            if (!IsOpen) return;
            ChallengeSilksongTheme.EnsureStyles();

            // Authentic Silksong dark scrim + top/bottom vignette (zero per-frame allocations!)
            ChallengeSilksongTheme.DrawBackdropScrim();

            float mw = Mathf.Min(1100f, Screen.width - 40f);
            float mh = Mathf.Min(640f, Screen.height - 40f);
            Rect mr = new Rect((Screen.width - mw) * 0.5f, (Screen.height - mh) * 0.5f, mw, mh);
            GUI.Box(mr, "", ChallengeSilksongTheme.Panel);
            GUI.DrawTexture(new Rect(mr.x + 28f, mr.y, mr.width - 56f, 1.5f), ChallengeSilksongTheme.TaperedGoldRuleTex);
            GUI.DrawTexture(new Rect(mr.x + 28f, mr.yMax - 1.5f, mr.width - 56f, 1.5f), ChallengeSilksongTheme.TaperedRuleTex);

            GUILayout.BeginArea(new Rect(mr.x + 22f, mr.y + 18f, mw - 44f, mh - 32f));

            // Centered Silksong Header + real TopFleur ornament
            Rect titleRect = GUILayoutUtility.GetRect(mw - 44f, 34f, GUILayout.ExpandWidth(true));
            GUI.Label(new Rect(titleRect.x + 1.5f, titleRect.y + 1.5f, titleRect.width, titleRect.height), "CHALLENGE FORGE", ChallengeSilksongTheme.TitleShadow);
            GUI.Label(titleRect, "CHALLENGE FORGE", ChallengeSilksongTheme.Title);
            GUILayout.Label(ChallengeArenaEditor.GuideText("Custom Enemy Wave Arenas  •  Hunter's Journal", "Özel dalga arenaları • Avcı günlüğü", "自定义波次场地 • 猎人日志"), ChallengeSilksongTheme.Subtitle);
            ChallengeSilksongTheme.DrawTopFleurDivider(mw - 44f);
            GUILayout.Space(4f);

            if (!string.IsNullOrEmpty(_statusMsg) && Time.unscaledTime < _statusExpire)
            {
                GUILayout.Label(_statusMsg, ChallengeSilksongTheme.MarkerLabel);
                GUILayout.Space(2f);
            }

            GUILayout.BeginHorizontal();

            // Left column: Saved Challenges
            GUILayout.BeginVertical(GUILayout.Width(Mathf.Min(474f, mw * 0.45f)));
            GUILayout.Label(ChallengeArenaEditor.GuideText("Saved Challenges", "Kayıtlı odalar", "保存的挑战") + $" ({_savedList.Count})", ChallengeSilksongTheme.SectionTitle);
            ChallengeSilksongTheme.DrawTaperedDivider(2f, gold: false);
            GUILayout.Space(4f);

            _listScroll = GUILayout.BeginScrollView(_listScroll, GUILayout.Height(mh - 268f));
            for (int i = 0; i < _savedList.Count; i++)
            {
                var c = _savedList[i];
                bool sel = !_createMode && i == _selectedIdx;
                string badge = c.RecommendedLoadout != null && c.RecommendedLoadout.Enabled ? ChallengeArenaEditor.GuideText("  ✦ Loadout", "  ✦ Öneri", "  ✦ 推荐") : "";
                string title = c.Name.Replace('\n', ' ').Replace('\r', ' ');
                if (title.Length > 25) title = title.Substring(0, 24) + "…";
                var roomStyle = new GUIStyle(sel ? ChallengeSilksongTheme.PillActive : ChallengeSilksongTheme.Pill)
                    { wordWrap = false, clipping = TextClipping.Clip, fontSize = 12 };
                string arena = ChallengeArenaCatalog.GetByIdOrScene(c.ArenaId, c.ArenaSceneName).DisplayName;
                while (title.Length > 4 && roomStyle.CalcSize(new GUIContent($"{title}  •  {arena}")).x > Mathf.Min(474f, mw * 0.45f) - 26f)
                    title = title.Substring(0, title.Length - 2) + "…";
                string hint = c.RecommendedLoadout?.Enabled == true ? ChallengeLoadoutHelper.FormatSummary(c.RecommendedLoadout) : "";
                if (GUILayout.Button(new GUIContent($"{title}  •  {arena}\n{c.Waves.Count}W / {c.TotalEnemyCount}E{badge}", hint),
                        roomStyle, GUILayout.Height(60f)))
                {
                    _createMode = false;
                    _selectedIdx = i;
                }
                GUILayout.Space(9f);
            }
            GUILayout.EndScrollView();

            GUILayout.Space(8f);
            if (GUILayout.Button(GodhomeLocale.T("CHAL_CREATE_NEW"), _createMode ? ChallengeSilksongTheme.PillActive : ChallengeSilksongTheme.Pill, GUILayout.Height(34f)))
            {
                _createMode = true;
            }
            GUILayout.Space(4f);
            if (GUILayout.Button(GodhomeLocale.T("CHAL_IMPORT_JSON"), ChallengeSilksongTheme.Pill, GUILayout.Height(30f)))
            {
                string path = NativeFileDialogs.PickJsonFile(GodhomeLocale.T("CHAL_IMPORT_JSON"), ChallengeRoomStorage.ChallengesDirectory);
                if (!string.IsNullOrEmpty(path))
                {
                    if (ChallengeRoomStorage.TryImportFromFile(path, out var imp, out string msg))
                    {
                        ReloadList();
                        _createMode = false;
                        for (int i = 0; i < _savedList.Count; i++)
                        {
                            if (_savedList[i].Id == imp.Id) { _selectedIdx = i; break; }
                        }
                    }
                    SetStatus(msg, 4f);
                }
            }
            GUILayout.EndVertical();

            GUILayout.Space(22f);

            // Right column: Browse or Create
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            if (_createMode)
            {
                DrawCreatePanel(mh);
            }
            else
            {
                DrawBrowsePanel();
            }
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();

            GUILayout.FlexibleSpace();
            ChallengeSilksongTheme.DrawTaperedDivider(40f, gold: false);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (ChallengeSilksongTheme.DrawFlourishButton("CLOSE [ESC]", false, GUILayout.Width(180f), GUILayout.Height(30f)))
            {
                Close();
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
            if (!string.IsNullOrEmpty(GUI.tooltip))
            {
                var p = Event.current.mousePosition;
                GUI.Box(new Rect(Mathf.Clamp(p.x + 12f, 0, Screen.width - 440f),
                    Mathf.Min(p.y + 18f, Screen.height - 40f), 440f, 40f), GUI.tooltip, ChallengeSilksongTheme.HudPill);
            }
        }

        private void DrawBrowsePanel()
        {
            if (_savedList.Count == 0 || _selectedIdx < 0 || _selectedIdx >= _savedList.Count)
            {
                GUILayout.Label(ChallengeArenaEditor.GuideText("No challenges found. Click '+ Create New Challenge' or 'Import JSON...'.", "Kayıt yok. Yeni bir oda oluştur veya JSON içe aktar.", "暂无挑战，请新建或导入 JSON。"), ChallengeSilksongTheme.Label);
                return;
            }

            var c = _savedList[_selectedIdx];
            var arena = ChallengeArenaCatalog.GetByIdOrScene(c.ArenaId, c.ArenaSceneName);

            GUILayout.BeginVertical(ChallengeSilksongTheme.Card);
            GUILayout.Label(c.Name, ChallengeSilksongTheme.SectionTitle);
            GUILayout.Label($"{c.Author}   •   {arena.DisplayName} ({c.ArenaSceneName})", ChallengeSilksongTheme.LabelBold);
            if (!string.IsNullOrEmpty(c.Description))
            {
                GUILayout.Space(4f);
                GUILayout.Label(c.Description, ChallengeSilksongTheme.Muted);
            }
            ChallengeSilksongTheme.DrawTaperedDivider(4f, gold: false);
            GUILayout.Space(4f);

            GUILayout.Label(string.Format(ChallengeArenaEditor.GuideText("{0} waves • {1} creatures", "{0} dalga • {1} yaratık", "{0} 波 • {1} 个生物"), c.Waves.Count, c.TotalEnemyCount), ChallengeSilksongTheme.LabelBold);
            for (int i = 0; i < Mathf.Min(c.Waves.Count, 8); i++)
            {
                GUILayout.Label(string.Format(ChallengeArenaEditor.GuideText("Wave {0} • {1} creatures", "Dalga {0} • {1} yaratık", "第 {0} 波 • {1} 个生物"), i+1, c.Waves[i]?.Spawns?.Count ?? 0), ChallengeSilksongTheme.Label);
            }
            GUILayout.EndVertical();

            if (c.RecommendedLoadout != null && c.RecommendedLoadout.Enabled)
            {
                GUILayout.Space(6f);
                GUILayout.Label(GodhomeLocale.T("CHAL_LOADOUT_LBL") + " • " + ChallengeLoadoutHelper.FormatSummary(c.RecommendedLoadout), ChallengeSilksongTheme.LabelBold);
                _useRecommendedLoadout = GUILayout.Toggle(_useRecommendedLoadout, ChallengeArenaEditor.GuideText(" Use Creator's Recommended Loadout", " Yapımcının önerdiği seviyeleri kullan", " 使用作者推荐等级"));
            }

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(GodhomeLocale.T("CHAL_DIFF_LBL"), ChallengeSilksongTheme.LabelBold, GUILayout.Width(76f));
            foreach (BossDifficulty d in Enum.GetValues(typeof(BossDifficulty)))
            {
                if (GUILayout.Button(d.ToString(), _selectedDifficulty == d ? ChallengeSilksongTheme.PillActive : ChallengeSilksongTheme.Pill, GUILayout.Height(28f)))
                    _selectedDifficulty = d;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(12f);
            string issue = ChallengeEnemySources.PlacementIssue(c, 0, ChallengeArenaEditor.UnsupportedBossText);
            if (issue != null)
            {
                var warning = new GUIStyle(ChallengeSilksongTheme.LabelBold);
                warning.normal.textColor = ChallengeArenaEditor.BossYellow;
                GUILayout.Label(issue, warning, GUILayout.Height(40f));
            }
            else if (GUILayout.Button(GodhomeLocale.T("CHAL_BEGIN"), ChallengeSilksongTheme.PillActive, GUILayout.Height(40f)))
            {
                bool useRec = c.RecommendedLoadout != null && c.RecommendedLoadout.Enabled && _useRecommendedLoadout;
                ChallengeRoomRunner.Instance?.StartChallenge(c, _selectedDifficulty, useRec, returnToEditorOnFinish: false);
            }
            GUILayout.Space(6f);
            if (GUILayout.Button(GodhomeLocale.T("CHAL_EDIT_ARENA"), ChallengeSilksongTheme.Pill, GUILayout.Height(34f)))
            {
                ChallengeArenaEditor.Instance?.EnterEditor(c);
            }
            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(GodhomeLocale.T("CHAL_EXPORT_JSON"), ChallengeSilksongTheme.Pill, GUILayout.Height(30f)))
            {
                string outPath = NativeFileDialogs.SaveJsonFile(GodhomeLocale.T("CHAL_EXPORT_JSON"), c.Id + ".json", ChallengeRoomStorage.ChallengesDirectory);
                if (!string.IsNullOrEmpty(outPath))
                {
                    ChallengeRoomStorage.TryExportToFile(c, outPath, out string msg);
                    SetStatus(msg, 3.5f);
                }
            }
            if (GUILayout.Button(ChallengeArenaEditor.GuideText("Delete", "Sil", "删除"), ChallengeSilksongTheme.Pill, GUILayout.Width(96f), GUILayout.Height(30f)))
            {
                ChallengeRoomStorage.Delete(c.Id);
                ReloadList();
                SetStatus(ChallengeArenaEditor.GuideText("Deleted", "Silindi", "已删除") + " • " + c.Name, 2.5f);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawCreatePanel(float mh)
        {
            GUILayout.Label(ChallengeArenaEditor.GuideText("Create New Challenge Room", "Yeni oda oluştur", "创建挑战房间"), ChallengeSilksongTheme.SectionTitle);
            ChallengeSilksongTheme.DrawTaperedDivider(2f, gold: false);
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            GUILayout.Label(ChallengeArenaEditor.GuideText("Name", "Ad", "名称"), ChallengeSilksongTheme.LabelBold, GUILayout.Width(62f));
            _newName = GUILayout.TextField(_newName ?? "My Challenge", ChallengeSilksongTheme.TextField, GUILayout.Height(26f));
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(ChallengeArenaEditor.GuideText("Author", "Yazar", "作者"), ChallengeSilksongTheme.LabelBold, GUILayout.Width(62f));
            _newAuthor = GUILayout.TextField(_newAuthor ?? "Player", ChallengeSilksongTheme.TextField, GUILayout.Height(26f));
            GUILayout.EndHorizontal();

            GUILayout.Space(10f);
            GUILayout.Label(ChallengeArenaEditor.GuideText("Choose Arena", "Arena seç", "选择场地"), ChallengeSilksongTheme.LabelBold);
            _arenaScroll = GUILayout.BeginScrollView(_arenaScroll, GUILayout.Height(mh - 340f));
            var arenas = ChallengeArenaCatalog.AllArenas;
            for (int i = 0; i < arenas.Count; i++)
            {
                var a = arenas[i];
                if (GUILayout.Button($"{a.DisplayName}  ({a.SceneName})\n{a.Subtitle}",
                        _newArenaIdx == i ? ChallengeSilksongTheme.PillActive : ChallengeSilksongTheme.Pill, GUILayout.Height(46f)))
                {
                    _newArenaIdx = i;
                }
                GUILayout.Space(3f);
            }
            GUILayout.EndScrollView();

            GUILayout.Space(10f);
            if (GUILayout.Button(GodhomeLocale.T("CHAL_EDIT_ARENA"), ChallengeSilksongTheme.PillActive, GUILayout.Height(40f)))
            {
                var arena = arenas[Mathf.Clamp(_newArenaIdx, 0, arenas.Count - 1)];
                var draft = new CustomChallengeRoomData
                {
                    Name = string.IsNullOrWhiteSpace(_newName) ? "My Challenge" : _newName.Trim(),
                    Author = string.IsNullOrWhiteSpace(_newAuthor) ? "Player" : _newAuthor.Trim(),
                    ArenaId = arena.Id,
                    ArenaSceneName = arena.SceneName
                };
                draft.EnsureDefaults();
                ChallengeRoomStorage.Save(draft);
                ChallengeArenaEditor.Instance?.EnterEditor(draft);
            }
        }
    }
}
