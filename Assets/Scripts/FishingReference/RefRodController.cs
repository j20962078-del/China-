using UnityEngine;

namespace ChinaFishing.Reference
{
    public class RefRodController : MonoBehaviour
    {
        public Transform bendBone;
        public float maxBendAngle = 42f;
        public Animator animator;

        float currentBend;

        public void SetBend(float amount)
        {
            currentBend = Mathf.Lerp(currentBend, Mathf.Clamp01(amount), Time.deltaTime * 9f);
            if (bendBone != null) bendBone.localRotation = Quaternion.Euler(currentBend * maxBendAngle, 0f, 0f);
        }

        public void PlayCast() { if (animator != null) animator.SetTrigger("Cast"); }
        public void PlayLift() { if (animator != null) animator.SetTrigger("Lift"); }

        public void ResetBend()
        {
            currentBend = 0f;
            if (bendBone != null) bendBone.localRotation = Quaternion.identity;
        }
    }
}
