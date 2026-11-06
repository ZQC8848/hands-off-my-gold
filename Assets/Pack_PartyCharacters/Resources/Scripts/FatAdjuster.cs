using UnityEngine;
namespace CapsuleCharacter.EditorTools
{
    public class FatAdjuster : MonoBehaviour
    {
        [Header("References")]
        public SkinnedMeshRenderer mesh;
        public Transform shoulderLeft;
        public Transform shoulderRight;

        [Header("Settings")]
        public int fatBlendshapeIndex = 0;
        public float shoulderOffset = 0.015f;

        private Vector3 baseLeft;
        private Vector3 baseRight;

        void Start()
        {
            if (shoulderLeft != null) baseLeft = shoulderLeft.localPosition;
            if (shoulderRight != null) baseRight = shoulderRight.localPosition;
        }

        void Update()
        {
            if (mesh == null || shoulderLeft == null || shoulderRight == null)
                return;

            // Get current blendshape weight
            float fat = mesh.GetBlendShapeWeight(fatBlendshapeIndex) / 100f;

            // Apply offset
            shoulderLeft.localPosition = baseLeft + Vector3.left * fat * shoulderOffset;
            shoulderRight.localPosition = baseRight + Vector3.right * fat * shoulderOffset;

            // Debug info
            Debug.Log($"[FatAdjuster] Fat: {fat:F2}, LeftPos: {shoulderLeft.localPosition}, RightPos: {shoulderRight.localPosition}");
        }
    }
}
