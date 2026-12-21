using System.Collections.Generic;
using ShadowStep.Levels;
using UnityEngine;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// Pure-C# 2D convex geometry, shadow ray projection, and animated block transform helpers.
    /// Shared as the single source of truth between runtime ShadowCaster2DCustom,
    /// the Editor level solver, the level generator, and the hint validator.
    /// </summary>
    public static class ShadowGeometry
    {
        /// <summary>
        /// Ensures vertices are ordered counter-clockwise (CCW) in XY.
        /// </summary>
        public static void EnsureCCW(List<Vector2> pts)
        {
            if (pts != null && pts.Count >= 3 && ComputeSignedArea2(pts) < 0f)
            {
                pts.Reverse();
            }
        }

        public static float ComputeSignedArea2(IReadOnlyList<Vector2> pts)
        {
            float sum = 0f;
            int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[(i + 1) % n];
                sum += a.x * b.y - b.x * a.y;
            }
            return sum;
        }

        public static float ComputeSignedArea2(Vector2[] pts)
        {
            float sum = 0f;
            int n = pts.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[(i + 1) % n];
                sum += a.x * b.y - b.x * a.y;
            }
            return sum;
        }

        /// <summary>
        /// Computes the strictly convex 4-vertex shadow quad [silA, farA, farB, silB]
        /// cast by a CCW convex polygon away from lampPos.
        /// Returns false if the lamp is inside the polygon or geometry is degenerate.
        /// </summary>
        public static bool ComputeShadowQuad(
            Vector2 lampPos,
            IReadOnlyList<Vector2> worldCornersCCW,
            float shadowLength,
            List<bool> scratchIsBack,
            Vector2[] outQuad)
        {
            int count = worldCornersCCW.Count;
            if (count < 3 || outQuad == null || outQuad.Length < 4)
            {
                return false;
            }

            scratchIsBack.Clear();
            int backCount = 0;

            for (int i = 0; i < count; i++)
            {
                Vector2 a = worldCornersCCW[i];
                Vector2 b = worldCornersCCW[(i + 1) % count];
                Vector2 edge = b - a;

                // For a CCW polygon, rotating the edge direction 90 deg CW gives the outward normal.
                Vector2 outwardNormal = new Vector2(edge.y, -edge.x);
                bool isBack = Vector2.Dot(outwardNormal, lampPos - a) <= 0f;
                scratchIsBack.Add(isBack);
                if (isBack)
                {
                    backCount++;
                }
            }

            if (backCount == 0 || backCount == count)
            {
                return false;
            }

            int startEdge = -1;
            for (int i = 0; i < count; i++)
            {
                int prev = (i - 1 + count) % count;
                if (!scratchIsBack[prev] && scratchIsBack[i])
                {
                    startEdge = i;
                    break;
                }
            }

            if (startEdge < 0)
            {
                return false;
            }

            int endEdge = startEdge;
            for (int step = 1; step < count; step++)
            {
                int next = (startEdge + step) % count;
                if (!scratchIsBack[next])
                {
                    break;
                }
                endEdge = next;
            }

            Vector2 silA = worldCornersCCW[startEdge];
            Vector2 silB = worldCornersCCW[(endEdge + 1) % count];

            Vector2 dirA = silA - lampPos;
            Vector2 dirB = silB - lampPos;
            if (dirA.sqrMagnitude < 1e-8f || dirB.sqrMagnitude < 1e-8f)
            {
                return false;
            }

            dirA.Normalize();
            dirB.Normalize();

            outQuad[0] = silA;
            outQuad[1] = silA + dirA * shadowLength;
            outQuad[2] = silB + dirB * shadowLength;
            outQuad[3] = silB;

            return Mathf.Abs(ComputeSignedArea2(outQuad)) >= 1e-6f;
        }

        /// <summary>
        /// Evaluates a BlockDefinition's animated world position and rotation at timeSeconds.
        /// Shared by MovingBlock/RotatingBlock runtime scripts, Solver, and Validator.
        /// </summary>
        public static void EvaluateBlockTransform(
            BlockDefinition def,
            float timeSeconds,
            out Vector2 worldPos,
            out float worldRotDeg)
        {
            worldPos = def.position;
            if (def.isMoving && def.moveOffset.sqrMagnitude > 1e-6f && def.moveSpeed > 0f)
            {
                float t = (Mathf.Sin(timeSeconds * def.moveSpeed + def.movePhaseOffset) + 1f) * 0.5f;
                worldPos += def.moveOffset * t;
            }

            worldRotDeg = def.rotationZ;
            if (def.isRotating)
            {
                if (def.rotateAmplitudeDeg > 0.01f)
                {
                    float osc = Mathf.Sin(timeSeconds * def.rotateSpeedRad + def.rotatePhaseOffset);
                    worldRotDeg += osc * def.rotateAmplitudeDeg;
                }
                else
                {
                    worldRotDeg += timeSeconds * def.rotateSpeedDeg + def.rotatePhaseOffset * Mathf.Rad2Deg;
                }
            }
        }

        /// <summary>
        /// Estimates one full loop duration (seconds) for a block's moving/rotating motion.
        /// </summary>
        public static float GetBlockLoopPeriod(BlockDefinition def)
        {
            float movePeriod = (def.isMoving && def.moveSpeed > 0.01f)
                ? (2f * Mathf.PI / def.moveSpeed)
                : 0f;

            float rotPeriod = 0f;
            if (def.isRotating)
            {
                if (def.rotateAmplitudeDeg > 0.01f && def.rotateSpeedRad > 0.01f)
                {
                    rotPeriod = 2f * Mathf.PI / def.rotateSpeedRad;
                }
                else if (Mathf.Abs(def.rotateSpeedDeg) > 0.1f)
                {
                    rotPeriod = 360f / Mathf.Abs(def.rotateSpeedDeg);
                }
            }

            return Mathf.Max(movePeriod, rotPeriod);
        }

        /// <summary>
        /// Decomposes a BlockDefinition at timeSeconds into 1 convex polygon (Rectangle, Triangle)
        /// or 2 convex rectangles (LShape), all guaranteed strictly CCW in world space.
        /// </summary>
        public static void AppendBlockWorldConvexParts(
            BlockDefinition def,
            float timeSeconds,
            List<Vector2[]> outParts)
        {
            EvaluateBlockTransform(def, timeSeconds, out Vector2 pos, out float rotDeg);
            float rad = rotDeg * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);

            Vector2 ToWorld(Vector2 local)
            {
                return new Vector2(
                    pos.x + local.x * cos - local.y * sin,
                    pos.y + local.x * sin + local.y * cos
                );
            }

            float hx = def.size.x * 0.5f;
            float hy = def.size.y * 0.5f;

            switch (def.shape)
            {
                case BlockShape.Triangle:
                    outParts.Add(new[]
                    {
                        ToWorld(new Vector2(-hx, -hy)),
                        ToWorld(new Vector2(hx, -hy)),
                        ToWorld(new Vector2(0f, hy))
                    });
                    break;

                case BlockShape.LShape:
                {
                    // Decompose into 2 clean non-overlapping convex rectangles:
                    // vertical stem on the left + horizontal foot on the bottom-right.
                    float thick = Mathf.Clamp(Mathf.Min(def.size.x, def.size.y) * 0.38f, 0.35f, Mathf.Min(hx, hy) * 1.1f);
                    float leftX = -hx;
                    float rightX = hx;
                    float botY = -hy;
                    float topY = hy;

                    // Vertical leg
                    outParts.Add(new[]
                    {
                        ToWorld(new Vector2(leftX, botY)),
                        ToWorld(new Vector2(leftX + thick, botY)),
                        ToWorld(new Vector2(leftX + thick, topY)),
                        ToWorld(new Vector2(leftX, topY))
                    });

                    // Horizontal foot (extends right from the vertical leg)
                    if (rightX > leftX + thick + 0.05f)
                    {
                        outParts.Add(new[]
                        {
                            ToWorld(new Vector2(leftX + thick, botY)),
                            ToWorld(new Vector2(rightX, botY)),
                            ToWorld(new Vector2(rightX, botY + thick)),
                            ToWorld(new Vector2(leftX + thick, botY + thick))
                        });
                    }
                    break;
                }

                default: // Rectangle
                    outParts.Add(new[]
                    {
                        ToWorld(new Vector2(-hx, -hy)),
                        ToWorld(new Vector2(hx, -hy)),
                        ToWorld(new Vector2(hx, hy)),
                        ToWorld(new Vector2(-hx, hy))
                    });
                    break;
            }
        }

        public static bool PointInConvexPolygon(Vector2 pt, IReadOnlyList<Vector2> ccwPoly, float margin = 0f)
        {
            int n = ccwPoly.Count;
            if (n < 3) return false;

            for (int i = 0; i < n; i++)
            {
                Vector2 a = ccwPoly[i];
                Vector2 b = ccwPoly[(i + 1) % n];
                Vector2 edge = b - a;
                float len = edge.magnitude;
                if (len < 1e-6f) continue;

                // Left-hand normal for CCW points inward; cross > 0 means inside.
                float signedDist = (edge.x * (pt.y - a.y) - edge.y * (pt.x - a.x)) / len;
                if (signedDist < margin)
                {
                    return false;
                }
            }
            return true;
        }

        public static float DistancePointToConvexPolygon(Vector2 pt, IReadOnlyList<Vector2> ccwPoly)
        {
            if (PointInConvexPolygon(pt, ccwPoly, 0f))
            {
                return 0f;
            }

            float minDist = float.MaxValue;
            int n = ccwPoly.Count;
            for (int i = 0; i < n; i++)
            {
                float d = DistancePointToSegment(pt, ccwPoly[i], ccwPoly[(i + 1) % n]);
                if (d < minDist) minDist = d;
            }
            return minDist;
        }

        public static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            if (l2 < 1e-8f) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
            return Vector2.Distance(p, a + ab * t);
        }

        public static bool IsPointInsideAny(Vector2 pt, IReadOnlyList<Vector2[]> polys, float inwardMargin = 0f)
        {
            for (int i = 0; i < polys.Count; i++)
            {
                if (PointInConvexPolygon(pt, polys[i], inwardMargin))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool SegmentsIntersect(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2)
        {
            float d1 = Cross(b2 - b1, a1 - b1);
            float d2 = Cross(b2 - b1, a2 - b1);
            float d3 = Cross(a2 - a1, b1 - a1);
            float d4 = Cross(a2 - a1, b2 - a1);

            if (((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
                ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f)))
            {
                return true;
            }

            return false;
        }

        public static bool SegmentOverlapsConvexPolygon(Vector2 sA, Vector2 sB, IReadOnlyList<Vector2> ccwPoly, float inwardMargin = 0.02f)
        {
            if (PointInConvexPolygon(sA, ccwPoly, inwardMargin) || PointInConvexPolygon(sB, ccwPoly, inwardMargin))
            {
                return true;
            }

            int n = ccwPoly.Count;
            for (int i = 0; i < n; i++)
            {
                if (SegmentsIntersect(sA, sB, ccwPoly[i], ccwPoly[(i + 1) % n]))
                {
                    return true;
                }
            }

            Vector2 mid = (sA + sB) * 0.5f;
            return PointInConvexPolygon(mid, ccwPoly, inwardMargin);
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
