using System.Collections.Generic;
using ShadowStep.Gameplay;
using ShadowStep.Levels;
using UnityEngine;

namespace ShadowStep.EditorTools
{
    public struct ReachabilityResult
    {
        public bool IsReachable;
        public int MinJumps;
        public List<Vector2> Path;
        public string FailReason;
    }

    public struct LevelSolveReport
    {
        public bool IsSolvable;
        public bool SolvableWithoutMovingLamp;
        public bool Accepted;
        public string RejectReason;

        public int TestedLampSamples;
        public int ValidLampSamples;
        public float SolutionAreaFraction;
        public int MinLampMoves;
        public int RequiredJumps;
        public float SolvablePhaseFraction;

        public Vector2 HintLampPosition;
        public Vector2 SecondHintLampPosition;
        public float DifficultyScore;
        public List<Vector2> HintPath;
        public List<Vector2> ValidLampPositions;
    }

    /// <summary>
    /// Deterministic pure-C# platformer reachability solver for Shadow Step.
    /// Evaluates shadow polygons using shared ShadowGeometry, handles rectangles,
    /// triangles, L-shapes, rotated/moving blocks across time samples, 1 or 2 lamps,
    /// and light-sensitive spike hazards.
    /// </summary>
    public static class LevelSolver
    {
        private struct SurfaceNode
        {
            public Vector2 FootPos;
            public Vector2 CenterPos;
            public Vector2 Normal;
            public bool IsShadow;
            public int OwnerPolyIndex; // >= 0 block index, or -(shadowIndex + 1)
            public bool IsDeadly;
            public bool IsGoal;
        }

        private readonly struct StateSnapshot
        {
            public readonly List<Vector2[]> BlockParts;
            public readonly List<Vector2[]> ShadowQuads;
            public readonly List<bool> HazardSafe;

            public StateSnapshot(List<Vector2[]> blocks, List<Vector2[]> shadows, List<bool> hazardSafe)
            {
                BlockParts = blocks;
                ShadowQuads = shadows;
                HazardSafe = hazardSafe;
            }
        }

