// SPDX-License-Identifier: MPL-2.0
using UnityEngine;
using SilkSongGodHome.Data;
using Theme = SilkSongGodHome.Challenge.ChallengeSilksongTheme;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private bool _typing, _showGuide, _guideShown;
        private int _guidePage;
        private float? _swipe;
        private GUIStyle _guideBody, _caption, _heading;
        private GodhomeLanguage _guideFontLanguage;
        internal static string GuideText(string en, string tr, string zh) => GodhomeLocale.Current switch
        {
            GodhomeLanguage.Turkish => tr,
            GodhomeLanguage.SimplifiedChinese => zh,
            _ => en
        };

        internal static bool BlocksShortcuts => ChallengeBrowserUI.EditingRoomInfo ||
            (WantsEditorCursor && (Instance._typing || Instance._showGuide || Instance._pendingPair != null));

        private static readonly (string en, string tr, string body, string bodyTr)[] Guide =
        {
            ("01    Room & camera", "01    Oda ve kamera",
             "Enter the room name and author at the top. Press Enter or click outside to resume shortcuts. Right-drag to pan. Use Ctrl + wheel to zoom.",
             "Üste oda adını ve yapımcıyı yaz. Kısayollara dönmek için Enter’a bas veya kutunun dışına tıkla. Sağ tuşla sürükleyerek kamerayı taşı. Ctrl + fare tekerleğiyle yakınlaştır veya uzaklaştır."),
            ("02    Place enemies", "02    Yaratık yerleştirme",
             "Search All Journal by name. Click an entry to load it or drag it onto the arena to import and place it. Ready lists loaded enemies. Entries without a source cannot be imported.",
             "Tümü sekmesinde adla ara. Yüklemek için isme tıkla veya doğrudan arenaya sürükle. Hazır sekmesi yüklenenleri gösterir. Kaynağı bulunmayan kayıtlar içe aktarılamaz."),
            ("03    Move, edit & delete", "03    Taşıma, düzenleme ve silme",
             "Left-drag a white frame to move it. Click to edit or replace. Right-click for Edit or Delete. In Edit, drag or use movement keys, hold Dash for speed or adjust X and Y with Step. Enter applies and Esc cancels.",
             "Beyaz çerçeveyi sol tuşla sürükle. Düzenlemek veya değiştirmek için tıkla. Sağ tıkla Düzenle veya Sil seç. Düzenlerken sürükle, yön tuşlarını kullan, hızlanmak için Dash tut veya Adım ile X ve Y’yi ayarla. Enter uygular, Esc iptal eder."),
            ("04    Waves & reserves", "04    Dalgalar ve takviyeler",
             "Drag tabs to reorder waves. + Wave inserts after the selection. − Wave removes it. Right-click Test Play to begin at the selected wave. Reserves enter when half the opening group falls.",
             "Sekmeleri sürükleyerek sırala. + Dalga seçili dalgadan sonra ekler, − Dalga seçili dalgayı siler. Seçili dalgadan başlamak için Test Play’e sağ tıkla. İlk grubun en az yarısı yenilince takviye gelir."),
            ("05    Spawn settings", "05    Doğma ayarları",
             "The right panel sets defaults for new enemies. Choose facing, BG Emerge or Drop In, health, Void and At start or Reserve. Delay starts when that group enters. Entry duration defaults to 1×.",
             "Sağ panel yeni yaratıkların yönünü, giriş biçimini, canını, Hiçlik durumunu ve başlangıç ya da takviye grubunu belirler. Gecikme grup girişinden başlar. Varsayılan giriş süresi 1×."),
            ("06    Enemy behavior", "06    Düşman davranışı",
             "Enemies detect Hornet as they enter. Their attacks still have a limited reach. Yellow marks unsupported bosses. Red marks enemies that need special terrain or a fixed route.",
             "Düşmanlar arenaya girerken Hornet’i fark eder. Saldırı menzilleri değişmez. Sarı işaretli bosslar desteklenmez. Kırmızı işaretli düşmanlar özel zemin veya belirli bir rota gerektirebilir."),
            ("07    Hornet & recommended levels", "07    Hornet ve önerilen seviyeler",
             "On W1 drag Hornet or open Hornet to choose the arena entrance, a custom start and facing. Optional Needle, tool damage and capacity levels leave equipped tools, Crest and masks unchanged.",
             "W1’de Hornet’i sürükle veya Hornet düğmesiyle arena girişini, özel başlangıcı ve yönü ayarla. İsteğe bağlı iğne, alet hasarı ve kapasite önerileri kuşanılan aletleri, Crest’i ve maskeleri değiştirmez."),
            ("08    History, testing & files", "08    Geçmiş, test ve dosyalar",
             "Ctrl+Z undoes up to 64 edits. Ctrl+Y or Ctrl+Shift+Z redoes. Save JSON writes the room. Export saves a copy. Test Play saves first and keeps hit reactions without losing health. Stop Test returns to the editor. Save before Exit. Reopen this guide with Help.",
             "Ctrl+Z son 64 işlemi geri alır. Ctrl+Y veya Ctrl+Shift+Z yineler. Save JSON odayı kaydeder. Dışa aktar ile bir kopya oluştur. Test Play önce kaydeder ve darbeleri can kaybetmeden denemeni sağlar. Stop Test ile editöre dön. Çıkmadan önce kaydet. Yardım ile bu rehberi yeniden aç.")
        };

        private static readonly (string title, string body)[] GuideZh =
        {
            ("01    房间与镜头", "在顶部输入房间名称和作者。按回车或点击输入框外部即可恢复快捷键。按住鼠标右键拖动镜头。按住 Ctrl 并滚动鼠标滚轮缩放。"),
            ("02    放置敌人", "在“全部”中按名称搜索。点击条目加载敌人，或直接拖入场地。“就绪”显示已加载的敌人。没有可用来源的条目无法导入。"),
            ("03    移动、编辑与删除", "左键拖动白框，点击编辑或替换。右键打开编辑和删除菜单。在编辑界面拖动或按方向键移动，按住冲刺键加速。用“步长”调整移动距离，回车应用，Esc 取消。"),
            ("04    波次与增援", "拖动波次标签调整顺序。+ 波 在当前波次之后插入，− 波 删除当前波次。右键点击 Test Play 可从选中的波次开始。首批敌人被击败至少一半后增援入场。"),
            ("05    生成设置", "右侧面板设置新敌人的朝向、入场方式、生命值、虚空状态以及首批或增援分组。延迟从该组入场时开始计算。默认入场时长为 1×。"),
            ("06    敌人行为", "敌人入场时会发现大黄蜂，攻击距离保持不变。黄色表示暂不支持的首领，红色表示可能需要特殊地形或固定路线的敌人。"),
            ("07    起点与推荐等级", "在 W1 拖动大黄蜂，或点击 Hornet 选择入口、自定义起点和朝向。可推荐针、工具伤害和容量等级，不会更改装备、纹章和面具。"),
            ("08    历史、测试与文件", "Ctrl+Z 可撤销最多 64 步。Ctrl+Y 或 Ctrl+Shift+Z 重做。Save JSON 保存，“导出”保存副本。Test Play 会先保存，受击时有反应但不扣血。Stop Test 返回编辑器。退出前请保存，点击帮助可重新打开指南。")
        };

        private void DrawGuide()
        {
            if (_guideFontLanguage != GodhomeLocale.Current)
            {
                _guideFontLanguage = GodhomeLocale.Current;
                _guideBody = _caption = _heading = null;
            }
            _guideBody ??= new GUIStyle(Theme.Label) { fontSize = 17, wordWrap = true, alignment = TextAnchor.MiddleCenter };
            _heading ??= new GUIStyle(Theme.SectionTitle) { fontSize = 22 };
            _caption ??= new GUIStyle(Theme.LabelBold) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            var saved = GUI.matrix;
            float scale = Mathf.Min(1.25f, (Screen.width - 24f) / 744, (Screen.height - 24f) / 466);
            Vector2 origin = new Vector2((Screen.width - 744 * scale) / 2, (Screen.height - 466 * scale) / 2);
            GUIUtility.ScaleAroundPivot(Vector2.one * scale, origin);
            GUI.BeginGroup(new Rect(origin.x, origin.y, 744, 466));
            var tint = GUI.color;
            GUI.color = new Color(1, 1, 1, 0.92f);
            GUI.Box(new Rect(0, 0, 744, 466), "", Theme.Panel);
            GUI.color = tint;
            GUI.DrawTexture(new Rect(18, 0, 708, 2), Theme.TaperedGoldRuleTex);
            var e = Event.current;
            int step = 0;
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.LeftArrow || e.keyCode == KeyCode.RightArrow))
            {
                step = e.keyCode == KeyCode.RightArrow ? 1 : -1;
                e.Use();
            }
            if (e.type == EventType.MouseDown && e.button == 0 && new Rect(0, 62, 744, 320).Contains(e.mousePosition))
                _swipe = e.mousePosition.x;
            if (e.rawType == EventType.MouseUp && _swipe.HasValue)
            {
                float dx = e.mousePosition.x - _swipe.Value;
                if (Mathf.Abs(dx) > 44) step = dx < 0 ? 1 : -1;
                _swipe = null;
            }
            var item = Guide[_guidePage];
            var zh = GuideZh[_guidePage];
            GUI.Label(new Rect(32, 16, 634, 36), GuideText(item.en, item.tr, zh.title), _heading);
            bool close = EditButton(675, 18, 42, "×", true);
            GUI.Box(new Rect(28, 66, 688, 196), "", Theme.Card);
            GUI.BeginGroup(new Rect(28, 66, 688, 196));
            DrawLesson(_guidePage);
            GUI.EndGroup();
            GUI.Label(new Rect(49, 271, 646, 116), GuideText(item.body, item.bodyTr, zh.body), _guideBody);
            GUI.DrawTexture(new Rect(30, 390, 684, 1), Theme.TaperedRuleTex);
            bool enabled = GUI.enabled;
            GUI.enabled = _guidePage > 0;
            if (EditButton(30, 412, 142, GuideText("‹   Previous", "‹   Önceki", "‹   上一页"))) step = -1;
            GUI.enabled = enabled;
            bool last = _guidePage == Guide.Length - 1;
            if (EditButton(572, 412, 142, last ? GuideText("Done", "Bitir", "完成") : GuideText("Next   ›", "Sonraki   ›", "下一页   ›"), true))
            {
                if (last) close = true;
                else step = 1;
            }
            for (int i = 0; i < Guide.Length; i++)
            {
                var r = new Rect(244 + 32 * i, 412, 29, 30);
                if (GUI.Button(r, (i + 1).ToString(), i == _guidePage ? Theme.PillActive : Theme.Pill)) _guidePage = i;
            }
            _guidePage = Mathf.Clamp(_guidePage + step, 0, Guide.Length - 1);
            GUI.EndGroup();
            GUI.matrix = saved;
            if (close)
            {
                _showGuide = false;
                _swipe = null;
                GUIUtility.keyboardControl = 0;
                GUIUtility.ExitGUI();
            }
        }

        private void DrawLesson(int page)
        {
            void Bar(float x, float y, float w, float h, Color c)
            {
                var old = GUI.color;
                GUI.color = c;
                GUI.DrawTexture(new Rect(x, y, w, h), Theme.SolidWhiteTex);
                GUI.color = old;
            }
            void Tag(float x, float y, float width, string label, bool gold = false)
            {
                var r = new Rect(x,y,width,34);
                GUI.Box(r, "", gold ? Theme.PillActive : Theme.Pill);
                GUI.Label(r, label, _caption);
            }
            void Icon(float x, float y, string id, float size = 62)
            {
                var icon = ChallengeEnemyVault.Instance?.FindJournalEntry(id)?.IconSprite;
                var rect = new Rect(x, y, size, size);
                Theme.DrawPortraitBox(rect, icon);
                if (icon == null) GUI.Label(rect, "◆", _caption);
            }
            var gold = Theme.PaleGold;
            void Arrow(float x, float y, float width, int dir = 1)
            {
                Bar(x,y,width,2,gold);
                for (int i = 0; i < 11; i++)
                {
                    float px = dir > 0 ? x + width - i : x + i;
                    Bar(px,y-i,2,2,gold);
                    Bar(px,y+i,2,2,gold);
                }
            }
            const string bug = "Song Pilgrim 03", wing = "Bone Hunter Fly";
            switch (page)
            {
                case 0:
                    Tag(48,22,345,GuideText("Room name  |", "Oda adı  |", "房间名称  |"),true);
                    Tag(405,22,235,GuideText("Author","Yapımcı","作者"));
                    Arrow(104,119,160,-1);
                    Arrow(424,119,160);
                    Tag(272,102,144,GuideText("Right drag","Sağ sürükle","右键拖动"),true);
                    break;
                case 1:
                    Tag(446,20,212,GuideText("All Journal", "Tümü", "全部"),true);
                    Icon(456,69,bug,48);
                    Icon(525,69,wing,48);
                    Icon(594,69,"Song Handmaiden",48);
                    Arrow(224,94,205,-1);
                    Icon(135,63,bug);
                    DrawSelectionFrame(new Rect(130,58,72,72));
                    Bar(48,148,337,2,gold);
                    Tag(479,135,150,GuideText("Ready", "Hazır", "就绪"));
                    break;
                case 2:
                    Icon(60,65,bug);
                    Arrow(148,96,124);
                    Icon(298,65,bug);
                    DrawSelectionFrame(new Rect(292,59,74,74));
                    Tag(428,28,198,GuideText("Edit", "Düzenle", "编辑"),true);
                    Tag(428,80,198,GuideText("Replace", "Değiştir", "替换"));
                    Tag(428,132,198,GuideText("Delete", "Sil", "删除"));
                    break;
                case 3:
                    Tag(44,22,125,"W1   (4)",true);
                    Tag(178,22,116,"W2");
                    Tag(428,22,198,GuideText("Reserve", "Takviye", "增援"));
                    for (int i=0;i<4;i++)
                    {
                        Icon(44+i*68,90,bug,54);
                        if (i < 2) GUI.Label(new Rect(44+i*68,90,54,54),"×",Theme.Title);
                    }
                    Arrow(330,117,100);
                    Icon(465,89,wing,56);
                    Icon(542,89,wing,56);
                    break;
                case 4:
                    Icon(86,51,"Song Heavy Sentry",96);
                    Tag(239,25,174,GuideText("Drop In", "Tepeden", "从上落下"),true);
                    Tag(425,25,174,GuideText("Face left", "Sola bak", "面向左"));
                    Tag(239,81,174,"HP  1.5×");
                    Tag(425,81,174,GuideText("Delay  0.5 s", "Gecikme  0,5 sn", "延迟 0.5 秒"));
                    Tag(239,137,174,GuideText("Void", "Hiçlik", "虚空"),true);
                    Tag(425,137,174,GuideText("At start", "Başta", "开场"));
                    break;
                case 5:
                    Icon(70,18,"Lace",56);
                    Bar(146,29,5,34,BossYellow);
                    Tag(157,29,440,UnsupportedBossText,true);
                    Icon(70,108,"Stick Insect",56);
                    Bar(146,119,5,34,RiskRed);
                    Tag(157,119,440,WarningText("Stick Insect"));
                    break;
                case 6:
                    Tag(68,34,184,"W1    /    Hornet",true);
                    Arrow(81,107,158);
                    Tag(68,137,184,GuideText("Face right", "Sağa bak", "面向右"));
                    for (int j=0;j<3;j++)
                    {
                        Tag(330,22+j*56,152,j==0?GuideText("Needle", "İğne", "针"):j==1?GuideText("Tool damage", "Alet hasarı", "工具伤害"):GuideText("Capacity", "Kapasite", "容量"));
                        for (int i=0;i<4;i++) Bar(506+i*31,32+j*56,24,12,i<4-j?gold:Color.gray);
                    }
                    break;
                case 7:
                    Tag(63,26,153,"Ctrl + Z");
                    Tag(266,26,153,"Ctrl + Y");
                    Tag(469,26,153,GuideText("Export", "Dışa aktar", "导出"));
                    Tag(34,115,151,"Save JSON",true);
                    Arrow(195,131,61);
                    Tag(268,115,151,"Test Play",true);
                    Arrow(430,131,61);
                    Tag(503,115,151,"Stop Test");
                    break;
            }
        }
    }
}
