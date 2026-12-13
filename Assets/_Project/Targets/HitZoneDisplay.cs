using UnityEngine;

namespace PunchAR.Targets
{
    [DisallowMultipleComponent]
    public sealed class HitZoneDisplay : MonoBehaviour
    {
        [SerializeField] private TargetSpawner spawner;
        [SerializeField] private MeshRenderer leftMarker;
        [SerializeField] private MeshRenderer rightMarker;

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private MaterialPropertyBlock properties;
        private Color leftColor;
        private Color rightColor;
        private Color? appliedLeft;
        private Color? appliedRight;

        private void OnEnable()
        {
            properties ??= new MaterialPropertyBlock();
            leftColor = MarkerColor(leftMarker);
            rightColor = MarkerColor(rightMarker);
            appliedLeft = appliedRight = null;
        }

        private void LateUpdate()
        {
            if (spawner == null || spawner.judge == null)
                return;

            float nearZ = spawner.judge.hitZoneNearZ;
            float farZ = spawner.judge.hitZoneFarZ;
            Target left = null;
            Target right = null;
            foreach (var target in Target.Active)
            {
                if (target.Resolved || target.transform.position.z < nearZ)
                    continue;

                // The lowest Z in each lane also wins StrikeJudge's in-zone selection.
                if (target.Hand == StrikeKinds.Left)
                    left = Closer(left, target);
                else if (target.Hand == StrikeKinds.Right)
                    right = Closer(right, target);
            }

            UpdateMarker(leftMarker, -spawner.laneX, nearZ, farZ, left, leftColor, ref appliedLeft);
            UpdateMarker(rightMarker, spawner.laneX, nearZ, farZ, right, rightColor, ref appliedRight);
        }

        private static Target Closer(Target current, Target candidate) =>
            current == null || candidate.transform.position.z < current.transform.position.z ? candidate : current;

        private void UpdateMarker(MeshRenderer marker, float x, float nearZ, float farZ, Target target,
            Color original, ref Color? applied)
        {
            if (marker == null)
                return;

            // The scene uses axis-aligned unit cubes under an unscaled parent.
            Transform markerTransform = marker.transform;
            var position = new Vector3(x, spawner.laneY, (nearZ + farZ) * 0.5f);
            if (markerTransform.position != position)
                markerTransform.position = position;

            Vector3 scale = markerTransform.localScale;
            float depth = Mathf.Max(0f, farZ - nearZ);
            if (scale.z != depth)
            {
                scale.z = depth;
                markerTransform.localScale = scale;
            }

            Color idle = original;
            idle.a *= 0.35f;
            Color tint = idle;
            if (target != null && nearZ <= farZ)
            {
                float z = target.transform.position.z;
                Color gesture = spawner.ColorFor(target.Kind);
                if (z <= farZ)
                {
                    tint = Color.Lerp(gesture, Color.white, 0.4f);
                    tint.a = 0.34f;
                }
                else
                {
                    float distance = target.TryGetComponent(out TargetEffects effects)
                        ? effects.ApproachDistance
                        : TargetEffects.DefaultApproachDistance;
                    if (z - farZ <= distance)
                    {
                        gesture.a = 0.24f;
                        tint = Color.Lerp(idle, gesture, Mathf.InverseLerp(farZ + distance, farZ, z));
                    }
                }
            }

            if (applied.HasValue && applied.Value == tint)
                return;

            ApplyColor(marker, tint);
            applied = tint;
        }

        private static Color MarkerColor(MeshRenderer marker)
        {
            Material material = marker != null ? marker.sharedMaterial : null;
            return material != null && material.HasProperty(BaseColor) ? material.GetColor(BaseColor) : Color.white;
        }

        private void ApplyColor(MeshRenderer marker, Color color)
        {
            marker.GetPropertyBlock(properties);
            properties.SetColor(BaseColor, color);
            marker.SetPropertyBlock(properties);
        }

        private void OnDisable()
        {
            if (leftMarker != null && appliedLeft.HasValue)
                ApplyColor(leftMarker, leftColor);
            if (rightMarker != null && appliedRight.HasValue)
                ApplyColor(rightMarker, rightColor);
        }
    }
}
