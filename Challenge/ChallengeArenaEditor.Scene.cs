// SPDX-License-Identifier: MPL-2.0
using UnityEngine;
using Theme = SilkSongGodHome.Challenge.ChallengeSilksongTheme;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private enum Gesture { None, Pan, Move, Drop }
        private const int NoTarget = -2, HeroTarget = -1;
        private int _target, _menuTarget = NoTarget, _sceneControl;
        private Gesture _gesture;
        private Vector2 _press, _menuPoint, _oldPosition;
        private Vector3 _viewCenter;
        private bool _moved;
        private ChallengeEnemySpawn _drop;
        private Renderer _dropImage;
        private static float PaletteWidth => Mathf.Clamp(Screen.width * 0.23f, 290f, 360f);
        private static Rect Canvas => new Rect(0, 112f, Screen.width - PaletteWidth - 16f, Screen.height - 112f);

        private static Vector3 World(Camera cam, Vector2 mouse)
        {
            float depth = cam.WorldToScreenPoint(Vector3.zero).z;
            return cam.ScreenToWorldPoint(new Vector3(mouse.x, Screen.height - mouse.y, depth));
        }

        private Camera _lens;
        private CameraController _freeCamera;
        private bool _wasUnbounded;
        private void SetFreeCamera(CameraController controller)
        {
            if (_freeCamera != controller)
            {
                if (_freeCamera != null) _freeCamera.SetAllowExitingSceneBounds(_wasUnbounded);
                _freeCamera = controller;
                _wasUnbounded = controller != null && controller.AllowExitingSceneBounds;
            }
            if (controller != null && !controller.AllowExitingSceneBounds)
                controller.SetAllowExitingSceneBounds(true);
        }

        private void DrawZoom()
        {
            var rect = new Rect(Screen.width - 91, 14, 75, 27);
            if (_pendingPair != null && Screen.height - 382f * LayoutScale < 90f)
                rect.x = LayoutLeft - 85f;
            GUI.Box(rect, $"{Mathf.RoundToInt(_appliedZoom * 100)}%", Theme.HudPill);
        }
        private tk2dCamera _nativeLens;
        private float _zoom = 1, _boundsZoom = 0, _originalSize, _originalFov, _nativeZoom;
        private float _appliedZoom = 1;
        private bool _zoomChanged;
        private static float LayoutScale => Mathf.Min(1f, Screen.width * 0.43f / 490f, (Screen.height - 20) / 382f);
        private static float LayoutLeft => Screen.width - 12 - 490 * LayoutScale;

        private void RestoreEditorLens()
        {
            SetFreeCamera(null);
            if (_lens != null)
            {
                if (_nativeLens != null)
                {
                    _nativeLens.ZoomFactor = _nativeZoom;
                    _nativeLens.UpdateCameraMatrix();
                }
                else if (_lens.orthographic) _lens.orthographicSize = _originalSize;
                else _lens.fieldOfView = _originalFov;
            }
            _nativeLens = null;
            _lens = null;
            _zoom = _appliedZoom = 1;
            _boundsZoom = 0;
            _zoomChanged = false;
        }

        private void UpdateEditorLens()
        {
            var cam = GameCameras.instance?.mainCamera ?? Camera.main;
            if (cam == null) return;
            if (_lens != cam)
            {
                RestoreEditorLens();
                _lens = cam;
                _nativeLens = cam.GetComponent<tk2dCamera>();
                if (_nativeLens != null)
                {
                    _nativeZoom = _nativeLens.ZoomFactor;
                    _nativeLens.UpdateCameraMatrix();
                }
                _originalFov = cam.fieldOfView;
                _originalSize = cam.orthographic ? Mathf.Abs(
                    World(cam, new Vector2(0, cam.pixelHeight)).y - World(cam, Vector2.zero).y) / 2 : cam.orthographicSize;
            }

            SetFreeCamera(GameCameras.instance?.cameraController);
            float zoom = _zoom;
            if (_pendingPair != null)
            {
                float depth = Mathf.Max(0.1f, cam.WorldToScreenPoint(Vector3.zero).z);
                float half = cam.orthographic ? _originalSize : depth * Mathf.Tan(_originalFov * Mathf.Deg2Rad / 2);
                float visibleWidth = Mathf.Max(1f, Mathf.Min(LayoutLeft, cam.pixelRect.xMax) - cam.pixelRect.xMin);
                float aspect = cam.aspect * visibleWidth / Mathf.Max(1f, cam.pixelWidth);
                zoom = _boundsZoom > 0 ? _boundsZoom : ChallengeEditorProjection.Fit(half, aspect, _arenaBounds.extents.x, _arenaBounds.extents.y);
            }
            else _boundsZoom = 0;

            _zoomChanged = !Mathf.Approximately(_appliedZoom, zoom);
            _appliedZoom = zoom;
            float fov = ChallengeEditorProjection.PerspectiveFov(_originalFov, zoom);
            if (_nativeLens != null)
            {
                // tk2d rebuilds the projection in OnPreCull. Apply the same
                // projection now, before the pan/focus code unprojects the mouse.
                float factor = _nativeZoom * (cam.orthographic ? zoom : _originalFov / fov);
                if (_zoomChanged || !Mathf.Approximately(_nativeLens.ZoomFactor, factor))
                {
                    _nativeLens.ZoomFactor = factor;
                    _nativeLens.UpdateCameraMatrix();
                }
            }
            else if (cam.orthographic) cam.orthographicSize = _originalSize / zoom;
            else cam.fieldOfView = fov;
        }

        private void FrameArena()
        {
            if (_lens == null) return;
            var pixels = _lens.pixelRect;
            var focus = new Vector2((pixels.xMin + Mathf.Min(pixels.xMax, LayoutLeft)) / 2, Screen.height - pixels.center.y);
            var shift = _arenaBounds.center - World(_lens, focus);
            shift.z = 0;
            var next = _lens.transform.position + shift;
            var ctrl = GameCameras.instance?.cameraController;
            if (ctrl != null && ctrl.transform != _lens.transform) ctrl.transform.position += shift;
            _lens.transform.position = next;
        }

        private void UpdateArenaView()
        {
            var cam = GameCameras.instance?.mainCamera ?? Camera.main;
            if (cam == null) return;
            var shift = _viewCenter - World(cam, Canvas.center);
            shift.z = 0f;
            if (!_zoomChanged && _gesture != Gesture.Pan) shift *= 1f - Mathf.Exp(-15f * Time.unscaledDeltaTime);
            var next = cam.transform.position + shift;
            var ctrl = GameCameras.instance?.cameraController;
            if (ctrl != null && ctrl.transform != cam.transform) ctrl.transform.position += shift;
            cam.transform.position = next;
        }

        private void BeginGesture(Gesture type, int target, Vector2 mouse, Vector2 origin)
        {
            _gesture = type;
            _target = target;
            _press = mouse;
            _oldPosition = origin;
            _moved = false;
            GUIUtility.keyboardControl = 0;
            GUIUtility.hotControl = _sceneControl;
            Event.current.Use();
        }

        private void BeginPaletteDrag(JournalEnemyEntry entry, HarvestedEnemyTemplate template)
        {
            if (_gesture != Gesture.None || _importing) return;
            _drop = new ChallengeEnemySpawn
            {
                JournalId = entry.JournalId, DisplayName = entry.DisplayName, FullPattern = ChallengeDancerSpec.IsPair(entry.JournalId),
                SourceObjectName = template?.SourceObjectName ?? "", DonorScene = template?.DonorScene ?? "",
                SpawnStyle = (int)_brushSpawnStyle, FacingRight = _brushFacingRight,
                Reinforcement = _brushReinforcement, Delay = _brushDelay, EntranceTime = _brushEntrance,
                HpMultiplier = _brushHpMult, IsVoid = _brushIsVoid
            };
            BeginGesture(Gesture.Drop, NoTarget, Vector2.zero, Vector2.zero);
        }

        private void MoveTarget(Vector2 p)
        {
            if (_target == HeroTarget)
            {
                _heroPos.x = Mathf.Clamp(p.x, _arenaBounds.min.x + 1f, _arenaBounds.max.x - 1f);
                _heroPos.y = Mathf.Clamp(p.y, _arenaBounds.min.y + 1f, _arenaBounds.max.y - 1f);
                return;
            }
            var s = Spawns[_target];
            s.X = p.x;
            s.Y = p.y;
            if (_images.TryGetValue(s, out var r)) PlaceImage(r, s);
        }

        private void CancelGesture()
        {
            if (_gesture == Gesture.Move && _moved) MoveTarget(_oldPosition);
            if (_gesture == Gesture.Pan && _moved) { _viewCenter.x = _oldPosition.x; _viewCenter.y = _oldPosition.y; }
            if (_dropImage != null) Destroy(_dropImage.gameObject);
            _dropImage = null;
            _drop = null;
            _gesture = Gesture.None;
        }

        private void OnApplicationFocus(bool focus)
        {
            if (focus || !IsEditing) return;
            CancelGesture();
            _menuTarget = NoTarget;
            _draggingSpawn = false;
            _releaseEditFocus = true;
        }

        private void HandleScenePointer(Camera cam, int hover)
        {
            var e = Event.current;
            Vector2 mouse = e.mousePosition;
            if (_gesture == Gesture.None)
            {
                if (e.type != EventType.MouseDown || !Canvas.Contains(mouse)) return;
                if (e.button == 1)
                    BeginGesture(Gesture.Pan, hover, mouse, World(cam, Canvas.center));
                else if (e.button == 0 && hover != NoTarget)
                    BeginGesture(Gesture.Move, hover, mouse, hover == HeroTarget ? (Vector2)_heroPos :
                        new Vector2(Spawns[hover].X, Spawns[hover].Y));
                return;
            }
            if (_gesture == Gesture.Drop)
            {
                var p = World(cam, mouse);
                p.x = Mathf.Clamp(p.x, _arenaBounds.min.x - 6f, _arenaBounds.max.x + 6f);
                p.y = Mathf.Clamp(p.y, _arenaBounds.min.y - 4f, _arenaBounds.max.y + 6f);
                _drop.X = p.x;
                _drop.Y = p.y;
                if (Canvas.Contains(mouse))
                {
                    WarnPlacement(_drop.JournalId);
                    if (_dropImage == null && !_moved) _dropImage = CreateArenaImage(_drop);
                    _moved = true;
                    if (_dropImage != null) _dropImage.enabled = true;
                    PlaceImage(_dropImage, _drop);
                    DrawEnemyFrame(ImageRect(cam, _dropImage, p.x, p.y), _dropImage, _drop);
                }
                else if (_dropImage != null) _dropImage.enabled = false;
            }
            if (e.type != EventType.MouseDrag && e.type != EventType.MouseUp) return;
            if (e.button != (_gesture == Gesture.Pan ? 1 : 0)) return;
            bool release = e.type == EventType.MouseUp;
            e.Use();
            if (_gesture != Gesture.Drop && (_moved || (mouse - _press).sqrMagnitude >= 16f))
            {
                _moved = true;
                Vector2 delta = World(cam, mouse) - World(cam, _press);
                if (_gesture == Gesture.Pan)
                {
                    _viewCenter.x = Mathf.Clamp(_oldPosition.x - delta.x, _arenaBounds.min.x - 4, _arenaBounds.max.x + 4);
                    _viewCenter.y = Mathf.Clamp(_oldPosition.y - delta.y, _arenaBounds.min.y - 4, _arenaBounds.max.y + 4);
                }
                else
                {
                    var p = _oldPosition + delta;
                    MoveTarget(new Vector2(Mathf.Clamp(p.x, _arenaBounds.min.x - 6f, _arenaBounds.max.x + 6f),
                        Mathf.Clamp(p.y, _arenaBounds.min.y - 4f, _arenaBounds.max.y + 6f)));
                }
            }
            if (!release) return;
            GUIUtility.hotControl = 0;
            if (!Canvas.Contains(mouse))
            {
                if (_gesture == Gesture.Drop && !_moved && string.IsNullOrEmpty(_drop.DonorScene))
                    StartCoroutine(ImportEnemy(_drop.JournalId, null));
                CancelGesture();
                return;
            }
            var ended = _gesture;
            _gesture = Gesture.None;
            if (ended == Gesture.Drop)
            {
                if (ChallengeDancerSpec.NeedsLayout(_drop.JournalId))
                {
                    _pendingPair = _drop;
                    if (_dropImage != null) Destroy(_dropImage.gameObject);
                }
                else if (string.IsNullOrEmpty(_drop.DonorScene))
                    StartCoroutine(ImportEnemy(_drop.JournalId, _drop));
                else
                {
                    Remember();
                    Spawns.Add(_drop);
                    if (_dropImage != null) _images[_drop] = _dropImage;
                }
                _drop = null;
                _dropImage = null;
            }
            else if (ended == Gesture.Pan && !_moved && _target != NoTarget)
            {
                _menuTarget = _target;
                _menuPoint = new Vector2(Mathf.Min(mouse.x, Canvas.xMax - 175f), Mathf.Min(mouse.y, Screen.height - 113f));
            }
            else if (ended == Gesture.Move)
            {
                if (!_moved)
                {
                    if (_target == HeroTarget) BeginHeroOptions();
                    else BeginSpawnEdit(_target);
                }
                else if (_target == HeroTarget)
                {
                    Remember();
                    CurrentDraft.HeroStart = new ChallengeHeroStart
                    {
                        X = _heroPos.x, Y = _heroPos.y, FacingRight = CurrentDraft.HeroStart?.FacingRight ?? true
                    };
                    SetHeroStart(CurrentDraft.HeroStart);
                }
                else
                {
                    // During the drag only the position changed. Save the original
                    // position once, even when the mouse produced many events.
                    var final = new Vector2(Spawns[_target].X, Spawns[_target].Y);
                    MoveTarget(_oldPosition);
                    Remember();
                    MoveTarget(final);
                }
            }
        }

        private void DeleteMenuTarget()
        {
            if (_menuTarget >= 0 && _menuTarget < Spawns.Count)
            {
                Remember();
                var spawn = Spawns[_menuTarget];
                if (_images.TryGetValue(spawn, out var image) && image != null) Destroy(image.gameObject);
                _images.Remove(spawn);
                Spawns.RemoveAt(_menuTarget);
            }
            _menuTarget = NoTarget;
        }

        private void DrawContextMenu()
        {
            var rect = new Rect(_menuPoint.x, _menuPoint.y, 168, _menuTarget == HeroTarget ? 72 : 108);
            var e = Event.current;
            if (e.type == EventType.MouseDown && !rect.Contains(e.mousePosition))
            {
                _menuTarget = NoTarget;
                e.Use();
                return;
            }
            GUI.Box(rect, "", Theme.Panel);
            string name = _menuTarget == HeroTarget ? "Hornet" : Spawns[_menuTarget].DisplayName;
            GUI.Label(new Rect(rect.x + 8, rect.y + 4, 152, 22), Truncate(name, 21), Theme.LabelBold);
            if (EditButton(rect.x + 8, rect.y + 30, 152, GuideText("Edit", "Düzenle", "编辑")))
            {
                int target = _menuTarget;
                _menuTarget = NoTarget;
                if (target == HeroTarget) BeginHeroOptions();
                else BeginSpawnEdit(target);
            }
            if (_menuTarget >= 0 && EditButton(rect.x + 8, rect.y + 66, 152, GuideText("Delete", "Sil", "删除")))
                DeleteMenuTarget();
        }

        private void DrawArenaScene(Camera cam)
        {
            _sceneControl = GUIUtility.GetControlID(FocusType.Passive);
            bool menu = _menuTarget != NoTarget;
            int hover = NoTarget;
            if (cam != null)
            {
                hover = DrawSceneImages(cam, Event.current.mousePosition);
                if (!menu) HandleScenePointer(cam, hover);
            }
            if (menu && Event.current.type == EventType.MouseDown && !Canvas.Contains(Event.current.mousePosition))
            {
                _menuTarget = NoTarget;
                Event.current.Use();
            }
            DrawTopToolbar();
            DrawRightPalette();
            if (_menuTarget != NoTarget) DrawContextMenu();
            if (!string.IsNullOrEmpty(_statusMessage) && Time.unscaledTime < _statusExpire)
                GUI.Box(new Rect(10, Screen.height - 43f, Mathf.Min(Canvas.width - 20f, 540f), 32f), _statusMessage, Theme.HudPill);
            else if (hover >= 0 && !menu && Canvas.Contains(Event.current.mousePosition) && _gesture == Gesture.None)
            {
                var spawn = Spawns[hover];
                GUI.Box(new Rect(10, Screen.height - 43f, Mathf.Min(Canvas.width - 20f, 460f), 32f),
                    $"{spawn.DisplayName}   •   {(spawn.Reinforcement ? GuideText("Reserve", "Takviye", "增援") : GuideText("Start", "Başta", "开场"))} +{spawn.Delay:0.##}s   •   HP {spawn.HpMultiplier:0.##}×", Theme.HudPill);
            }
        }
    }
}
