using System;
using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>
    /// 60 Hz tick timeline for an <see cref="ActionDefinition"/> (Design/14): edit windows, scrub, preview the clip pose and
    /// the motion path. Authoring only; nothing here touches the sim.
    /// </summary>
    public sealed class ActionTimelineWindow : EditorWindow
    {
        private const float LabelW = 120f, RowH = 20f, RulerH = 22f, Pad = 6f;

        private ActionDefinition _action;
        private GameObject _preview;
        private float _ppt = 10f; // pixels per tick
        private int _scrub;
        private Vector2 _scroll;
        private bool _follow = true;

        private enum Drag { None, Scrub, Move, ResizeL, ResizeR }
        private Drag _drag;
        private int _dragIndex, _dragGrab, _dragLen;

        [MenuItem("Tools/Character/Action Timeline")]
        public static void OpenMenu() => GetWindow<ActionTimelineWindow>("Action Timeline");

        public static void Open(ActionDefinition a)
        {
            var w = GetWindow<ActionTimelineWindow>("Action Timeline");
            w._action = a;
            w._follow = false;
            w.Repaint();
        }

        private void OnEnable()
        {
            Selection.selectionChanged += OnSelection;
            SceneView.duringSceneGui += OnSceneGui;
            Undo.undoRedoPerformed += Repaint;
            OnSelection();
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= OnSelection;
            SceneView.duringSceneGui -= OnSceneGui;
            Undo.undoRedoPerformed -= Repaint;
            StopPreview();
        }

        private void OnSelection()
        {
            if (_follow && Selection.activeObject is ActionDefinition a && a != _action)
            {
                _action = a;
                Repaint();
            }
        }

        private void StopPreview()
        {
            if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
        }

        private static Color ColorOf(ActionWindowType t)
        {
            float h = ((int)t * 0.137f) % 1f;
            return Color.HSVToRGB(h, 0.55f, 0.85f);
        }

        private float TickToX(int tick) => LabelW + tick * _ppt;

        private void OnGUI()
        {
            DrawToolbar();
            if (_action == null)
            {
                EditorGUILayout.HelpBox("Select or assign an ActionDefinition.", MessageType.Info);
                return;
            }

            int length = Mathf.Max(1, _action.lengthTicks);
            List<ActionWindowAuthoring> ws = _action.windows;
            float contentW = LabelW + (length + 2) * _ppt + Pad;
            float contentH = RulerH + Mathf.Max(1, ws.Count) * RowH + Pad;
            var validation = ActionValidator.Validate(_action);
            float footer = Mathf.Min(validation.Count, 5) * 24f + 30f;

            Rect view = new Rect(0, 20, position.width, Mathf.Max(60f, position.height - 20 - footer));
            Rect content = new Rect(0, 0, contentW, contentH);
            _scroll = GUI.BeginScrollView(view, _scroll, content);

            DrawRuler(length);
            for (int i = 0; i < ws.Count; i++) DrawRow(i, ws[i], length);
            HandleEvents(ws, length, new Rect(0, 0, contentW, contentH));
            DrawScrubHead(contentH);

            GUI.EndScrollView();

            GUILayout.BeginArea(new Rect(0, view.yMax + 2, position.width, footer));
            EditorGUILayout.LabelField($"Tick {_scrub} / {length}   |   {_scrub / 60f * 1000f:0.0} ms   |   {_scrub / 60f:0.000} s", EditorStyles.boldLabel);
            foreach (ValidationIssue iss in validation.GetRange(0, Mathf.Min(5, validation.Count)))
            {
                MessageType t = iss.Severity == ValidationSeverity.Error ? MessageType.Error
                    : iss.Severity == ValidationSeverity.Warning ? MessageType.Warning : MessageType.Info;
                EditorGUILayout.HelpBox($"{iss.Location}: {iss.Message}", t);
            }
            GUILayout.EndArea();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                EditorGUI.BeginChangeCheck();
                var a = (ActionDefinition)EditorGUILayout.ObjectField(_action, typeof(ActionDefinition), false, GUILayout.Width(220));
                if (EditorGUI.EndChangeCheck()) { _action = a; _follow = false; }
                _follow = GUILayout.Toggle(_follow, "Follow selection", EditorStyles.toolbarButton, GUILayout.Width(110));
                GUILayout.Label("Preview", GUILayout.Width(50));
                EditorGUI.BeginChangeCheck();
                _preview = (GameObject)EditorGUILayout.ObjectField(_preview, typeof(GameObject), true, GUILayout.Width(180));
                if (EditorGUI.EndChangeCheck()) StopPreview();
                GUILayout.FlexibleSpace();
                GUILayout.Label("Zoom", GUILayout.Width(40));
                _ppt = GUILayout.HorizontalSlider(_ppt, 3f, 30f, GUILayout.Width(100));
            }
        }

        private void DrawRuler(int length)
        {
            EditorGUI.DrawRect(new Rect(0, 0, LabelW + (length + 2) * _ppt, RulerH), new Color(0.15f, 0.15f, 0.15f));
            int step = _ppt >= 20f ? 1 : _ppt >= 10f ? 5 : 10;
            for (int t = 0; t <= length; t++)
            {
                bool major = t % step == 0;
                float x = TickToX(t);
                EditorGUI.DrawRect(new Rect(x, major ? 8 : 15, 1, major ? 14 : 7), new Color(1, 1, 1, major ? 0.7f : 0.3f));
                if (major) GUI.Label(new Rect(x + 2, 0, 40, 14), t.ToString(), EditorStyles.miniLabel);
            }
        }

        private void DrawRow(int i, ActionWindowAuthoring w, int length)
        {
            float y = RulerH + i * RowH;
            if (i % 2 == 0) EditorGUI.DrawRect(new Rect(0, y, LabelW + (length + 2) * _ppt, RowH), new Color(1, 1, 1, 0.04f));
            GUI.Label(new Rect(4, y + 2, LabelW - 6, RowH - 2), $"{i}: {w.type}", EditorStyles.miniLabel);
            Rect bar = BarRect(i, w);
            Color c = ColorOf(w.type);
            EditorGUI.DrawRect(bar, c);
            EditorGUI.DrawRect(new Rect(bar.x, bar.y, 3, bar.height), Color.black * 0.5f);
            EditorGUI.DrawRect(new Rect(bar.xMax - 3, bar.y, 3, bar.height), Color.black * 0.5f);
            GUI.Label(bar, $" {w.start}-{w.end}", EditorStyles.miniBoldLabel);
        }

        private Rect BarRect(int i, ActionWindowAuthoring w)
        {
            float y = RulerH + i * RowH + 2;
            float x0 = TickToX(w.start), x1 = TickToX(w.end + 1);
            return new Rect(x0, y, Mathf.Max(x1 - x0, 4f), RowH - 4);
        }

        private int XToTick(float x) => Mathf.RoundToInt((x - LabelW) / _ppt);

        private void HandleEvents(List<ActionWindowAuthoring> ws, int length, Rect area)
        {
            Event e = Event.current;
            Vector2 m = e.mousePosition;
            const float edge = 5f;

            // Cursor hints
            for (int i = 0; i < ws.Count; i++)
            {
                Rect b = BarRect(i, ws[i]);
                EditorGUIUtility.AddCursorRect(new Rect(b.x - 2, b.y, edge + 2, b.height), MouseCursor.ResizeHorizontal);
                EditorGUIUtility.AddCursorRect(new Rect(b.xMax - edge, b.y, edge + 2, b.height), MouseCursor.ResizeHorizontal);
                EditorGUIUtility.AddCursorRect(new Rect(b.x + edge, b.y, Mathf.Max(0, b.width - 2 * edge), b.height), MouseCursor.Pan);
            }

            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0:
                    if (m.y < RulerH)
                    {
                        _drag = Drag.Scrub;
                        _scrub = Mathf.Clamp(XToTick(m.x), 0, length);
                        ApplyPreview();
                        e.Use();
                        break;
                    }
                    for (int i = ws.Count - 1; i >= 0; i--)
                    {
                        Rect b = BarRect(i, ws[i]);
                        if (!new Rect(b.x - 2, b.y, b.width + 4, b.height).Contains(m)) continue;
                        Undo.RecordObject(_action, "Edit action window");
                        _dragIndex = i;
                        _dragLen = ws[i].end - ws[i].start;
                        _dragGrab = XToTick(m.x) - ws[i].start;
                        _drag = m.x < b.x + edge ? Drag.ResizeL : m.x > b.xMax - edge ? Drag.ResizeR : Drag.Move;
                        e.Use();
                        break;
                    }
                    break;
                case EventType.MouseDrag when _drag != Drag.None:
                {
                    int t = XToTick(m.x);
                    if (_drag == Drag.Scrub)
                    {
                        _scrub = Mathf.Clamp(t, 0, length);
                        ApplyPreview();
                    }
                    else if (_dragIndex < ws.Count)
                    {
                        ActionWindowAuthoring w = ws[_dragIndex];
                        if (_drag == Drag.Move) { w.start = Mathf.Max(0, t - _dragGrab); w.end = w.start + _dragLen; }
                        else if (_drag == Drag.ResizeL) w.start = Mathf.Clamp(t, 0, w.end);
                        else w.end = Mathf.Max(w.start, t - 1);
                        EditorUtility.SetDirty(_action);
                    }
                    e.Use();
                    Repaint();
                    break;
                }
                case EventType.MouseUp when _drag != Drag.None:
                    _drag = Drag.None;
                    e.Use();
                    break;
                case EventType.ContextClick:
                {
                    int tick = Mathf.Max(0, XToTick(m.x));
                    int hit = -1;
                    for (int i = 0; i < ws.Count; i++) if (BarRect(i, ws[i]).Contains(m)) hit = i;
                    var menu = new GenericMenu();
                    foreach (ActionWindowType t in Enum.GetValues(typeof(ActionWindowType)))
                    {
                        if (t == ActionWindowType.None) continue;
                        ActionWindowType type = t;
                        menu.AddItem(new GUIContent($"Add window/{type}"), false, () => AddWindow(type, tick));
                    }
                    if (hit >= 0)
                    {
                        int idx = hit;
                        menu.AddSeparator("");
                        menu.AddItem(new GUIContent($"Delete window {idx} ({ws[idx].type})"), false, () => DeleteWindow(idx));
                    }
                    menu.ShowAsContext();
                    e.Use();
                    break;
                }
            }
        }

        public void AddWindow(ActionWindowType type, int tick)
        {
            Undo.RecordObject(_action, "Add action window");
            bool instant = type == ActionWindowType.Event || type == ActionWindowType.SpawnProjectile;
            _action.windows.Add(new ActionWindowAuthoring(type, tick, instant ? tick : tick + 4));
            EditorUtility.SetDirty(_action);
            Repaint();
        }

        public void DeleteWindow(int index)
        {
            if (index < 0 || index >= _action.windows.Count) return;
            Undo.RecordObject(_action, "Delete action window");
            _action.windows.RemoveAt(index);
            EditorUtility.SetDirty(_action);
            Repaint();
        }

        private void DrawScrubHead(float contentH)
        {
            float x = TickToX(_scrub);
            EditorGUI.DrawRect(new Rect(x, 0, 1, contentH), new Color(1f, 0.3f, 0.2f));
            EditorGUI.DrawRect(new Rect(x - 4, 0, 9, 6), new Color(1f, 0.3f, 0.2f));
        }

        // ---- preview ----

        private void ApplyPreview()
        {
            SceneView.RepaintAll();
            if (_preview == null || _action == null || _action.Clip == null) return;
            if (Application.isPlaying) return;
            if (!AnimationMode.InAnimationMode()) AnimationMode.StartAnimationMode();
            float time = _scrub / 60f * _action.ClipSpeed;
            if (_action.Clip.length > 0f)
                time = _action.LoopClip ? Mathf.Repeat(time, _action.Clip.length) : Mathf.Min(time, _action.Clip.length);
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(_preview, _action.Clip, time);
            AnimationMode.EndSampling();
        }

        private void OnSceneGui(SceneView sv)
        {
            if (_action == null || _preview == null) return;
            List<ActionMotionSample> samples;
            try { samples = _action.BuildMotionSamples(); }
            catch (Exception) { return; }
            if (samples == null || samples.Count < 2) return;

            // The pose preview moves the root; anchor the path at the preview object's pose on first sample.
            Transform t = _preview.transform;
            Vector3 origin = t.position;
            Quaternion rot = Quaternion.Euler(0f, t.eulerAngles.y, 0f);
            var pts = new Vector3[samples.Count];
            for (int i = 0; i < pts.Length; i++)
                pts[i] = origin + rot * new Vector3(samples[i].Right, 0f, samples[i].Forward);
            Handles.color = Color.cyan;
            Handles.DrawAAPolyLine(3f, pts);
            int k = Mathf.Clamp(_scrub, 0, pts.Length - 1);
            Handles.color = new Color(1f, 0.3f, 0.2f);
            Handles.SphereHandleCap(0, pts[k], Quaternion.identity, 0.12f, EventType.Repaint);
            Handles.Label(pts[k] + Vector3.up * 0.2f, $"tick {k}");
        }
    }
}
