using System;
using System.Collections.Generic;
using System.Linq;
using ShadowStep.Gameplay;
using ShadowStep.Levels;
using UnityEditor;
using UnityEngine;

namespace ShadowStep.EditorTools
{
    /// <summary>
    /// Custom Editor Window (Tools > Shadow Step > Level Validator) that replays
    /// the stored hint solution for every LevelData asset in Assets/Levels to prove
    /// solvability, checks clearances/hazards/bounds, and renders an interactive 2D preview.
    /// </summary>
    public class LevelValidatorWindow : EditorWindow
    {
        private enum EntryStatus { Pass, Warn, Fail }

        private sealed class ValidationEntry
        {
            public LevelData Level;
            public EntryStatus Status;
            public bool HintReachable;
            public bool UnmovedSolvable;
            public int MinJumps;
            public float SolvablePhaseFrac;
            public string Message;
            public List<Vector2> SolvedPath;
        }

        private const string DefaultFolder = "Assets/Levels";
        private const string DefaultConfigPath = "Assets/_Project/Data/LevelSolverConfig.asset";

        [SerializeField] private string levelsFolder = DefaultFolder;
        [SerializeField] private LevelSolverConfig config;
        [SerializeField] private bool showOnlyIssues = false;

        private readonly List<ValidationEntry> _entries = new List<ValidationEntry>();
        private ValidationEntry _selected;
        private Vector2 _scroll;
        private int _passCount;
        private int _warnCount;
        private int _failCount;
        private string _lastRunSummary = "Click 'Validate All Levels' to replay every stored hint solution.";

        [MenuItem("Tools/Shadow Step/Level Validator")]
        public static void OpenWindow()
        {
            var win = GetWindow<LevelValidatorWindow>("Level Validator");
            win.minSize = new Vector2(680f, 520f);
            win.Show();
        }

        private void OnEnable()
        {
            if (config == null)
            {
                config = AssetDatabase.LoadAssetAtPath<LevelSolverConfig>(DefaultConfigPath);
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Shadow Step — Level Hint Validator", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Replays every level's stored hintLampPosition (and 2nd hint lamp when present) " +
                "through the shared ShadowGeometry + LevelSolver across sampled loop phases.",
                MessageType.Info);

            config = (LevelSolverConfig)EditorGUILayout.ObjectField("Solver Config", config, typeof(LevelSolverConfig), false);
            levelsFolder = EditorGUILayout.TextField("Levels Folder", levelsFolder);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Validate All Levels", GUILayout.Height(32)))
                {
                    RunValidationAndStore();
                }
                if (GUILayout.Button("Fix Overlapping Spikes", GUILayout.Height(32), GUILayout.Width(180)))
                {
                    int fixedCount = RemoveOverlappingOrFloatingSpikes(levelsFolder);
                    _lastRunSummary = $"Cleaned {fixedCount} overlapping/floating spike(s). Re-validating...";
                    RunValidationAndStore();
                }
                showOnlyIssues = GUILayout.Toggle(showOnlyIssues, "Issues Only", "Button", GUILayout.Height(32), GUILayout.Width(100));
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField(_lastRunSummary, EditorStyles.miniBoldLabel);

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                // Left column: Results list
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(410f)))
                {
                    _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
                    for (int i = 0; i < _entries.Count; i++)
                    {
                        var e = _entries[i];
                        if (showOnlyIssues && e.Status == EntryStatus.Pass) continue;

                        Color prev = GUI.backgroundColor;
                        if (e.Status == EntryStatus.Pass) GUI.backgroundColor = new Color(0.82f, 0.96f, 0.84f);
                        else if (e.Status == EntryStatus.Warn) GUI.backgroundColor = new Color(1f, 0.94f, 0.72f);
                        else GUI.backgroundColor = new Color(1f, 0.78f, 0.78f);

                        using (new EditorGUILayout.HorizontalScope("box"))
                        {
                            GUI.backgroundColor = prev;
                            string badge = e.Status == EntryStatus.Pass ? "PASS" : (e.Status == EntryStatus.Warn ? "WARN" : "FAIL");
                            GUILayout.Label($"[{badge}]", EditorStyles.miniBoldLabel, GUILayout.Width(44));
                            GUILayout.Label($"L{e.Level.levelNumber:000} {e.Level.worldName}", GUILayout.Width(120));
                            GUILayout.Label($"{e.Level.solutionAreaFraction * 100f:F1}% | {e.MinJumps}j", EditorStyles.miniLabel, GUILayout.Width(72));
                            GUILayout.Label(e.Message, EditorStyles.miniLabel, GUILayout.ExpandWidth(true));

                            if (GUILayout.Button("Inspect", GUILayout.Width(56)))
                            {
                                _selected = e;
                                Selection.activeObject = e.Level;
                            }
                        }
                    }
                    EditorGUILayout.EndScrollView();
                }