        /// <summary>
        /// Evaluates a level across a lamp-position grid, checks unmoved-lamp solvability,
        /// computes solution-area fraction, selects the most robust centered hint position(s),
        /// and calculates a difficulty score.
        /// </summary>
        public static LevelSolveReport SolveLevel(
            LevelData level,
            LevelSolverConfig config,
            float overrideGridStep = -1f,
            bool enforceWorldAreaTarget = true)
        {
            var report = new LevelSolveReport
            {
                ValidLampPositions = new List<Vector2>(),
                HintPath = new List<Vector2>()
            };

            if (level == null || config == null)
            {
                report.RejectReason = "Missing level or config";
                return report;
            }

            float step = overrideGridStep > 0f ? overrideGridStep : config.generatorLampGridStep;
            float[] sampleTimes = BuildSampleTimes(level, config);

            // 1. Check if solvable WITHOUT moving the lamp(s)
            ReachabilityResult startCheck = EvaluateLampConfigAcrossTime(
                level, config,
                level.lampStartPosition,
                level.hasSecondLamp ? level.secondLampStartPosition : (Vector2?)null,
                sampleTimes,
                out float startPhaseFrac);

            report.SolvableWithoutMovingLamp = startCheck.IsReachable;
            if (enforceWorldAreaTarget && startCheck.IsReachable)
            {
                report.RejectReason = "Solvable without moving lamp";
                return report;
            }

            // 2. Build lamp sample grid inside camera viewport minus padding
            float minX = -config.worldHalfWidth + config.lampViewportPadding;
            float maxX = config.worldHalfWidth - config.lampViewportPadding;
            float minY = -config.worldHalfHeight + config.lampViewportPadding;
            float maxY = config.worldHalfHeight - config.lampViewportPadding;

            var gridPoints = new List<Vector2>();
            for (float y = minY; y <= maxY + 0.001f; y += step)
            {
                for (float x = minX; x <= maxX + 0.001f; x += step)
                {
                    gridPoints.Add(new Vector2(x, y));
                }
            }

            // 3. Test single-lamp moves (Lamp 1 moved; if 2 lamps exist, also test Lamp 2 moved independently)
            int tested = 0;
            int bestJumps = int.MaxValue;
            float bestPhaseFrac = 0f;
            var validInfos = new List<(Vector2 a, Vector2 b, int jumps, float phaseFrac, List<Vector2> path)>();

            // Pre-evaluate block polygons at each time step for fast lamp-clearance filtering
            var blockPolysPerTime = new List<List<Vector2[]>>(sampleTimes.Length);
            for (int ti = 0; ti < sampleTimes.Length; ti++)
            {
                var list = new List<Vector2[]>();
                for (int bi = 0; bi < level.blocks.Count; bi++)
                {
                    ShadowGeometry.AppendBlockWorldConvexParts(level.blocks[bi], sampleTimes[ti], list);
                }
                blockPolysPerTime.Add(list);
            }

            Vector2? fixedSecond = level.hasSecondLamp ? level.secondLampStartPosition : (Vector2?)null;

            for (int i = 0; i < gridPoints.Count; i++)
            {
                Vector2 candidate = gridPoints[i];
                if (!IsLampClearAcrossTimes(candidate, blockPolysPerTime, config.lampClearance))
                {
                    continue;
                }

                tested++;
                ReachabilityResult res = EvaluateLampConfigAcrossTime(
                    level, config, candidate, fixedSecond, sampleTimes, out float phaseFrac);

                if (res.IsReachable)
                {
                    report.ValidLampPositions.Add(candidate);
                    validInfos.Add((candidate, level.secondLampStartPosition, res.MinJumps, phaseFrac, res.Path));
                    if (res.MinJumps < bestJumps) bestJumps = res.MinJumps;
                    if (phaseFrac > bestPhaseFrac) bestPhaseFrac = phaseFrac;
                }
            }

            // For 2-lamp levels, also test moving ONLY Lamp 2
            if (level.hasSecondLamp)
            {
                for (int i = 0; i < gridPoints.Count; i++)
                {
                    Vector2 candB = gridPoints[i];
                    if (!IsLampClearAcrossTimes(candB, blockPolysPerTime, config.lampClearance))
                    {
                        continue;
                    }

                    tested++;
                    ReachabilityResult res = EvaluateLampConfigAcrossTime(
                        level, config, level.lampStartPosition, candB, sampleTimes, out float phaseFrac);

                    if (res.IsReachable)
                    {
                        report.ValidLampPositions.Add(candB);
                        validInfos.Add((level.lampStartPosition, candB, res.MinJumps, phaseFrac, res.Path));
                        if (res.MinJumps < bestJumps) bestJumps = res.MinJumps;
                        if (phaseFrac > bestPhaseFrac) bestPhaseFrac = phaseFrac;
                    }
                }
            }

            // If 2-lamp level wasn't solved by moving a single lamp, test a bounded strategic pair grid (minLampMoves = 2)
            int minLampMoves = 1;
            if (validInfos.Count == 0 && level.hasSecondLamp)
            {
                minLampMoves = 2;
                float coarseStep = Mathf.Max(step * 4.2f, 2.1f);
                var coarsePts = new List<Vector2>(20);
                for (float y = config.hudSafeMinY - 0.2f; y <= config.hudSafeMaxY + 0.2f; y += coarseStep)
                {
                    for (float x = minX; x <= maxX + 0.001f; x += coarseStep)
                    {
                        Vector2 p = new Vector2(x, y);
                        if (IsLampClearAcrossTimes(p, blockPolysPerTime, config.lampClearance))
                        {
                            coarsePts.Add(p);
                        }
                    }
                }

                const int maxPairChecks = 72;
                const int earlyExitValid = 6;
                int pairChecks = 0;

                for (int i = 0; i < coarsePts.Count && pairChecks < maxPairChecks && validInfos.Count < earlyExitValid; i++)
                {
                    for (int j = i + 1; j < coarsePts.Count && pairChecks < maxPairChecks && validInfos.Count < earlyExitValid; j++)
                    {
                        pairChecks++;
                        tested++;
                        ReachabilityResult res = EvaluateLampConfigAcrossTime(
                            level, config, coarsePts[i], coarsePts[j], sampleTimes, out float phaseFrac);

                        if (res.IsReachable)
                        {
                            report.ValidLampPositions.Add(coarsePts[i]);
                            validInfos.Add((coarsePts[i], coarsePts[j], res.MinJumps, phaseFrac, res.Path));
                            if (res.MinJumps < bestJumps) bestJumps = res.MinJumps;
                            if (phaseFrac > bestPhaseFrac) bestPhaseFrac = phaseFrac;
                        }
                    }
                }
            }

            report.TestedLampSamples = Mathf.Max(1, tested);
            report.ValidLampSamples = validInfos.Count;
            report.SolutionAreaFraction = (float)validInfos.Count / Mathf.Max(1, tested);
            report.SolvablePhaseFraction = bestPhaseFrac;

            if (validInfos.Count == 0)
            {
                report.IsSolvable = false;
                report.RejectReason = "No valid lamp position solves level";
                return report;
            }

            report.IsSolvable = true;
            report.MinLampMoves = minLampMoves;
            report.RequiredJumps = bestJumps == int.MaxValue ? 0 : bestJumps;

            // 4. Pick the most centered / forgiving hint position (most neighbors inside valid region)
            int bestIdx = 0;
            int bestScore = -1;
            float neighborDistSq = (step * 2.2f) * (step * 2.2f);
            float bestClearance = -1f;

            for (int i = 0; i < validInfos.Count; i++)
            {
                int neighbors = 0;
                Vector2 pa = validInfos[i].a;
                Vector2 pb = validInfos[i].b;
                for (int j = 0; j < validInfos.Count; j++)
                {
                    if (i == j) continue;
                    if ((pa - validInfos[j].a).sqrMagnitude <= neighborDistSq &&
                        (pb - validInfos[j].b).sqrMagnitude <= neighborDistSq)
                    {
                        neighbors++;
                    }
                }

                float clearance = MinDistanceToBlocks(pa, blockPolysPerTime[0]);
                if (level.hasSecondLamp)
                {
                    clearance = Mathf.Min(clearance, MinDistanceToBlocks(pb, blockPolysPerTime[0]));
                }

                if (neighbors > bestScore || (neighbors == bestScore && clearance > bestClearance))
                {
                    bestScore = neighbors;
                    bestClearance = clearance;
                    bestIdx = i;
                }
            }

            var chosen = validInfos[bestIdx];
            report.HintLampPosition = chosen.a;
            report.SecondHintLampPosition = chosen.b;
            report.HintPath = chosen.path ?? new List<Vector2>();

            // 5. Compute difficulty score
            report.DifficultyScore = ComputeDifficultyScore(level, report);

            // 6. Enforce per-world solution-area target range
            if (enforceWorldAreaTarget)
            {
                config.GetTargetAreaRange(level.worldIndex, out float minArea, out float maxArea);
                if (report.SolutionAreaFraction < minArea)
                {
                    report.Accepted = false;
                    report.RejectReason = $"Solution area too small ({report.SolutionAreaFraction * 100f:F2}% < {minArea * 100f:F2}%)";
                    return report;
                }
                if (report.SolutionAreaFraction > maxArea)
                {
                    report.Accepted = false;
                    report.RejectReason = $"Solution area too large ({report.SolutionAreaFraction * 100f:F2}% > {maxArea * 100f:F2}%)";
                    return report;
                }
            }

            report.Accepted = true;
            report.RejectReason = string.Empty;
            return report;
        }

