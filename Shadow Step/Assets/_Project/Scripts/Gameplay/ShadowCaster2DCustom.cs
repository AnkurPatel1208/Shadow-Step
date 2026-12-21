using System.Collections.Generic;
using UnityEngine;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// Computes a live 2D shadow polygon cast by a convex block (BoxCollider2D or PolygonCollider2D)
    /// away from the lamp. The exact same convex quad drives both a visual Mesh and a solid PolygonCollider2D.
    /// Zero per-frame allocations; updates only when the lamp or block transform moves.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Collider2D))]
    public class ShadowCaster2DCustom : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Primary lamp casting this shadow. Automatically finds one in scene if left empty.")]
        [SerializeField] private LampController lamp;

        [Tooltip("Optional second lamp for Worlds 6, 9, and 10.")]
        [SerializeField] private LampController secondLamp;

        [Tooltip("Child object holding the primary shadow MeshFilter, MeshRenderer, and PolygonCollider2D. " +
                 "Auto-created at runtime if left empty.")]
        [SerializeField] private GameObject shadowObject;

        [Tooltip("Material used for the shadow mesh (used only if shadowObject is auto-created).")]
        [SerializeField] private Material shadowMaterial;

        [Header("Shadow Settings")]
        [Tooltip("How far the shadow rays extend beyond the silhouette corners (world units).")]
        [SerializeField, Min(5f)] private float shadowLength = 32f;

        [Tooltip("Layer name assigned to the shadow collider if auto-created.")]
        [SerializeField] private string shadowLayerName = "Shadow";

        [Tooltip("Sorting layer name for the shadow mesh if auto-created.")]
        [SerializeField] private string shadowSortingLayerName = "Shadow";

        [SerializeField] private int shadowSortingOrder = 0;

        private sealed class ShadowSurfaceSlot
        {
            public GameObject GameObject;
            public Transform Transform;
            public MeshFilter MeshFilter;
            public MeshRenderer MeshRenderer;
            public PolygonCollider2D Collider;
            public Mesh Mesh;
            public bool Active;
            public Vector2 LastLampPos;
            public Matrix4x4 LastBlockMatrix;
            public bool HasValidState;
            public Vector2 DebugSilA;
            public Vector2 DebugSilB;
            public Vector2 DebugFarA;
            public Vector2 DebugFarB;
        }

        // Cached block & shadow slots (slot 0 = primary lamp, slot 1 = optional 2nd lamp)
        private Collider2D _sourceCollider;
        private BoxCollider2D _boxCollider;
        private PolygonCollider2D _polySourceCollider;
        private ShadowSurfaceSlot _primarySlot;
        private ShadowSurfaceSlot _secondarySlot;

        // Pre-allocated buffers to keep mobile GC completely clean while dragging
        private readonly List<Vector2> _worldCorners = new List<Vector2>(8);
        private readonly List<bool> _isBackEdge = new List<bool>(8);
        private readonly Vector2[] _worldQuad = new Vector2[4];
        private readonly Vector3[] _quadVertices = new Vector3[4];
        private readonly Vector2[] _quadColliderPoints = new Vector2[4];
        private readonly Vector2[] _quadUvs =
        {
            new Vector2(0f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
            new Vector2(1f, 0f)
        };
        private readonly int[] _trianglesCCW = { 0, 2, 1, 0, 3, 2 };
        private readonly int[] _trianglesCW = { 0, 1, 2, 0, 2, 3 };

        private void Awake()
        {
            _sourceCollider = GetComponent<Collider2D>();
            _boxCollider = _sourceCollider as BoxCollider2D;
            _polySourceCollider = _sourceCollider as PolygonCollider2D;

            if (lamp == null)
            {
                lamp = FindAnyObjectByType<LampController>();
            }

            _primarySlot = CreateOrBindSlot(shadowObject, "ShadowSurface");
            if (secondLamp != null)
            {
                _secondarySlot = CreateOrBindSlot(null, "ShadowSurface_2");
            }
        }

        private void OnEnable()
        {
            HookLampEvents();
            InvalidateAndRebuild();
        }

        private void OnDisable()
        {
            UnhookLampEvents();
        }

        private void OnDestroy()
        {
            if (_primarySlot != null && _primarySlot.Mesh != null) Destroy(_primarySlot.Mesh);
            if (_secondarySlot != null && _secondarySlot.Mesh != null) Destroy(_secondarySlot.Mesh);
        }

        private void LateUpdate()
        {
            if (lamp == null)
            {
                lamp = FindAnyObjectByType<LampController>();
                if (lamp != null && isActiveAndEnabled)
                {
                    lamp.PositionChanged += OnLampPositionChanged;
                }
            }

            RebuildSlotIfDirty(_primarySlot, lamp, force: false);
            if (secondLamp != null)
            {
                if (_secondarySlot == null)
                {
                    _secondarySlot = CreateOrBindSlot(null, "ShadowSurface_2");
                }
                RebuildSlotIfDirty(_secondarySlot, secondLamp, force: false);
            }
            else if (_secondarySlot != null)
            {
                ClearSlot(_secondarySlot);
            }
        }

        /// <summary>
        /// Allows LevelManager to inject the scene lamp right after instantiating a block prefab.
        /// </summary>
        public void SetLamp(LampController newLamp)
        {
            SetLamps(newLamp, secondLamp);
        }

        /// <summary>
        /// Injects primary and optional secondary lamp (used for 2-lamp worlds 6, 9, and 10).
        /// </summary>
        public void SetLamps(LampController primary, LampController secondary)
        {
            UnhookLampEvents();
            lamp = primary;
            secondLamp = secondary;

            if (secondLamp != null && _secondarySlot == null)
            {
                _secondarySlot = CreateOrBindSlot(null, "ShadowSurface_2");
            }
            else if (secondLamp == null && _secondarySlot != null)
            {
                ClearSlot(_secondarySlot);
            }

            if (isActiveAndEnabled)
            {
                HookLampEvents();
            }

            InvalidateAndRebuild();
        }

        /// <summary>
        /// Forces an immediate recomputation of all active shadow meshes and colliders.
        /// </summary>
        public void ForceRebuild()
        {
            InvalidateAndRebuild();
        }

        private void HookLampEvents()
        {
            if (lamp != null) lamp.PositionChanged += OnLampPositionChanged;
            if (secondLamp != null) secondLamp.PositionChanged += OnLampPositionChanged;
        }

        private void UnhookLampEvents()
        {
            if (lamp != null) lamp.PositionChanged -= OnLampPositionChanged;
            if (secondLamp != null) secondLamp.PositionChanged -= OnLampPositionChanged;
        }

        private void InvalidateAndRebuild()
        {
            if (_primarySlot != null)
            {
                _primarySlot.HasValidState = false;
                RebuildSlotIfDirty(_primarySlot, lamp, force: true);
            }
            if (_secondarySlot != null)
            {
                _secondarySlot.HasValidState = false;
                RebuildSlotIfDirty(_secondarySlot, secondLamp, force: true);
            }
        }

        private void OnLampPositionChanged(Vector2 _)
        {
            RebuildSlotIfDirty(_primarySlot, lamp, force: false);
            if (_secondarySlot != null && secondLamp != null)
            {
                RebuildSlotIfDirty(_secondarySlot, secondLamp, force: false);
            }
        }

        private ShadowSurfaceSlot CreateOrBindSlot(GameObject existingObj, string childName)
        {
            GameObject go = existingObj;
            if (go == null)
            {
                Transform found = transform.Find(childName);
                if (found != null)
                {
                    go = found.gameObject;
                }
                else
                {
                    go = new GameObject(childName);
                    go.transform.SetParent(transform, worldPositionStays: false);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;
                    go.transform.localScale = Vector3.one;

                    int layer = LayerMask.NameToLayer(shadowLayerName);
                    if (layer >= 0) go.layer = layer;
                }
            }

            if (childName == "ShadowSurface")
            {
                shadowObject = go;
            }

            MeshFilter mf = go.GetComponent<MeshFilter>();
            if (mf == null) mf = go.AddComponent<MeshFilter>();

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr == null) mr = go.AddComponent<MeshRenderer>();

            if (shadowMaterial != null) mr.sharedMaterial = shadowMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            if (!string.IsNullOrEmpty(shadowSortingLayerName) &&
                (shadowSortingLayerName == "Default" || SortingLayer.NameToID(shadowSortingLayerName) != 0))
            {
                mr.sortingLayerName = shadowSortingLayerName;
            }
            mr.sortingOrder = shadowSortingOrder;

            PolygonCollider2D poly = go.GetComponent<PolygonCollider2D>();
            if (poly == null) poly = go.AddComponent<PolygonCollider2D>();
            poly.isTrigger = false;

            Mesh mesh = new Mesh { name = $"{name}_{childName}Mesh" };
            mesh.MarkDynamic();
            mf.sharedMesh = mesh;

            return new ShadowSurfaceSlot
            {
                GameObject = go,
                Transform = go.transform,
                MeshFilter = mf,
                MeshRenderer = mr,
                Collider = poly,
                Mesh = mesh
            };
        }

        private void RebuildSlotIfDirty(ShadowSurfaceSlot slot, LampController sourceLamp, bool force)
        {
            if (slot == null || sourceLamp == null || slot.Transform == null || _sourceCollider == null)
            {
                if (slot != null) ClearSlot(slot);
                return;
            }

            Vector2 lampPos = sourceLamp.Position;
            Matrix4x4 blockMatrix = transform.localToWorldMatrix;

            if (!force && slot.HasValidState)
            {
                bool lampMoved = (lampPos - slot.LastLampPos).sqrMagnitude > 1e-8f;
                bool blockMoved = blockMatrix != slot.LastBlockMatrix;
                if (!lampMoved && !blockMoved)
                {
                    return;
                }
            }

            slot.LastLampPos = lampPos;
            slot.LastBlockMatrix = blockMatrix;
            slot.HasValidState = true;

            RebuildSlotShadow(slot, lampPos);
        }

        private void RebuildSlotShadow(ShadowSurfaceSlot slot, Vector2 lampPos)
        {
            if (!TryGetWorldCornersCCW(_worldCorners))
            {
                ClearSlot(slot);
                return;
            }

            if (!ShadowGeometry.ComputeShadowQuad(lampPos, _worldCorners, shadowLength, _isBackEdge, _worldQuad))
            {
                ClearSlot(slot);
                return;
            }

            Vector2 silA = _worldQuad[0];
            Vector2 farA = _worldQuad[1];
            Vector2 farB = _worldQuad[2];
            Vector2 silB = _worldQuad[3];

            slot.DebugSilA = silA;
            slot.DebugSilB = silB;
            slot.DebugFarA = farA;
            slot.DebugFarB = farB;

            Vector3 local0 = slot.Transform.InverseTransformPoint(new Vector3(silA.x, silA.y, 0f));
            Vector3 local1 = slot.Transform.InverseTransformPoint(new Vector3(farA.x, farA.y, 0f));
            Vector3 local2 = slot.Transform.InverseTransformPoint(new Vector3(farB.x, farB.y, 0f));
            Vector3 local3 = slot.Transform.InverseTransformPoint(new Vector3(silB.x, silB.y, 0f));

            local0.z = 0f;
            local1.z = 0f;
            local2.z = 0f;
            local3.z = 0f;

            _quadVertices[0] = local0;
            _quadVertices[1] = local1;
            _quadVertices[2] = local2;
            _quadVertices[3] = local3;

            _quadColliderPoints[0] = new Vector2(local0.x, local0.y);
            _quadColliderPoints[1] = new Vector2(local1.x, local1.y);
            _quadColliderPoints[2] = new Vector2(local2.x, local2.y);
            _quadColliderPoints[3] = new Vector2(local3.x, local3.y);

            float signedArea2 = ShadowGeometry.ComputeSignedArea2(_quadColliderPoints);
            if (Mathf.Abs(signedArea2) < 1e-6f)
            {
                ClearSlot(slot);
                return;
            }

            slot.Mesh.Clear();
            slot.Mesh.vertices = _quadVertices;
            slot.Mesh.uv = _quadUvs;
            slot.Mesh.triangles = signedArea2 > 0f ? _trianglesCCW : _trianglesCW;
            slot.Mesh.RecalculateBounds();

            slot.Collider.pathCount = 1;
            slot.Collider.SetPath(0, _quadColliderPoints);

            if (!slot.Active)
            {
                slot.Active = true;
                slot.MeshRenderer.enabled = true;
                slot.Collider.enabled = true;
            }
        }

        private bool TryGetWorldCornersCCW(List<Vector2> outCorners)
        {
            outCorners.Clear();

            if (_boxCollider != null)
            {
                Vector2 half = _boxCollider.size * 0.5f;
                Vector2 offset = _boxCollider.offset;

                outCorners.Add(transform.TransformPoint(offset + new Vector2(-half.x, -half.y)));
                outCorners.Add(transform.TransformPoint(offset + new Vector2(half.x, -half.y)));
                outCorners.Add(transform.TransformPoint(offset + new Vector2(half.x, half.y)));
                outCorners.Add(transform.TransformPoint(offset + new Vector2(-half.x, half.y)));
            }
            else if (_polySourceCollider != null && _polySourceCollider.pathCount > 0)
            {
                Vector2[] localPath = _polySourceCollider.GetPath(0);
                if (localPath.Length < 3)
                {
                    return false;
                }

                Vector2 offset = _polySourceCollider.offset;
                for (int i = 0; i < localPath.Length; i++)
                {
                    outCorners.Add(transform.TransformPoint(localPath[i] + offset));
                }
            }
            else
            {
                Bounds b = _sourceCollider.bounds;
                if (b.size.sqrMagnitude < 1e-6f)
                {
                    return false;
                }

                outCorners.Add(new Vector2(b.min.x, b.min.y));
                outCorners.Add(new Vector2(b.max.x, b.min.y));
                outCorners.Add(new Vector2(b.max.x, b.max.y));
                outCorners.Add(new Vector2(b.min.x, b.max.y));
            }

            if (outCorners.Count < 3)
            {
                return false;
            }

            ShadowGeometry.EnsureCCW(outCorners);
            return true;
        }

        private static void ClearSlot(ShadowSurfaceSlot slot)
        {
            slot.Active = false;
            if (slot.MeshRenderer != null) slot.MeshRenderer.enabled = false;
            if (slot.Collider != null) slot.Collider.enabled = false;
        }

        private void OnDrawGizmosSelected()
        {
            if (_primarySlot != null && _primarySlot.Active)
            {
                Gizmos.color = new Color(0.169f, 0.165f, 0.353f, 0.9f);
                Gizmos.DrawLine(_primarySlot.DebugSilA, _primarySlot.DebugFarA);
                Gizmos.DrawLine(_primarySlot.DebugSilB, _primarySlot.DebugFarB);
                Gizmos.DrawLine(_primarySlot.DebugSilA, _primarySlot.DebugSilB);

                Gizmos.color = new Color(1f, 0.824f, 0.247f, 1f);
                Gizmos.DrawSphere(_primarySlot.DebugSilA, 0.08f);
                Gizmos.DrawSphere(_primarySlot.DebugSilB, 0.08f);
            }
        }
    }
}