                // Right column: Interactive 2D preview of selected level at HINT lamp position
                using (new EditorGUILayout.VerticalScope("box", GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                {
                    if (_selected != null && _selected.Level != null)
                    {
                        DrawSelectedPreview(_selected);
                    }
                    else
                    {
                        EditorGUILayout.LabelField("Click 'Inspect' on any level to preview its solved hint state.", EditorStyles.wordWrappedMiniLabel);
                    }
                }
            }
        }

        private void DrawSelectedPreview(ValidationEntry entry)
        {
            LevelData lvl = entry.Level;
            EditorGUILayout.LabelField($"L{lvl.levelNumber:000}: {lvl.levelTitle}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                $"World {lvl.worldIndex} ({lvl.worldName}) | Moves>={lvl.minLampMoves} | Jumps={entry.MinJumps} | Phases={entry.SolvablePhaseFrac * 100f:F0}% | Area={lvl.solutionAreaFraction * 100f:F1}%",
                EditorStyles.miniLabel);
            if (!string.IsNullOrEmpty(entry.Message))
            {
                EditorGUILayout.LabelField(entry.Message, EditorStyles.wordWrappedMiniLabel);
            }

            Rect canvasRect = GUILayoutUtility.GetRect(220f, 380f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type != EventType.Repaint || config == null)
            {
                return;
            }

            // Warm parchment background
            EditorGUI.DrawRect(canvasRect, new Color(0.957f, 0.925f, 0.847f, 1f));

            float halfW = config.worldHalfWidth;
            float halfH = config.worldHalfHeight;
            Vector2 WorldToGui(Vector2 w)
            {
                float nx = (w.x + halfW) / (halfW * 2f);
                float ny = 1f - (w.y + halfH) / (halfH * 2f);
                return new Vector2(canvasRect.x + nx * canvasRect.width, canvasRect.y + ny * canvasRect.height);
            }

            GUI.BeginClip(canvasRect);
            Handles.BeginGUI();

            var blocks = new List<Vector2[]>();
            var shadows = new List<Vector2[]>();
            var backScratch = new List<bool>(8);
            foreach (var b in lvl.blocks)
            {
                int start = blocks.Count;
                ShadowGeometry.AppendBlockWorldConvexParts(b, 0f, blocks);
                if (b.castsShadow)
                {
                    for (int p = start; p < blocks.Count; p++)
                    {
                        var qa = new Vector2[4];
                        if (ShadowGeometry.ComputeShadowQuad(lvl.hintLampPosition, blocks[p], config.shadowLength, backScratch, qa))
                            shadows.Add(qa);
                        if (lvl.hasSecondLamp)
                        {
                            var qb = new Vector2[4];
                            if (ShadowGeometry.ComputeShadowQuad(lvl.secondHintLampPosition, blocks[p], config.shadowLength, backScratch, qb))
                                shadows.Add(qb);
                        }
                    }
                }
            }

            Vector2 LocalPt(Vector2 w) => WorldToGui(w) - canvasRect.position;

            // Shadows
            Handles.color = new Color(0.169f, 0.165f, 0.353f, 0.82f);
            foreach (var q in shadows)
            {
                Handles.DrawAAConvexPolygon(LocalPt(q[0]), LocalPt(q[1]), LocalPt(q[2]), LocalPt(q[3]));
            }

            // Blocks
            Handles.color = new Color(0.604f, 0.541f, 0.471f, 1f);
            foreach (var poly in blocks)
            {
                var pts = poly.Select(p => (Vector3)LocalPt(p)).ToArray();
                Handles.DrawAAConvexPolygon(pts);
            }

            // Spikes
            if (lvl.hazards != null)
            {
                Handles.color = new Color(0.86f, 0.25f, 0.22f, 1f);
                foreach (var h in lvl.hazards)
                {
                    Vector2 hp = LocalPt(h.position);
                    Handles.DrawSolidDisc(hp, Vector3.forward, 5f);
                }
            }

            // Solved path
            if (entry.SolvedPath != null && entry.SolvedPath.Count > 1)
            {
                Handles.color = new Color(0.18f, 0.78f, 0.42f, 1f);
                for (int i = 0; i < entry.SolvedPath.Count - 1; i++)
                {
                    Handles.DrawAAPolyLine(3f, LocalPt(entry.SolvedPath[i]), LocalPt(entry.SolvedPath[i + 1]));
                }
            }

            // Player start (coral)
            Handles.color = new Color(1f, 0.541f, 0.239f, 1f);
            Handles.DrawSolidDisc(LocalPt(lvl.playerStartPosition), Vector3.forward, 7f);

            // Goal (indigo + gold dot)
            Handles.color = new Color(0.169f, 0.165f, 0.353f, 1f);
            Handles.DrawSolidDisc(LocalPt(lvl.goalPosition + new Vector2(0f, 0.6f)), Vector3.forward, 7f);

            // Hint lamp(s) (gold)
            Handles.color = new Color(1f, 0.824f, 0.247f, 1f);
            Handles.DrawSolidDisc(LocalPt(lvl.hintLampPosition), Vector3.forward, 8f);
            if (lvl.hasSecondLamp)
            {
                Handles.DrawSolidDisc(LocalPt(lvl.secondHintLampPosition), Vector3.forward, 8f);
            }

            Handles.EndGUI();
            GUI.EndClip();
        }