        /// <summary>
        /// Directly verifies whether a specific stored hint lamp configuration solves the level.
        /// Used by the Validator window and Generator post-check.
        /// </summary>
        public static ReachabilityResult VerifyHintSolution(
            LevelData level,
            LevelSolverConfig config,
            out float solvablePhaseFraction)
        {
            float[] sampleTimes = BuildSampleTimes(level, config);
            Vector2? lampB = level.hasSecondLamp ? level.secondHintLampPosition : (Vector2?)null;
            return EvaluateLampConfigAcrossTime(
                level, config,
                level.hintLampPosition,
                lampB,
                sampleTimes,
                out solvablePhaseFraction);
        }

        /// <summary>
        /// Checks reachability for one fixed lamp configuration across sampled loop phases.
        /// </summary>
        public static ReachabilityResult EvaluateLampConfigAcrossTime(
            LevelData level,
            LevelSolverConfig config,
            Vector2 lampA,
            Vector2? lampB,
            float[] sampleTimes,
            out float solvablePhaseFraction)
        {
            int solvableCount = 0;
            ReachabilityResult bestResult = new ReachabilityResult
            {
                IsReachable = false,
                MinJumps = int.MaxValue,
                FailReason = "Unreachable"
            };

            for (int i = 0; i < sampleTimes.Length; i++)
            {
                ReachabilityResult r = EvaluateSnapshot(level, config, lampA, lampB, sampleTimes[i]);
                if (r.IsReachable)
                {
                    solvableCount++;
                    if (!bestResult.IsReachable || r.MinJumps < bestResult.MinJumps)
                    {
                        bestResult = r;
                    }
                }
                else if (!bestResult.IsReachable && !string.IsNullOrEmpty(r.FailReason))
                {
                    bestResult.FailReason = r.FailReason;
                }
            }

            solvablePhaseFraction = (float)solvableCount / Mathf.Max(1, sampleTimes.Length);
            bool meetsWindow = sampleTimes.Length <= 1
                ? solvableCount >= 1
                : solvablePhaseFraction >= config.minSolvablePhaseFraction;

            if (!meetsWindow)
            {
                bestResult.IsReachable = false;
                if (solvableCount > 0)
                {
                    bestResult.FailReason = $"Timing window too tight ({solvableCount}/{sampleTimes.Length} phases)";
                }
            }

            return bestResult;
        }

