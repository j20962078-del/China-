using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ChinaFishing
{
    // Плавная смена Post-Processing день ↔ ночь (URP Volume с Bloom, Color Adjustments, Vignette).
    // Работает только если в проекте включён URP и в Volume-профиле есть эти три эффекта.
    public class DayNightPostProcessing : MonoBehaviour
    {
        [Header("Ссылки")]
        public DayNightCycle dayNightCycle;
        public Volume postProcessVolume;

        [Header("Значения")]
        public float dayBloom = 0.28f;
        public float nightBloom = 0.48f;
        public float dayExposure = 0.25f;
        public float nightExposure = -0.15f;
        public float dayVignette = 0.25f;
        public float nightVignette = 0.38f;

        Bloom bloom;
        ColorAdjustments colorAdjustments;
        Vignette vignette;

        void Start()
        {
            if (postProcessVolume == null || postProcessVolume.profile == null) return;
            postProcessVolume.profile.TryGet(out bloom);
            postProcessVolume.profile.TryGet(out colorAdjustments);
            postProcessVolume.profile.TryGet(out vignette);
        }

        void Update()
        {
            if (dayNightCycle == null || postProcessVolume == null) return;

            float t = dayNightCycle.currentTime;
            float nightFactor = dayNightCycle.IsNight ? 1f : 0f;

            if (t > 19f && t < 21f) nightFactor = Mathf.InverseLerp(19f, 21f, t);
            else if (t > 5f && t < 7f) nightFactor = Mathf.InverseLerp(7f, 5f, t);

            if (bloom != null) bloom.intensity.value = Mathf.Lerp(dayBloom, nightBloom, nightFactor);
            if (colorAdjustments != null) colorAdjustments.postExposure.value = Mathf.Lerp(dayExposure, nightExposure, nightFactor);
            if (vignette != null) vignette.intensity.value = Mathf.Lerp(dayVignette, nightVignette, nightFactor);
        }
    }
}