        private void RunValidationAndStore()
        {
            if (config == null)
            {
                Debug.LogError("[LevelValidator] Please assign a LevelSolverConfig.");
                return;
            }

            _entries.Clear();
            var report = ValidateFolder(levelsFolder, config, out _passCount, out _warnCount, out _failCount);
            foreach (var r in report)
            {
                _entries.Add(new ValidationEntry
                {
                    Level = r.Level,
                    Status = r.Status == "PASS" ? EntryStatus.Pass : (r.Status == "WARN" ? EntryStatus.Warn : EntryStatus.Fail),
                    HintReachable = r.HintReachable,
                    UnmovedSolvable = r.UnmovedSolvable,
                    MinJumps = r.MinJumps,
                    SolvablePhaseFrac = r.PhaseFrac,
                    Message = r.Message,
                    SolvedPath = r.Path
                });
            }

            _lastRunSummary = $"Validated {_entries.Count} levels — PASS: {_passCount}  |  WARN: {_warnCount}  |  FAIL: {_failCount}";
            if (_selected == null && _entries.Count > 0) _selected = _entries[0];
            Repaint();
        }

        // ---------- Static API (usable by automated verification) ----------

        public struct StaticValidationResult
        {
            public LevelData Level;
            public string Status; // "PASS", "WARN", "FAIL"
            public bool HintReachable;
            public bool UnmovedSolvable;
            public int MinJumps;
            public float PhaseFrac;
            public string Message;
            public List<Vector2> Path;
        }