        private static ReachabilityResult EvaluateSnapshot(
            LevelData level,
            LevelSolverConfig config,
            Vector2 lampA,
            Vector2? lampB,
            float timeSeconds)
        {
            var result = new ReachabilityResult { IsReachable = false, MinJumps = int.MaxValue };

            StateSnapshot snap = BuildSnapshot(level, config, lampA, lampB, timeSeconds);

            // Check lamp clearances
            if (IsPointWithinClearance(lampA, snap.BlockParts, config.lampClearance - 0.02f))
            {
                result.FailReason = "Lamp 1 overlaps block";
                return result;
            }
            if (lampB.HasValue && IsPointWithinClearance(lampB.Value, snap.BlockParts, config.lampClearance - 0.02f))
            {
                result.FailReason = "Lamp 2 overlaps block";
                return result;
            }

            // Ensure player spawn isn't trapped in a block or shadow
            Vector2 startCenter = level.playerStartPosition;
            if (ShadowGeometry.IsPointInsideAny(startCenter, snap.BlockParts, 0.04f))
            {
                result.FailReason = "Player spawn inside block";
                return result;
            }
            if (ShadowGeometry.IsPointInsideAny(startCenter, snap.ShadowQuads, 0.05f))
            {
                result.FailReason = "Player spawn trapped in shadow";
                return result;
            }

            // Ensure goal trigger center isn't buried inside a solid block
            Vector2 goalTriggerCenter = level.goalPosition + new Vector2(0.18f, 0.775f);
            if (ShadowGeometry.IsPointInsideAny(goalTriggerCenter, snap.BlockParts, 0.04f))
            {
                result.FailReason = "Goal inside block";
                return result;
            }

            // Build walkable surface nodes
            var nodes = BuildWalkableNodes(level, config, snap);
            if (nodes.Count == 0)
            {
                result.FailReason = "No walkable surfaces";
                return result;
            }

            // Identify start nodes (right beneath player spawn) and verify at least one goal node exists
            Vector2 startFoot = startCenter - new Vector2(0f, config.capsuleHeight * 0.5f);
            var startIndices = new List<int>();
            bool hasAnyGoalNode = false;

            for (int i = 0; i < nodes.Count; i++)
            {
                SurfaceNode n = nodes[i];
                if (n.IsGoal && !n.IsDeadly) hasAnyGoalNode = true;
                if (n.IsDeadly) continue;

                float dx = Mathf.Abs(n.FootPos.x - startFoot.x);
                float dy = startFoot.y - n.FootPos.y;
                if (dx <= config.capsuleWidth * 0.9f && dy >= -0.25f && dy <= 1.25f)
                {
                    startIndices.Add(i);
                }
            }

            if (startIndices.Count == 0)
            {
                result.FailReason = "Player spawn has no floor underneath";
                return result;
            }
            if (!hasAnyGoalNode)
            {
                result.FailReason = "Goal unreachable (blocked or shaded)";
                return result;
            }

            // 0-1 BFS tracking minimum jump count to reach any Goal node
            int nodeCount = nodes.Count;
            int[] distJumps = new int[nodeCount];
            int[] parent = new int[nodeCount];
            for (int i = 0; i < nodeCount; i++)
            {
                distJumps[i] = int.MaxValue;
                parent[i] = -1;
            }

            var deque = new LinkedList<int>();
            for (int i = 0; i < startIndices.Count; i++)
            {
                int idx = startIndices[i];
                distJumps[idx] = 0;
                deque.AddFirst(idx);
            }

            float safeMaxJumpH = config.SafeMaxJumpHeight;
            float safeJumpVel = config.SafeJumpVelocity;
            float safeMoveSpeed = config.SafeMoveSpeed;
            float g = config.gravity;
            float walkStepDist = config.surfaceNodeSpacing * 1.65f;

            int goalFoundIdx = -1;
            int bestGoalJumps = int.MaxValue;

            while (deque.Count > 0)
            {
                int uIdx = deque.First.Value;
                deque.RemoveFirst();

                int curJumps = distJumps[uIdx];
                if (curJumps >= bestGoalJumps) continue;

                SurfaceNode u = nodes[uIdx];
                if (u.IsGoal)
                {
                    goalFoundIdx = uIdx;
                    bestGoalJumps = curJumps;
                    continue;
                }

                for (int vIdx = 0; vIdx < nodeCount; vIdx++)
                {
                    if (vIdx == uIdx) continue;
                    SurfaceNode v = nodes[vIdx];
                    if (v.IsDeadly) continue;

                    float dx = v.FootPos.x - u.FootPos.x;
                    float absDx = Mathf.Abs(dx);
                    float dy = v.FootPos.y - u.FootPos.y;

                    // Quick vertical/horizontal prune
                    if (dy > safeMaxJumpH) continue;

                    int edgeCost = -1;

                    // (A) Walk / small step-up edge (cost 0)
                    if (curJumps < distJumps[vIdx] &&
                        absDx <= walkStepDist &&
                        dy <= config.maxStepHeight + 0.03f &&
                        dy >= -0.5f)
                    {
                        if (IsLineClear(u.CenterPos, v.CenterPos, level, snap, u.OwnerPolyIndex, v.OwnerPolyIndex))
                        {
                            edgeCost = 0;
                        }
                    }

                    // (B) Free drop-down edge (cost 0)
                    if (edgeCost < 0 && curJumps < distJumps[vIdx] && dy < -0.15f)
                    {
                        float dropTime = Mathf.Sqrt(2f * (-dy) / g);
                        float maxDropDx = 0.45f + safeMoveSpeed * dropTime * 0.72f;
                        if (absDx <= maxDropDx &&
                            IsArcClear(u.CenterPos, v.CenterPos, 0.08f, level, snap, u.OwnerPolyIndex, v.OwnerPolyIndex))
                        {
                            edgeCost = 0;
                        }
                    }

                    // (C) Jump edge (cost 1)
                    if (edgeCost < 0 && curJumps + 1 < distJumps[vIdx])
                    {
                        float disc = safeJumpVel * safeJumpVel - 2f * g * dy;
                        if (disc >= 0f)
                        {
                            float airTime = (safeJumpVel + Mathf.Sqrt(disc)) / g;
                            float maxJumpDx = safeMoveSpeed * airTime;
                            if (absDx <= maxJumpDx)
                            {
                                // Peak height above start node
                                float apexLift = Mathf.Max(0.25f, safeMaxJumpH - Mathf.Max(0f, dy) * 0.4f);
                                if (IsArcClear(u.CenterPos, v.CenterPos, apexLift, level, snap, u.OwnerPolyIndex, v.OwnerPolyIndex))
                                {
                                    edgeCost = 1;
                                }
                            }
                        }
                    }

                    if (edgeCost >= 0)
                    {
                        int nextCost = curJumps + edgeCost;
                        if (nextCost < distJumps[vIdx])
                        {
                            distJumps[vIdx] = nextCost;
                            parent[vIdx] = uIdx;
                            if (edgeCost == 0) deque.AddFirst(vIdx);
                            else deque.AddLast(vIdx);
                        }
                    }
                }
            }

            if (goalFoundIdx >= 0)
            {
                result.IsReachable = true;
                result.MinJumps = bestGoalJumps;
                result.Path = new List<Vector2>();
                int cur = goalFoundIdx;
                int guard = 0;
                while (cur >= 0 && guard++ < nodeCount + 2)
                {
                    result.Path.Add(nodes[cur].FootPos);
                    cur = parent[cur];
                }
                result.Path.Reverse();
                return result;
            }

            result.FailReason = "No reachable path to goal";
            return result;
        }

