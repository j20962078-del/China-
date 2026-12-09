using UnityEngine;

namespace ChinaFishing
{
    // Фонарь: ночью включает точечный свет и свечение материала.
    public class Lantern : MonoBehaviour
    {
        public Light pointLight;
        public Renderer emissionRenderer;
        public Color nightEmissionColor = new Color(1f, 0.72f, 0.35f);
        public float emissionIntensity = 3.8f;

        Material emissionMat;
        bool? lastState;

        void Start()
        {
            if (emissionRenderer != null)
            {
                emissionMat = emissionRenderer.material;
                emissionMat.EnableKeyword("_EMISSION");
            }
        }

        public void SetNight(bool isNight)
        {
            if (lastState.HasValue && lastState.Value == isNight) return;   // не трогаем материал каждый кадр
            lastState = isNight;

            if (pointLight != null) pointLight.enabled = isNight;
            if (emissionMat != null)
                emissionMat.SetColor("_EmissionColor", isNight ? nightEmissionColor * emissionIntensity : Color.black);
        }
    }
}