        public static List<StaticValidationResult> ValidateFolder(
            string folder,
            LevelSolverConfig cfg,
            out int passCount,
            out int warnCount,
            out int failCount)
        {
            passCount = 0;
            warnCount = 0;
            failCount = 0;

            string[] guids = AssetDatabase.FindAssets("t:LevelData", new[] { folder });
            var levels = new List<LevelData>(guids.Length);
            foreach (string g in guids)
            {
                var l = AssetDatabase.LoadAssetAtPath<LevelData>(AssetDatabase.GUIDToAssetPath(g));
                if (l != null) levels.Add(l);
            }
            levels.Sort((a, b) => a.levelNumber.CompareTo(b.levelNumber));

            var results = new List<StaticValidationResult>(levels.Count);
            float[] t0 = { 0f };

            foreach (var lvl in levels)
            {
                var issues = new List<string>();
                bool isFail = false;

                // 1. Replay stored hint solution across all loop phases
                ReachabilityResult hintRes = LevelSolver.VerifyHintSolution(lvl, cfg, out float phaseFrac);
                if (!hintRes.IsReachable)
                {
                    isFail = true;
                    issues.Add($"Hint FAIL: {hintRes.FailReason}");
                }

                // 2. Verify unmoved lamp does NOT solve level
                Vector2? startB = lvl.hasSecondLamp ? lvl.secondLampStartPosition : (Vector2?)null;
                ReachabilityResult startRes = LevelSolver.EvaluateLampConfigAcrossTime(lvl, cfg, lvl.lampStartPosition, startB, t0, out _);
                if (startRes.IsReachable)
                {
                    isFail = true;
                    issues.Add("Solvable without moving lamp");
                }

                // 3. Check block clearances for lamps + bounds
                var polys = new List<Vector2[]>();
                foreach (var b in lvl.blocks)
                {
                    ShadowGeometry.AppendBlockWorldConvexParts(b, 0f, polys);
                    if (b.position.x - b.size.x * 0.5f < -cfg.worldHalfWidth || b.position.x + b.size.x * 0.5f > cfg.worldHalfWidth)
                    {
                        issues.Add($"Block {b.label} clips X edge");
                    }
                }
                foreach (var p in polys)
                {
                    if (ShadowGeometry.DistancePointToConvexPolygon(lvl.lampStartPosition, p) < cfg.lampClearance - 0.04f)
                        issues.Add("lampStart overlaps block");
                    if (ShadowGeometry.DistancePointToConvexPolygon(lvl.hintLampPosition, p) < cfg.lampClearance - 0.04f)
                        issues.Add("hintLamp overlaps block");
                }

                // 4. Check hazards for block overlap or mid-air floating
                if (lvl.hazards != null)
                {
                    foreach (var h in lvl.hazards)
                    {
                        bool overlapsBlock = ShadowGeometry.IsPointInsideAny(h.position, polys, 0.0f);
                        if (overlapsBlock)
                        {
                            issues.Add($"{h.label} overlaps block");
                        }
                        else
                        {
                            bool supported = false;
                            Vector2 baseCheck = h.position - new Vector2(0f, h.size.y * 0.5f + 0.08f);
                            if (ShadowGeometry.IsPointInsideAny(baseCheck, polys, -0.05f))
                                supported = true;
                            if (!supported)
                                issues.Add($"{h.label} floats in air");
                        }
                    }
                }

                string status = isFail ? "FAIL" : (issues.Count > 0 ? "WARN" : "PASS");
                if (status == "PASS") passCount++;
                else if (status == "WARN") warnCount++;
                else failCount++;

                results.Add(new StaticValidationResult
                {
                    Level = lvl,
                    Status = status,
                    HintReachable = hintRes.IsReachable,
                    UnmovedSolvable = startRes.IsReachable,
                    MinJumps = hintRes.IsReachable ? hintRes.MinJumps : 0,
                    PhaseFrac = phaseFrac,
                    Message = issues.Count > 0 ? string.Join("; ", issues) : "OK",
                    Path = hintRes.Path
                });
            }

            return results;
        }

        public static int RemoveOverlappingOrFloatingSpikes(string folder)
        {
            string[] guids = AssetDatabase.FindAssets("t:LevelData", new[] { folder });
            int removed = 0;

            foreach (string g in guids)
            {
                var lvl = AssetDatabase.LoadAssetAtPath<LevelData>(AssetDatabase.GUIDToAssetPath(g));
                if (lvl == null || lvl.hazards == null || lvl.hazards.Count == 0) continue;

                var polys = new List<Vector2[]>();
                foreach (var b in lvl.blocks) ShadowGeometry.AppendBlockWorldConvexParts(b, 0f, polys);

                int before = lvl.hazards.Count;
                lvl.hazards.RemoveAll(h =>
                {
                    if (ShadowGeometry.IsPointInsideAny(h.position, polys, 0.0f)) return true;
                    Vector2 baseCheck = h.position - new Vector2(0f, h.size.y * 0.5f + 0.08f);
                    return !ShadowGeometry.IsPointInsideAny(baseCheck, polys, -0.05f);
                });

                int diff = before - lvl.hazards.Count;
                if (diff > 0)
                {
                    removed += diff;
                    EditorUtility.SetDirty(lvl);
                }
            }

            if (removed > 0) AssetDatabase.SaveAssets();
            return removed;
        }
    }
}