        private static StateSnapshot BuildSnapshot(
            LevelData level,
            LevelSolverConfig config,
            Vector2 lampA,
            Vector2? lampB,
            float timeSeconds)
        {
            var blockParts = new List<Vector2[]>(level.blocks.Count + 2);
            var shadowQuads = new List<Vector2[]>(level.blocks.Count * 2);
            var isBackScratch = new List<bool>(8);

            for (int i = 0; i < level.blocks.Count; i++)
            {
                BlockDefinition def = level.blocks[i];
                int startPart = blockParts.Count;
                ShadowGeometry.AppendBlockWorldConvexParts(def, timeSeconds, blockParts);

                if (def.castsShadow)
                {
                    for (int p = startPart; p < blockParts.Count; p++)
                    {
                        var quadA = new Vector2[4];
                        if (ShadowGeometry.ComputeShadowQuad(lampA, blockParts[p], config.shadowLength, isBackScratch, quadA))
                        {
                            shadowQuads.Add(quadA);
                        }

                        if (lampB.HasValue)
                        {
                            var quadB = new Vector2[4];
                            if (ShadowGeometry.ComputeShadowQuad(lampB.Value, blockParts[p], config.shadowLength, isBackScratch, quadB))
                            {
                                shadowQuads.Add(quadB);
                            }
                        }
                    }
                }
            }

            var hazardSafe = new List<bool>(level.hazards != null ? level.hazards.Count : 0);
            if (level.hazards != null)
            {
                for (int i = 0; i < level.hazards.Count; i++)
                {
                    HazardDefinition h = level.hazards[i];
                    Vector2 checkPt = h.position + new Vector2(0f, h.size.y * 0.2f);
                    bool safe = ShadowGeometry.IsPointInsideAny(checkPt, shadowQuads, 0.01f);
                    hazardSafe.Add(safe);
                }
            }

            return new StateSnapshot(blockParts, shadowQuads, hazardSafe);
        }

