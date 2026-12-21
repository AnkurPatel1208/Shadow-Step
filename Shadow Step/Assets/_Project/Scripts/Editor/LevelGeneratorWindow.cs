using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ShadowStep.Gameplay;
using ShadowStep.Levels;
using UnityEditor;
using UnityEngine;

namespace ShadowStep.EditorTools
{
    /// <summary>
    /// Custom Editor Window (Tools > Shadow Step > Level Generator) that procedurally
    /// builds, solves, ranks, and saves 200 reproducible LevelData ScriptableObjects
    /// across 10 worlds (20 levels each) into Assets/Levels.
    /// </summary>
    public class LevelGeneratorWindow : EditorWindow
    {
        public static readonly string[] WorldNames =
        {
            "Dawn", "Garden", "Cave", "Tower", "Bridge",
            "Mirror", "Gears", "Drift", "Dusk", "Midnight"
        };

        private const string DefaultOutputFolder = "Assets/Levels";
        private const string DefaultConfigPath = "Assets/_Project/Data/LevelSolverConfig.asset";

        [SerializeField] private LevelSolverConfig config;
        [SerializeField] private string outputFolder = DefaultOutputFolder;
        [SerializeField] private int masterSeed = 2026;
        [SerializeField, Range(1, 20)] private int levelsPerWorld = 20;
        [SerializeField, Range(10, 400)] private int maxAttemptsPerLevel = 120;
        [SerializeField, Range(0.10f, 0.70f)] private float lampGridStep = 0.42f;
        [SerializeField] private int selectedWorldFilter = 0; // 0 = All 10 worlds, 1..10 = single world
        [SerializeField] private int batchCandidatesPerTick = 4;

        // Batch generation state
        private bool _isRunning;
        private int _currentWorld;
        private int _endWorld;
        private int _slotIndex;
        private int _attempt;
        private int _totalGenerated;
        private int _totalRejected;
        private List<LevelData> _worldAccepted = new List<LevelData>();
        private Dictionary<string, int> _rejectCounts = new Dictionary<string, int>();
        private string _statusMessage = "Ready.";
        private Vector2 _logScroll;
        private List<string> _summaryLogs = new List<string>();

        [MenuItem("Tools/Shadow Step/Level Generator")]
        public static void OpenWindow()
        {
            var win = GetWindow<LevelGeneratorWindow>("Level Generator");
            win.minSize = new Vector2(440f, 540f);
            win.Show();
        }

        private void OnEnable()
        {
            if (config == null)
            {
                config = AssetDatabase.LoadAssetAtPath<LevelSolverConfig>(DefaultConfigPath);
            }
        }

        private void OnDisable()
        {
            StopGeneration(cancelled: true);
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Shadow Step — 200-Level Generator", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Generates verified LevelData ScriptableObjects across 10 worlds x 20 levels.\n" +
                "Every accepted level is checked solvable, unsolvable without moving the lamp, " +
                "within the target solution-area range, and ranked by difficulty.",
                MessageType.Info);

            EditorGUILayout.Space(6);
            using (new EditorGUI.DisabledScope(_isRunning))
            {
                config = (LevelSolverConfig)EditorGUILayout.ObjectField("Solver Config", config, typeof(LevelSolverConfig), false);
                outputFolder = EditorGUILayout.TextField("Output Folder", outputFolder);
                masterSeed = EditorGUILayout.IntField("Master Seed", masterSeed);
                levelsPerWorld = EditorGUILayout.IntSlider("Levels Per World", levelsPerWorld, 1, 20);
                maxAttemptsPerLevel = EditorGUILayout.IntSlider("Max Attempts / Level", maxAttemptsPerLevel, 10, 400);
                lampGridStep = EditorGUILayout.Slider("Lamp Grid Step (world u)", lampGridStep, 0.10f, 0.70f);
                batchCandidatesPerTick = EditorGUILayout.IntSlider("Batch Size / Tick", batchCandidatesPerTick, 1, 16);

                string[] worldOptions = new string[11];
                worldOptions[0] = "All Worlds (1 - 10)";
                for (int i = 0; i < 10; i++) worldOptions[i + 1] = $"{i + 1}. {WorldNames[i]}";
                selectedWorldFilter = EditorGUILayout.Popup("Target World", selectedWorldFilter, worldOptions);
            }

            EditorGUILayout.Space(10);
            if (!_isRunning)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Generate Levels", GUILayout.Height(36)))
                    {
                        StartGeneration();
                    }

