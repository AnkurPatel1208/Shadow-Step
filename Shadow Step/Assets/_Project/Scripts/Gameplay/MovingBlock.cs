using ShadowStep.Levels;
using UnityEngine;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// Animates a block along its sliding and/or rotating loop using shared ShadowGeometry math
    /// so runtime motion matches the Editor solver and validator identically.
    /// </summary>
    [DisallowMultipleComponent]
    public class MovingBlock : MonoBehaviour
    {
        private BlockDefinition _definition;
        private float _elapsed;

        public void Configure(BlockDefinition definition)
        {
            _definition = definition;
            _elapsed = 0f;
            ApplyAtTime(0f);
        }

        // Backwards-compatible overload
        public void Configure(Vector2 moveOffset, float speed, float phaseOffset = 0f)
        {
            _definition = new BlockDefinition
            {
                position = transform.position,
                rotationZ = transform.eulerAngles.z,
                isMoving = moveOffset.sqrMagnitude > 1e-6f && speed > 0f,
                moveOffset = moveOffset,
                moveSpeed = speed,
                movePhaseOffset = phaseOffset
            };
            _elapsed = 0f;
        }

        private void Update()
        {
            if (_definition == null || (!_definition.isMoving && !_definition.isRotating))
            {
                return;
            }

            _elapsed += Time.deltaTime;
            ApplyAtTime(_elapsed);
        }

        private void ApplyAtTime(float t)
        {
            ShadowGeometry.EvaluateBlockTransform(_definition, t, out Vector2 pos, out float rotDeg);
            transform.position = new Vector3(pos.x, pos.y, transform.position.z);
            transform.rotation = Quaternion.Euler(0f, 0f, rotDeg);
        }
    }
}