        private static List<SurfaceNode> BuildWalkableNodes(
            LevelData level,
            LevelSolverConfig config,
            StateSnapshot snap)
        {
            var nodes = new List<SurfaceNode>(96);
            float halfH = config.capsuleHeight * 0.5f;
            float spacing = config.surfaceNodeSpacing;
            float minX = -config.worldHalfWidth + 0.22f;
            float maxX = config.worldHalfWidth - 0.22f;
            float minY = config.hudSafeMinY - 0.5f;
            float maxY = config.hudSafeMaxY + 0.8f;

            // 1. Block walkable edges
            for (int pi = 0; pi < snap.BlockParts.Count; pi++)
            {
                SampleWalkableEdges(snap.BlockParts[pi], pi, false, spacing, config.minGroundNormalY,
                    halfH, minX, maxX, minY, maxY, level, snap, nodes);
            }

            // 2. Shadow walkable edges
            for (int si = 0; si < snap.ShadowQuads.Count; si++)
            {
                SampleWalkableEdges(snap.ShadowQuads[si], -(si + 1), true, spacing, config.minGroundNormalY,
                    halfH, minX, maxX, minY, maxY, level, snap, nodes);
            }

            return nodes;
        }

        private static void SampleWalkableEdges(
            Vector2[] poly,
            int ownerIndex,
            bool isShadow,
            float spacing,
            float minGroundNormalY,
            float halfCapsuleH,
            float minX, float maxX, float minY, float maxY,
            LevelData level,
            StateSnapshot snap,
            List<SurfaceNode> outNodes)
        {
            int n = poly.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % n];
                Vector2 edge = b - a;
                float len = edge.magnitude;
                if (len < 0.08f) continue;