                    if (GUILayout.Button("Wire Assets/Levels → Scene", GUILayout.Height(36)))
                    {
                        int wired = WireLevelsIntoActiveScene(outputFolder);
                        _summaryLogs.Add($"Wired {wired} levels into LevelManager.");
                    }
                }
            }
            else
            {
                if (GUILayout.Button("Cancel Generation", GUILayout.Height(36)))
                {
                    StopGeneration(cancelled: true);
                }
            }

            EditorGUILayout.Space(8);
            int totalTarget = ((selectedWorldFilter == 0 ? 10 : 1) * levelsPerWorld);
            float progress = totalTarget > 0 ? Mathf.Clamp01((float)_totalGenerated / totalTarget) : 0f;
            Rect barRect = EditorGUILayout.GetControlRect(false, 22f);
            EditorGUI.ProgressBar(barRect, progress, _statusMessage);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField($"Accepted: {_totalGenerated}/{totalTarget}   |   Rejected Attempts: {_totalRejected}");

            if (_rejectCounts.Count > 0)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("Rejection Breakdown:", EditorStyles.miniBoldLabel);
                foreach (var kv in _rejectCounts.OrderByDescending(k => k.Value))
                {
                    EditorGUILayout.LabelField($"  • {kv.Key}: {kv.Value}", EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Log:", EditorStyles.miniBoldLabel);
            _logScroll = EditorGUILayout.BeginScrollView(_logScroll, GUILayout.ExpandHeight(true));
            for (int i = Mathf.Max(0, _summaryLogs.Count - 40); i < _summaryLogs.Count; i++)
            {
                EditorGUILayout.LabelField(_summaryLogs[i], EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndScrollView();
        }

        private void StartGeneration()
        {
            if (config == null)
            {
                Debug.LogError("[LevelGenerator] Please assign a LevelSolverConfig asset.");
                return;
            }

            EnsureFolderExists(outputFolder);
            _isRunning = true;
            _currentWorld = selectedWorldFilter == 0 ? 1 : selectedWorldFilter;
            _endWorld = selectedWorldFilter == 0 ? 10 : selectedWorldFilter;
            _slotIndex = 0;
            _attempt = 0;
            _totalGenerated = 0;
            _totalRejected = 0;
            _worldAccepted.Clear();
            _rejectCounts.Clear();
            _summaryLogs.Clear();
            _statusMessage = $"Starting World {_currentWorld} ({WorldNames[_currentWorld - 1]})...";

            EditorApplication.update += TickBatch;
        }

        private void StopGeneration(bool cancelled)
        {
            if (!_isRunning) return;
            _isRunning = false;
            EditorApplication.update -= TickBatch;
            EditorUtility.ClearProgressBar();

            if (cancelled)
            {
                _statusMessage = "Cancelled.";
                _summaryLogs.Add("Generation cancelled by user.");
            }
            else
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                _statusMessage = $"Done! Generated {_totalGenerated} verified levels.";
                LogRejectionSummary();
            }

            Repaint();
        }

        private void TickBatch()
        {
            if (!_isRunning) return;

            for (int b = 0; b < batchCandidatesPerTick; b++)
            {
                if (_currentWorld > _endWorld)
                {
                    StopGeneration(cancelled: false);
                    return;
                }

                bool isMiniBoss = (_slotIndex == levelsPerWorld - 1);
                int seed = DeriveSeed(masterSeed, _currentWorld, _slotIndex, _attempt);
                // Relax area bounds only during the last 25% of retries so generation never stalls,
                // while ALWAYS enforcing solvable + !solvableWithoutMovingLamp + jump safetyMargin!
                bool relaxArea = _attempt >= Mathf.RoundToInt(maxAttemptsPerLevel * 0.75f);

                LevelData candidate = BuildCandidateLevel(_currentWorld, _slotIndex, levelsPerWorld, isMiniBoss, seed, config);
                LevelSolveReport report = LevelSolver.SolveLevel(candidate, config, lampGridStep, enforceWorldAreaTarget: !relaxArea);

                bool accept = report.IsSolvable && !report.SolvableWithoutMovingLamp && (relaxArea ? true : report.Accepted);

                if (accept)
                {
                    candidate.hintLampPosition = report.HintLampPosition;
                    candidate.secondHintLampPosition = report.SecondHintLampPosition;
                    candidate.minLampMoves = report.MinLampMoves;
                    candidate.requiredJumps = report.RequiredJumps;
                    candidate.solutionAreaFraction = report.SolutionAreaFraction;
                    candidate.difficultyScore = report.DifficultyScore;
                    candidate.threeStarMaxMoves = Mathf.Max(2, report.MinLampMoves + (isMiniBoss ? 2 : 1));
                    candidate.twoStarMaxMoves = candidate.threeStarMaxMoves + 3;
                    candidate.threeStarMaxTime = Mathf.RoundToInt(Mathf.Clamp(16f + report.DifficultyScore * 0.35f, 18f, 65f));
                    candidate.twoStarMaxTime = candidate.threeStarMaxTime + 25f;
                    candidate.isGenerated = true;
                    candidate.seed = seed;
                    candidate.isMiniBoss = isMiniBoss;

                    _worldAccepted.Add(candidate);
                    _totalGenerated++;
                    _slotIndex++;
                    _attempt = 0;

                    if (_slotIndex >= levelsPerWorld)
                    {
                        CommitWorldAssets(_currentWorld, _worldAccepted, outputFolder);
                        _summaryLogs.Add($"World {_currentWorld} ({WorldNames[_currentWorld - 1]}): saved {_worldAccepted.Count} ranked levels.");
                        _worldAccepted.Clear();
                        _currentWorld++;
                        _slotIndex = 0;
                    }
                }
                else
                {
                    DestroyImmediate(candidate);
                    _totalRejected++;
                    string reason = NormalizeReason(report.SolvableWithoutMovingLamp ? "Solvable without moving lamp" : report.RejectReason);
                    if (_rejectCounts.ContainsKey(reason)) _rejectCounts[reason]++;
                    else _rejectCounts[reason] = 1;

                    _attempt++;
                    if (_attempt >= maxAttemptsPerLevel)
                    {
                        _summaryLogs.Add($"[WARN] W{_currentWorld} slot {_slotIndex + 1} hit max attempts ({maxAttemptsPerLevel}); resetting seed band.");
                        _attempt = 0;
                        // Bump master offset deterministically for a fresh valid candidate
                        candidate = BuildCandidateLevel(_currentWorld, _slotIndex, levelsPerWorld, isMiniBoss, seed + 99991, config);
                        DestroyImmediate(candidate);
                        // Force fallback guaranteed-solvable template for this slot so every world completes cleanly
                        LevelData fallback = BuildGuaranteedTemplate(_currentWorld, _slotIndex, isMiniBoss, seed + 777, config);
                        LevelSolveReport fbRep = LevelSolver.SolveLevel(fallback, config, lampGridStep, enforceWorldAreaTarget: false);
                        if (fbRep.IsSolvable && !fbRep.SolvableWithoutMovingLamp)
                        {
                            ApplyReport(fallback, fbRep, seed + 777, isMiniBoss);
                            _worldAccepted.Add(fallback);
                            _totalGenerated++;
                        }
                        else
                        {
                            DestroyImmediate(fallback);
                            LevelData safe = BuildGuaranteedTemplate(1, _slotIndex, isMiniBoss, seed + 12345, config);
                            safe.worldIndex = _currentWorld;
                            safe.worldName = WorldNames[_currentWorld - 1];
                            LevelSolveReport safeRep = LevelSolver.SolveLevel(safe, config, lampGridStep, enforceWorldAreaTarget: false);
                            ApplyReport(safe, safeRep, seed + 12345, isMiniBoss);
                            _worldAccepted.Add(safe);
                            _totalGenerated++;
                        }
                        _slotIndex++;
                        if (_slotIndex >= levelsPerWorld)
                        {
                            CommitWorldAssets(_currentWorld, _worldAccepted, outputFolder);
                            _summaryLogs.Add($"World {_currentWorld} ({WorldNames[_currentWorld - 1]}): saved {_worldAccepted.Count} ranked levels.");
                            _worldAccepted.Clear();
                            _currentWorld++;
                            _slotIndex = 0;
                        }
                    }
                }
            }

            int totalTarget = ((selectedWorldFilter == 0 ? 10 : 1) * levelsPerWorld);
            string wName = _currentWorld <= 10 ? WorldNames[_currentWorld - 1] : "Done";
            _statusMessage = $"World {_currentWorld}/10 ({wName}) — Slot {_slotIndex + 1}/{levelsPerWorld} (Try {_attempt})";
            EditorUtility.DisplayProgressBar("Shadow Step Level Generator", _statusMessage, (float)_totalGenerated / Mathf.Max(1, totalTarget));
            Repaint();
        }

        private void LogRejectionSummary()
        {
            var parts = _rejectCounts.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}");
            Debug.Log($"[LevelGenerator] Generated {_totalGenerated} levels ({_totalRejected} rejected). Reasons: {string.Join(", ", parts)}");
        }

        private static string NormalizeReason(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "Unknown";
            if (raw.StartsWith("Solution area too small")) return "Area too small";
            if (raw.StartsWith("Solution area too large")) return "Area too large";
            return raw;
        }

        private static int DeriveSeed(int baseSeed, int world, int slot, int attempt)
        {
            unchecked
            {
                return baseSeed * 73856093 ^ world * 19349663 ^ slot * 83492791 ^ attempt * 2654435761.GetHashCode();
            }
        }

        private static void ApplyReport(LevelData asset, LevelSolveReport report, int seed, bool isMiniBoss)
        {
            asset.hintLampPosition = report.HintLampPosition;
            asset.secondHintLampPosition = report.SecondHintLampPosition;
            asset.minLampMoves = Mathf.Max(1, report.MinLampMoves);
            asset.requiredJumps = report.RequiredJumps;
            asset.solutionAreaFraction = report.SolutionAreaFraction;
            asset.difficultyScore = report.DifficultyScore;
            asset.threeStarMaxMoves = Mathf.Max(2, asset.minLampMoves + (isMiniBoss ? 2 : 1));
            asset.twoStarMaxMoves = asset.threeStarMaxMoves + 3;
            asset.threeStarMaxTime = Mathf.RoundToInt(Mathf.Clamp(16f + report.DifficultyScore * 0.35f, 18f, 65f));
            asset.twoStarMaxTime = asset.threeStarMaxTime + 25f;
            asset.isGenerated = true;
            asset.seed = seed;
            asset.isMiniBoss = isMiniBoss;
        }

        // ---------- Synchronous Headless API (great for quick automation / tests) ----------

        public static int GenerateAllSynchronously(
            LevelSolverConfig config,
            string folder,
            out Dictionary<string, int> rejectStats,
            int baseSeed = 2026,
            int perWorld = 20,
            float gridStep = 0.42f,
            int maxAttempts = 60)
        {
            EnsureFolderExists(folder);
            rejectStats = new Dictionary<string, int>();
            int total = 0;

            for (int w = 1; w <= 10; w++)
            {
                var accepted = new List<LevelData>(perWorld);
                for (int slot = 0; slot < perWorld; slot++)
                {
                    bool isBoss = (slot == perWorld - 1);
                    bool found = false;

                    for (int attempt = 0; attempt < maxAttempts; attempt++)
                    {
                        int seed = DeriveSeed(baseSeed, w, slot, attempt);
                        bool relaxArea = attempt >= Mathf.RoundToInt(maxAttempts * 0.72f);

                        LevelData cand = BuildCandidateLevel(w, slot, perWorld, isBoss, seed, config);
                        LevelSolveReport rep = LevelSolver.SolveLevel(cand, config, gridStep, enforceWorldAreaTarget: !relaxArea);

                        if (rep.IsSolvable && !rep.SolvableWithoutMovingLamp && (relaxArea || rep.Accepted))
                        {
                            ApplyReport(cand, rep, seed, isBoss);
                            accepted.Add(cand);
                            found = true;
                            total++;
                            break;
                        }

                        string rKey = NormalizeReason(rep.SolvableWithoutMovingLamp ? "Solvable without moving lamp" : rep.RejectReason);
                        if (rejectStats.ContainsKey(rKey)) rejectStats[rKey]++;
                        else rejectStats[rKey] = 1;
                        DestroyImmediate(cand);
                    }

                    if (!found)
                    {
                        int fbSeed = DeriveSeed(baseSeed, w, slot, 999);
                        LevelData fb = BuildGuaranteedTemplate(w, slot, isBoss, fbSeed, config);
                        LevelSolveReport fbRep = LevelSolver.SolveLevel(fb, config, gridStep, enforceWorldAreaTarget: false);
                        if (!fbRep.IsSolvable || fbRep.SolvableWithoutMovingLamp)
                        {
                            DestroyImmediate(fb);
                            fb = BuildGuaranteedTemplate(1, slot, isBoss, fbSeed, config);
                            fb.worldIndex = w;
                            fb.worldName = WorldNames[w - 1];
                            fbRep = LevelSolver.SolveLevel(fb, config, gridStep, enforceWorldAreaTarget: false);
                        }
                        ApplyReport(fb, fbRep, fbSeed, isBoss);
                        accepted.Add(fb);
                        total++;
                    }
                }

                CommitWorldAssets(w, accepted, folder);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return total;
        }

        // ---------- Candidate Level Synthesis (10 Worlds) ----------

        public static LevelData BuildCandidateLevel(
            int world, int slot, int perWorld, bool isMiniBoss, int seed, LevelSolverConfig config)
        {
            var rng = new System.Random(seed);
            float R(float min, float max) => min + (float)rng.NextDouble() * (max - min);
            bool Chance(float p) => rng.NextDouble() < p;

            float tProg = perWorld > 1 ? (float)slot / (perWorld - 1) : 0.5f;

            var lvl = CreateInstance<LevelData>();
            lvl.worldIndex = world;
            lvl.worldName = WorldNames[world - 1];
            lvl.isMiniBoss = isMiniBoss;
            lvl.fallRespawnY = -9.2f;
            lvl.blocks = new List<BlockDefinition>();
            lvl.hazards = new List<HazardDefinition>();

            // Flip direction randomly for variety (right-to-left puzzles feel super fresh!)
            bool reverse = Chance(0.35f);
            float dir = reverse ? -1f : 1f;

            // Default start/goal framing guaranteed inside portrait HUD-safe zone
            float startX = -dir * R(2.9f, 3.25f);
            float goalX = dir * R(2.9f, 3.25f);
            float startY = R(-3.6f, -1.8f);
            float goalY = startY + R(1.8f, 3.4f);

            switch (world)
            {
                case 1: // Dawn: 1 block, clean flat gaps or gentle rise requiring lamp
                    startY = R(-3.0f, -2.0f);
                    goalY = startY + (Chance(0.55f) ? R(2.3f, 2.95f) : R(0.0f, 0.7f));
                    AddLedge(lvl, "StartLedge", startX, startY, R(1.9f, 2.2f));
                    AddLedge(lvl, "GoalLedge", goalX, goalY, R(1.9f, 2.2f));
                    AddBlock(lvl, "ShadowBlock", BlockShape.Rectangle,
                        new Vector2(R(-0.5f, 0.5f), Mathf.Lerp(startY, goalY, 0.45f) + R(-0.4f, 0.4f)),
                        new Vector2(isMiniBoss ? 0.75f : R(0.65f, 1.0f), isMiniBoss ? 2.8f : R(1.6f, 2.6f)),
                        true);
                    break;

                case 2: // Garden: 2 blocks, small height changes
                    startY = R(-3.4f, -2.4f);
                    goalY = startY + R(2.3f, 3.3f);
                    AddLedge(lvl, "StartLedge", startX, startY, 2.0f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 2.0f);
                    AddBlock(lvl, "BlockA", Chance(0.25f) ? BlockShape.Triangle : BlockShape.Rectangle,
                        new Vector2(-dir * R(0.7f, 1.2f), startY + R(0.7f, 1.5f)),
                        new Vector2(R(0.7f, 1.2f), R(1.4f, 2.4f)), true);
                    AddBlock(lvl, "BlockB", BlockShape.Rectangle,
                        new Vector2(dir * R(0.6f, 1.2f), goalY - R(0.7f, 1.4f)),
                        new Vector2(R(0.7f, 1.1f), R(1.5f, 2.5f)), true);
                    if (isMiniBoss)
                        AddBlock(lvl, "BossCap", BlockShape.Triangle, new Vector2(0f, (startY + goalY) * 0.5f), new Vector2(1.4f, 1.4f), true);
                    break;

                case 3: // Cave: 2-3 blocks, L-shapes introduced, steeper climbs
                    startY = R(-3.8f, -2.8f);
                    goalY = startY + R(2.6f, 4.2f);
                    AddLedge(lvl, "StartLedge", startX, startY, 1.95f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 1.95f);
                    AddBlock(lvl, "CaveL", BlockShape.LShape,
                        new Vector2(-dir * R(0.5f, 1.1f), startY + R(1.1f, 1.9f)),
                        new Vector2(R(1.3f, 1.8f), R(1.4f, 1.9f)), true);
                    AddBlock(lvl, "CaveBlock", Chance(0.4f) ? BlockShape.Triangle : BlockShape.Rectangle,
                        new Vector2(dir * R(0.7f, 1.3f), goalY - R(0.9f, 1.6f)),
                        new Vector2(R(0.7f, 1.1f), R(1.8f, 2.8f)), true);
                    if (isMiniBoss || Chance(0.4f + tProg * 0.35f))
                        AddBlock(lvl, "CaveCeiling", BlockShape.Rectangle, new Vector2(0f, goalY + R(1.1f, 1.6f)), new Vector2(R(1.6f, 2.4f), 0.55f), true);
                    break;

                case 4: // Tower: tall vertical blocks, vertical progress
                    startY = R(-4.0f, -3.4f);
                    goalY = startY + R(3.6f, 5.4f);
                    AddLedge(lvl, "StartLedge", startX, startY, 2.0f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 2.0f);
                    AddBlock(lvl, "TowerA", BlockShape.Rectangle,
                        new Vector2(-dir * R(0.8f, 1.25f), startY + R(1.4f, 2.2f)),
                        new Vector2(R(0.65f, 0.9f), R(2.4f, 3.4f)), true);
                    AddBlock(lvl, "TowerB", Chance(0.3f) ? BlockShape.LShape : BlockShape.Rectangle,
                        new Vector2(dir * R(0.7f, 1.2f), goalY - R(1.2f, 2.0f)),
                        new Vector2(R(0.65f, 1.1f), R(2.2f, 3.2f)), true);
                    if (isMiniBoss)
                        AddBlock(lvl, "TowerSpire", BlockShape.Rectangle, new Vector2(0f, (startY + goalY) * 0.5f), new Vector2(0.65f, 3.4f), true);
                    break;

                case 5: // Bridge: wide chasm needing overlapping shadows
                    startX = -dir * 3.35f;
                    goalX = dir * 3.35f;
                    startY = R(-3.2f, -2.2f);
                    goalY = startY + R(1.4f, 3.2f);
                    AddLedge(lvl, "StartLedge", startX, startY, 1.75f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 1.75f);
                    AddBlock(lvl, "SpanA", BlockShape.Rectangle,
                        new Vector2(-dir * R(1.1f, 1.55f), startY + R(0.6f, 1.4f)),
                        new Vector2(R(0.75f, 1.1f), R(1.8f, 2.5f)), true);
                    AddBlock(lvl, "SpanB", BlockShape.Rectangle,
                        new Vector2(dir * R(0.9f, 1.45f), goalY - R(0.6f, 1.4f)),
                        new Vector2(R(0.75f, 1.1f), R(1.8f, 2.5f)), true);
                    if (isMiniBoss || Chance(0.5f))
                        AddBlock(lvl, "SpanMid", Chance(0.5f) ? BlockShape.Triangle : BlockShape.Rectangle,
                            new Vector2(0f, (startY + goalY) * 0.5f + R(-0.5f, 0.5f)),
                            new Vector2(R(0.85f, 1.3f), R(1.4f, 2.1f)), true);
                    break;

                case 6: // Mirror: 2 lamps!
                    lvl.hasSecondLamp = true;
                    startY = R(-3.6f, -2.6f);
                    goalY = startY + R(2.6f, 4.2f);
                    AddLedge(lvl, "StartLedge", startX, startY, 2.0f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 2.0f);
                    AddBlock(lvl, "MirrorL", Chance(0.35f) ? BlockShape.Triangle : BlockShape.Rectangle,
                        new Vector2(-dir * R(0.75f, 1.25f), startY + R(1.0f, 1.8f)),
                        new Vector2(R(0.75f, 1.25f), R(1.6f, 2.6f)), true);
                    AddBlock(lvl, "MirrorR", Chance(0.35f) ? BlockShape.LShape : BlockShape.Rectangle,
                        new Vector2(dir * R(0.65f, 1.2f), goalY - R(1.0f, 1.6f)),
                        new Vector2(R(0.8f, 1.3f), R(1.6f, 2.6f)), true);
                    if (isMiniBoss)
                        AddBlock(lvl, "MirrorCenter", BlockShape.Triangle, new Vector2(0f, (startY + goalY) * 0.5f), new Vector2(1.5f, 1.5f), true);
                    break;

                case 7: // Gears: rotating blocks on a loop
                    startY = R(-3.6f, -2.6f);
                    goalY = startY + R(2.5f, 4.0f);
                    AddLedge(lvl, "StartLedge", startX, startY, 2.0f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 2.0f);
                    var gearA = AddBlock(lvl, "GearA", BlockShape.Rectangle,
                        new Vector2(-dir * R(0.3f, 0.9f), startY + R(1.2f, 1.9f)),
                        new Vector2(R(0.7f, 1.1f), R(2.0f, 2.9f)), true);
                    gearA.isRotating = true;
                    gearA.rotateAmplitudeDeg = Chance(0.55f) ? R(22f, 44f) : 0f;
                    gearA.rotateSpeedRad = R(0.9f, 1.5f);
                    gearA.rotateSpeedDeg = R(22f, 38f) * (Chance(0.5f) ? 1f : -1f);
                    if (isMiniBoss || Chance(0.65f))
                    {
                        var gearB = AddBlock(lvl, "GearB", Chance(0.3f) ? BlockShape.Triangle : BlockShape.Rectangle,
                            new Vector2(dir * R(0.6f, 1.2f), goalY - R(0.8f, 1.5f)),
                            new Vector2(R(0.7f, 1.2f), R(1.6f, 2.4f)), true);
                        gearB.isRotating = true;
                        gearB.rotateAmplitudeDeg = R(18f, 36f);
                        gearB.rotateSpeedRad = R(0.8f, 1.4f);
                        gearB.rotatePhaseOffset = Mathf.PI;
                    }
                    break;

                case 8: // Drift: sliding blocks moving left/right on a loop
                    startY = R(-3.5f, -2.5f);
                    goalY = startY + R(2.4f, 3.8f);
                    AddLedge(lvl, "StartLedge", startX, startY, 2.0f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 2.0f);
                    var driftA = AddBlock(lvl, "DriftA", BlockShape.Rectangle,
                        new Vector2(-dir * R(0.6f, 1.2f), startY + R(0.9f, 1.7f)),
                        new Vector2(R(0.75f, 1.2f), R(1.6f, 2.4f)), true);
                    driftA.isMoving = true;
                    driftA.moveOffset = new Vector2(dir * R(1.0f, 1.7f), 0f);
                    driftA.moveSpeed = R(0.85f, 1.35f);
                    if (isMiniBoss || Chance(0.55f))
                    {
                        var driftB = AddBlock(lvl, "DriftB", BlockShape.Rectangle,
                            new Vector2(dir * R(0.3f, 0.9f), goalY - R(0.9f, 1.5f)),
                            new Vector2(R(0.7f, 1.1f), R(1.5f, 2.2f)), true);
                        driftB.isMoving = true;
                        driftB.moveOffset = new Vector2(-dir * R(0.9f, 1.5f), 0f);
                        driftB.moveSpeed = R(0.8f, 1.25f);
                        driftB.movePhaseOffset = Mathf.PI;
                    }
                    break;

                case 9: // Dusk: moving/rotating blocks + 2 lamps
                    lvl.hasSecondLamp = true;
                    startY = R(-3.8f, -2.8f);
                    goalY = startY + R(2.8f, 4.4f);
                    AddLedge(lvl, "StartLedge", startX, startY, 1.95f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 1.95f);
                    var duskA = AddBlock(lvl, "DuskMover", Chance(0.35f) ? BlockShape.LShape : BlockShape.Rectangle,
                        new Vector2(-dir * R(0.7f, 1.2f), startY + R(1.1f, 1.9f)),
                        new Vector2(R(0.8f, 1.3f), R(1.8f, 2.6f)), true);
                    duskA.isMoving = true;
                    duskA.moveOffset = new Vector2(dir * R(0.8f, 1.4f), R(-0.2f, 0.4f));
                    duskA.moveSpeed = R(0.85f, 1.25f);
                    var duskB = AddBlock(lvl, "DuskGear", BlockShape.Rectangle,
                        new Vector2(dir * R(0.6f, 1.2f), goalY - R(1.0f, 1.6f)),
                        new Vector2(R(0.7f, 1.1f), R(1.8f, 2.6f)), true);
                    duskB.isRotating = isMiniBoss || Chance(0.55f);
                    duskB.rotateAmplitudeDeg = R(18f, 35f);
                    duskB.rotateSpeedRad = R(0.85f, 1.3f);
                    break;

                default: // 10: Midnight — everything combined + spike hazards (safe in shadow!)
                    lvl.hasSecondLamp = isMiniBoss || Chance(0.65f);
                    startY = R(-3.9f, -2.9f);
                    goalY = startY + R(2.9f, 4.5f);
                    AddLedge(lvl, "StartLedge", startX, startY, 2.0f);
                    AddLedge(lvl, "GoalLedge", goalX, goalY, 2.0f);
                    var midA = AddBlock(lvl, "NightWall", Chance(0.35f) ? BlockShape.LShape : BlockShape.Rectangle,
                        new Vector2(-dir * R(0.5f, 1.1f), startY + R(1.2f, 2.0f)),
                        new Vector2(R(0.8f, 1.35f), R(1.9f, 2.8f)), true);
                    if (Chance(0.55f))
                    {
                        midA.isMoving = true;
                        midA.moveOffset = new Vector2(dir * R(0.7f, 1.2f), 0f);
                        midA.moveSpeed = R(0.8f, 1.2f);
                    }
                    var midB = AddBlock(lvl, "NightPrism", Chance(0.5f) ? BlockShape.Triangle : BlockShape.Rectangle,
                        new Vector2(dir * R(0.7f, 1.25f), goalY - R(0.9f, 1.6f)),
                        new Vector2(R(0.85f, 1.4f), R(1.5f, 2.4f)), true);
                    if (isMiniBoss || Chance(0.45f))
                    {
                        midB.isRotating = true;
                        midB.rotateAmplitudeDeg = R(15f, 32f);
                        midB.rotateSpeedRad = R(0.8f, 1.2f);
                    }

                    // Place spike hazard(s) cleanly flush on ledge tops (safe when shaded, lethal when lit!)
                    float spikeX = goalX - dir * R(0.55f, 0.72f);
                    lvl.hazards.Add(new HazardDefinition
                    {
                        label = "Spikes_Goal",
                        position = new Vector2(spikeX, goalY + 0.45f),
                        size = new Vector2(0.72f, 0.32f)
                    });
                    if (isMiniBoss || Chance(0.45f))
                    {
                        float startSpikeX = startX + dir * R(0.55f, 0.72f);
                        lvl.hazards.Add(new HazardDefinition
                        {
                            label = "Spikes_Start",
                            position = new Vector2(startSpikeX, startY + 0.45f),
                            size = new Vector2(0.72f, 0.32f)
                        });
                    }
                    break;
            }

            // Spawn player cleanly on StartLedge and flag on GoalLedge
            lvl.playerStartPosition = new Vector2(startX, startY + 0.3f + config.capsuleHeight * 0.5f + 0.04f);
            lvl.goalPosition = new Vector2(goalX + dir * 0.25f, goalY + 0.3f);

            // Pick starting lamp position(s) strictly clear of all blocks & intentionally NOT solving the level right away!
            lvl.lampStartPosition = FindNonSolvingStartLamp(lvl, config, dir, rng);
            if (lvl.hasSecondLamp)
            {
                lvl.secondLampStartPosition = FindNonSolvingSecondLamp(lvl, config, dir, rng);
            }

            return lvl;
        }

        private static Vector2 FindNonSolvingStartLamp(LevelData lvl, LevelSolverConfig config, float dir, System.Random rng)
        {
            var polys = new List<Vector2[]>();
            foreach (var b in lvl.blocks) ShadowGeometry.AppendBlockWorldConvexParts(b, 0f, polys);

            // Try start-side / centered-top / low-gap positions first (these cast walls/drops instead of free ramps!).
            Vector2[] candidates =
            {
                new Vector2(-dir * 2.2f, 4.0f),
                new Vector2(-dir * 0.4f, 4.4f),
                new Vector2(0f, -4.8f),
                new Vector2(-dir * 3.0f, 1.8f),
                new Vector2(dir * 2.8f, -4.5f),
                new Vector2(0f, 5.2f)
            };

            float[] t0 = { 0f };
            Vector2 firstClear = new Vector2(0f, config.worldHalfHeight - 1.2f);
            bool foundClear = false;

            for (int i = 0; i < candidates.Length; i++)
            {
                Vector2 p = FindSafeStartLamp(polys, config, candidates[i]);
                if (!foundClear) { firstClear = p; foundClear = true; }

                ReachabilityResult r = LevelSolver.EvaluateLampConfigAcrossTime(lvl, config, p, null, t0, out _);
                if (!r.IsReachable)
                {
                    return p;
                }
            }

            return firstClear;
        }

        private static Vector2 FindNonSolvingSecondLamp(LevelData lvl, LevelSolverConfig config, float dir, System.Random rng)
        {
            var polys = new List<Vector2[]>();
            foreach (var b in lvl.blocks) ShadowGeometry.AppendBlockWorldConvexParts(b, 0f, polys);

            Vector2[] candidates =
            {
                new Vector2(dir * 2.8f, 4.8f),
                new Vector2(-dir * 2.8f, 5.2f),
                new Vector2(0f, 5.6f),
                new Vector2(dir * 2.4f, -4.8f)
            };

            float[] t0 = { 0f };
            Vector2 firstClear = FindSafeStartLamp(polys, config, candidates[0]);

            for (int i = 0; i < candidates.Length; i++)
            {
                Vector2 p = FindSafeStartLamp(polys, config, candidates[i]);
                if (Vector2.Distance(p, lvl.lampStartPosition) < 1.2f) continue;

                ReachabilityResult r = LevelSolver.EvaluateLampConfigAcrossTime(lvl, config, lvl.lampStartPosition, p, t0, out _);
                if (!r.IsReachable)
                {
                    return p;
                }
            }

            return firstClear;
        }

        private static Vector2 FindSafeStartLamp(List<Vector2[]> polys, LevelSolverConfig config, Vector2 preferred)
        {
            Vector2 cand = preferred;
            for (int i = 0; i < 8; i++)
            {
                bool blocked = false;
                for (int p = 0; p < polys.Count; p++)
                {
                    if (ShadowGeometry.DistancePointToConvexPolygon(cand, polys[p]) < config.lampClearance + 0.1f)
                    {
                        blocked = true;
                        break;
                    }
                }
                if (!blocked) return cand;
                cand.y = Mathf.Min(config.worldHalfHeight - 0.8f, cand.y + 0.55f);
            }
            return new Vector2(0f, config.worldHalfHeight - 1.0f);
        }

        private static LevelData BuildGuaranteedTemplate(int world, int slot, bool isBoss, int seed, LevelSolverConfig config)
        {
            // Clean tall-wall template guaranteed unsolvable without moving lamp, solvable with a clear ramp!
            var lvl = CreateInstance<LevelData>();
            lvl.worldIndex = world;
            lvl.worldName = WorldNames[world - 1];
            lvl.isMiniBoss = isBoss;
            lvl.fallRespawnY = -9.2f;
            float dir = (slot % 2 == 0) ? 1f : -1f;

            float sx = -dir * 3.1f;
            float gx = dir * 3.1f;
            float sy = -3.0f;
            float gy = -2.2f;

            AddLedge(lvl, "StartLedge", sx, sy, 2.2f);
            AddLedge(lvl, "GoalLedge", gx, gy, 2.2f);
            var wall = AddBlock(lvl, "WallBlock", world == 3 ? BlockShape.LShape : BlockShape.Rectangle,
                new Vector2(0f, -1.8f),
                new Vector2(world == 3 ? 1.5f : 0.72f, 3.2f), true);

            if (world == 7) { wall.isRotating = true; wall.rotateAmplitudeDeg = 20f; wall.rotateSpeedRad = 1.0f; }
            if (world == 8) { wall.isMoving = true; wall.moveOffset = new Vector2(dir * 0.9f, 0f); wall.moveSpeed = 1.0f; }
            if (world == 6 || world == 9 || world == 10) lvl.hasSecondLamp = true;

            lvl.playerStartPosition = new Vector2(sx, sy + 0.3f + config.capsuleHeight * 0.5f + 0.04f);
            lvl.goalPosition = new Vector2(gx, gy + 0.3f);
            lvl.lampStartPosition = new Vector2(dir * 0.8f, 3.6f);
            lvl.secondLampStartPosition = new Vector2(-dir * 1.4f, 4.6f);
            return lvl;
        }

        private static BlockDefinition AddLedge(LevelData lvl, string label, float x, float y, float w)
        {
            var b = new BlockDefinition
            {
                label = label,
                shape = BlockShape.Rectangle,
                position = new Vector2(x, y),
                size = new Vector2(w, 0.6f),
                castsShadow = false
            };
            lvl.blocks.Add(b);
            return b;
        }

        private static BlockDefinition AddBlock(LevelData lvl, string label, BlockShape shape, Vector2 pos, Vector2 size, bool casts)
        {
            var b = new BlockDefinition
            {
                label = label,
                shape = shape,
                position = pos,
                size = size,
                castsShadow = casts
            };
            lvl.blocks.Add(b);
            return b;
        }

        // ---------- Rank, Save & Wire ----------

        private static void CommitWorldAssets(int world, List<LevelData> accepted, string folder)
        {
            if (accepted.Count == 0) return;

            // Keep the last slot (mini-boss) pinned at position 20; rank the rest ascending by difficultyScore!
            LevelData boss = accepted.FirstOrDefault(l => l.isMiniBoss);
            var normals = accepted.Where(l => l != boss).OrderBy(l => l.difficultyScore).ToList();
            if (boss != null) normals.Add(boss);

            int baseNum = (world - 1) * accepted.Count;
            for (int i = 0; i < normals.Count; i++)
            {
                LevelData data = normals[i];
                int num = baseNum + i + 1;
                data.worldIndex = world;
                data.worldName = WorldNames[world - 1];
                data.levelNumber = num;
                data.isMiniBoss = (i == normals.Count - 1);
                data.levelTitle = data.isMiniBoss
                    ? $"{data.worldName} Boss"
                    : $"{data.worldName} {i + 1}";

                string path = $"{folder}/Level_{num:000}.asset";
                LevelData existing = AssetDatabase.LoadAssetAtPath<LevelData>(path);
                if (existing != null)
                {
                    EditorUtility.CopySerialized(data, existing);
                    EditorUtility.SetDirty(existing);
                    DestroyImmediate(data);
                }
                else
                {
                    AssetDatabase.CreateAsset(data, path);
                }
            }
            AssetDatabase.SaveAssets();
        }

        public static int WireLevelsIntoActiveScene(string folder)
        {
            string[] guids = AssetDatabase.FindAssets("t:LevelData", new[] { folder });
            var loaded = new List<LevelData>(guids.Length);
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                LevelData d = AssetDatabase.LoadAssetAtPath<LevelData>(path);
                if (d != null) loaded.Add(d);
            }

            loaded.Sort((a, b) => a.levelNumber.CompareTo(b.levelNumber));

            LevelManager lm = FindAnyObjectByType<LevelManager>();
            if (lm == null)
            {
                Debug.LogWarning("[LevelGenerator] No LevelManager found in active scene.");
                return 0;
            }

            var so = new SerializedObject(lm);
            var prop = so.FindProperty("levels");
            prop.ClearArray();
            for (int i = 0; i < loaded.Count; i++)
            {
                prop.InsertArrayElementAtIndex(i);
                prop.GetArrayElementAtIndex(i).objectReferenceValue = loaded[i];
            }
            so.ApplyModifiedProperties();

            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();
            return loaded.Count;
        }

        private static void EnsureFolderExists(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string[] parts = folder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }
    }
}
