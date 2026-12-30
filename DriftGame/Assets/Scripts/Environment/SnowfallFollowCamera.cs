using UnityEngine;

namespace DriftGame.Environment
{
    /// <summary>
    /// Anchors the ambient winter snowfall particle volume ahead of the moving BMW
    /// so snowflakes streak realistically toward the windshield through the headlight cones.
    /// [Requirement #9: Czasteczki]
    /// </summary>
    public sealed class SnowfallFollowCamera : MonoBehaviour
    {
        public Transform target;
        public Rigidbody targetBody;
        public float forwardLeadSeconds = 0.85f;
        public float heightOffset = 7.5f;

        private void LateUpdate()
        {
            if (target == null)
            {
                if (Camera.main != null) target = Camera.main.transform;
                else return;
            }

            Vector3 lead = targetBody != null
                ? Vector3.ClampMagnitude(targetBody.linearVelocity * forwardLeadSeconds, 24f)
                : target.forward * 10f;

            transform.position = target.position + lead + Vector3.up * heightOffset;
        }
    }
}