                // Outward normal for CCW polygon
                Vector2 normal = new Vector2(edge.y, -edge.x) / len;
                if (normal.y < minGroundNormalY) continue;

                // Skip degenerate/far off-screen edges
                if (!ClipSegmentToRect(ref a, ref b, minX, maxX, minY, maxY))
                {
                    continue;
                }

                float clippedLen = Vector2.Distance(a, b);
                if (clippedLen < 0.06f) continue;

                int samples = Mathf.Max(2, Mathf.CeilToInt(clippedLen / spacing) + 1);
                for (int s = 0; s < samples; s++)
                {
                    float t = samples == 1 ? 0.5f : Mathf.Lerp(0.03f, 0.97f, (float)s / (samples - 1));
                    Vector2 foot = Vector2.Lerp(a, b, t);
                    Vector2 center = foot + new Vector2(0f, halfCapsuleH + 0.02f);
                    Vector2 lower = foot + new Vector2(0f, halfCapsuleH * 0.42f);

                    // Reject if player standing here would overlap a solid block or shadow interior
                    if (IsBlocked(center, snap, ownerIndex, 0.06f) || IsBlocked(lower, snap, ownerIndex, 0.08f))
                    {
                        continue;
                    }

                    bool deadly = IsPointInLitHazard(foot, level, snap) || IsPointInLitHazard(center, level, snap);
                    bool isGoal = IsGoalFoot(foot, center, level.goalPosition);

                    outNodes.Add(new SurfaceNode
                    {
                        FootPos = foot,
                        CenterPos = center,
                        Normal = normal,
                        IsShadow = isShadow,
                        OwnerPolyIndex = ownerIndex,
                        IsDeadly = deadly,
                        IsGoal = isGoal
                    });
                }
            }
        }

        private static bool IsBlocked(Vector2 pt, StateSnapshot snap, int excludeOwner, float inwardMargin)
        {
            for (int i = 0; i < snap.BlockParts.Count; i++)
            {
                if (excludeOwner == i) continue;
                if (ShadowGeometry.PointInConvexPolygon(pt, snap.BlockParts[i], inwardMargin))
                {
                    return true;
                }
            }

            for (int i = 0; i < snap.ShadowQuads.Count; i++)
            {
                if (excludeOwner == -(i + 1)) continue;
                if (ShadowGeometry.PointInConvexPolygon(pt, snap.ShadowQuads[i], inwardMargin))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsLineClear(Vector2 a, Vector2 b, LevelData level, StateSnapshot snap, int ownerA, int ownerB)
        {
            Vector2 mid = (a + b) * 0.5f;
            if (IsBlocked(mid, snap, -99999, 0.08f))
            {
                return false;
            }
            return !IsPointInLitHazard(mid, level, snap);
        }

        private static bool IsArcClear(Vector2 a, Vector2 b, float apexLift, LevelData level, StateSnapshot snap, int ownerA, int ownerB)
        {
            const int samples = 5;
            for (int i = 1; i < samples; i++)
            {
                float t = (float)i / samples;
                Vector2 p = Vector2.Lerp(a, b, t);
                p.y += 4f * t * (1f - t) * apexLift;

                if (ShadowGeometry.IsPointInsideAny(p, snap.BlockParts, 0.09f))
                {
                    return false;
                }
                if (ShadowGeometry.IsPointInsideAny(p, snap.ShadowQuads, 0.12f))
                {
                    return false;
                }
                if (IsPointInLitHazard(p, level, snap))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsPointInLitHazard(Vector2 pt, LevelData level, StateSnapshot snap)
        {
            if (level.hazards == null || level.hazards.Count == 0) return false;
            for (int i = 0; i < level.hazards.Count; i++)
            {
                if (i < snap.HazardSafe.Count && snap.HazardSafe[i])
                {
                    continue; // Shaded hazard is safe!
                }

                HazardDefinition h = level.hazards[i];
                float hx = h.size.x * 0.5f + 0.12f;
                float hy = h.size.y * 0.5f + 0.12f;
                if (Mathf.Abs(pt.x - h.position.x) <= hx && Mathf.Abs(pt.y - h.position.y) <= hy)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsGoalFoot(Vector2 foot, Vector2 center, Vector2 goalPos)
        {
            float minX = goalPos.x - 0.30f;
            float maxX = goalPos.x + 0.65f;
            float minY = goalPos.y - 0.15f;
            float maxY = goalPos.y + 1.65f;

            bool centerIn = center.x >= minX && center.x <= maxX && center.y >= minY && center.y <= maxY;
            bool footIn = foot.x >= minX && foot.x <= maxX && foot.y >= minY && foot.y <= maxY + 0.1f;
            return centerIn || footIn;
        }

        private static bool ClipSegmentToRect(ref Vector2 a, ref Vector2 b, float minX, float maxX, float minY, float maxY)
        {
            // Liang-Barsky clip
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            float t0 = 0f, t1 = 1f;

            float[] p = { -dx, dx, -dy, dy };
            float[] q = { a.x - minX, maxX - a.x, a.y - minY, maxY - a.y };

            for (int i = 0; i < 4; i++)
            {
                if (Mathf.Abs(p[i]) < 1e-7f)
                {
                    if (q[i] < 0f) return false;
                }
                else
                {
                    float r = q[i] / p[i];
                    if (p[i] < 0f)
                    {
                        if (r > t1) return false;
                        if (r > t0) t0 = r;
                    }
                    else
                    {
                        if (r < t0) return false;
                        if (r < t1) t1 = r;
                    }
                }
            }

            Vector2 newA = a + new Vector2(dx * t0, dy * t0);
            Vector2 newB = a + new Vector2(dx * t1, dy * t1);
            a = newA;
            b = newB;
            return true;
        }

        private static float[] BuildSampleTimes(LevelData level, LevelSolverConfig config)
        {
            float maxPeriod = 0f;
            for (int i = 0; i < level.blocks.Count; i++)
            {
                float p = ShadowGeometry.GetBlockLoopPeriod(level.blocks[i]);
                if (p > maxPeriod) maxPeriod = p;
            }

            if (maxPeriod <= 0.01f)
            {
                return new[] { 0f };
            }

            int count = Mathf.Max(3, config.movingTimeSamples);
            float[] times = new float[count];
            for (int i = 0; i < count; i++)
            {
                times[i] = maxPeriod * ((float)i / count);
            }
            return times;
        }

        private static bool IsLampClearAcrossTimes(Vector2 lamp, List<List<Vector2[]>> polysPerTime, float clearance)
        {
            for (int t = 0; t < polysPerTime.Count; t++)
            {
                if (IsPointWithinClearance(lamp, polysPerTime[t], clearance))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsPointWithinClearance(Vector2 pt, List<Vector2[]> polys, float clearance)
        {
            for (int i = 0; i < polys.Count; i++)
            {
                if (ShadowGeometry.DistancePointToConvexPolygon(pt, polys[i]) < clearance)
                {
                    return true;
                }
            }
            return false;
        }

        private static float MinDistanceToBlocks(Vector2 pt, List<Vector2[]> polys)
        {
            float best = float.MaxValue;
            for (int i = 0; i < polys.Count; i++)
            {
                float d = ShadowGeometry.DistancePointToConvexPolygon(pt, polys[i]);
                if (d < best) best = d;
            }
            return best;
        }

        private static float ComputeDifficultyScore(LevelData level, LevelSolveReport report)
        {
            int shadowBlocks = 0;
            int specialShapes = 0;
            int animatedParts = 0;

            for (int i = 0; i < level.blocks.Count; i++)
            {
                BlockDefinition b = level.blocks[i];
                if (b.castsShadow) shadowBlocks++;
                if (b.shape == BlockShape.Triangle || b.shape == BlockShape.LShape) specialShapes++;
                if (b.isMoving) animatedParts++;
                if (b.isRotating) animatedParts++;
            }

            int hazards = level.hazards != null ? level.hazards.Count : 0;
            float tightnessScore = 22f * Mathf.Log10(1f / Mathf.Max(0.004f, report.SolutionAreaFraction));

            return tightnessScore
                + shadowBlocks * 6f
                + specialShapes * 4f
                + report.RequiredJumps * 5f
                + animatedParts * 10f
                + hazards * 8f
                + (level.hasSecondLamp ? 10f : 0f)
                + report.MinLampMoves * 6f;
        }
    }
}
