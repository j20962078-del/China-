using UnityEngine;

namespace ChinaFishing
{
    // День/ночь для локации «Рыбацкая слобода Цимла».
    // Если в сцене есть Atmosphere (основная система игры) — время берётся у неё, а этот скрипт только включает фонари.
    // Если Atmosphere нет — работает сам: солнце, луна, ambient, туман. Градиенты и кривые по умолчанию создаются в коде.
    public class DayNightCycle : MonoBehaviour
    {
        [Header("Время")]
        [Range(0f, 24f)] public float currentTime = 14f;
        public float realSecondsPerDay = 1200f;
        public bool followAtmosphere = true;

        [Header("Солнце")]
        public Light sunLight;
        public Gradient sunColor;
        public AnimationCurve sunIntensity;

        [Header("Луна")]
        public Light moonLight;
        public Gradient moonColor;
        public AnimationCurve moonIntensity;

        [Header("Окружающий свет и туман")]
        public Gradient ambientColor;
        public AnimationCurve fogDensityCurve;
        public bool controlFog = true;

        [Header("Фонари")]
        public Lantern[] lanterns;
        public float nightStart = 20.2f;
        public float nightEnd = 5.8f;

        float timeSpeed;
        bool Standalone { get { return !(followAtmosphere && Atmosphere.I != null); } }

        void Reset() { FillDefaults(); }

        void Awake() { FillDefaults(); }

        void Start()
        {
            timeSpeed = 24f / Mathf.Max(1f, realSecondsPerDay);
            if (controlFog && Standalone) RenderSettings.fog = true;
        }

        void Update()
        {
            if (Atmosphere.I != null && followAtmosphere)
                currentTime = Atmosphere.I.hour;
            else
            {
                currentTime = Mathf.Repeat(currentTime + Time.deltaTime * timeSpeed, 24f);
                float t = currentTime / 24f;
                UpdateSun(t);
                UpdateMoon(t);
                UpdateAmbientAndFog(t);
            }
            UpdateLanterns();
        }

        void UpdateSun(float t)
        {
            if (sunLight == null) return;
            float sunAngle = t * 360f - 90f;
            sunLight.transform.rotation = Quaternion.Euler(sunAngle, 165f, 0f);
            sunLight.color = sunColor.Evaluate(t);
            sunLight.intensity = sunIntensity.Evaluate(t);
            sunLight.enabled = sunLight.intensity > 0.04f;
        }

        void UpdateMoon(float t)
        {
            if (moonLight == null) return;
            moonLight.color = moonColor.Evaluate(t);
            moonLight.intensity = moonIntensity.Evaluate(t);
            moonLight.enabled = moonLight.intensity > 0.05f;
        }

        void UpdateAmbientAndFog(float t)
        {
            RenderSettings.ambientLight = ambientColor.Evaluate(t);
            if (controlFog) RenderSettings.fogDensity = fogDensityCurve.Evaluate(t);
        }

        public bool IsNight { get { return currentTime >= nightStart || currentTime < nightEnd; } }

        void UpdateLanterns()
        {
            bool night = IsNight;
            if (lanterns == null) return;
            for (int i = 0; i < lanterns.Length; i++)
                if (lanterns[i] != null) lanterns[i].SetNight(night);
        }

        public void SetTime(float hour)
        {
            currentTime = Mathf.Clamp(hour, 0f, 24f);
            if (Atmosphere.I != null && followAtmosphere) Atmosphere.I.SetHour(currentTime);
        }

        // ---------- значения по умолчанию (чтобы не настраивать в инспекторе) ----------
        void FillDefaults()
        {
            if (sunColor == null || sunColor.colorKeys.Length < 2)
                sunColor = MakeGradient(
                    new[] { 0f, 0.25f, 0.5f, 0.78f, 1f },
                    new[] { new Color(1f, 0.6f, 0.4f), new Color(1f, 0.7f, 0.5f), new Color(1f, 0.96f, 0.88f), new Color(1f, 0.55f, 0.3f), new Color(1f, 0.6f, 0.4f) });
            if (sunIntensity == null || sunIntensity.length == 0)
                sunIntensity = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.25f, 0.6f), new Keyframe(0.5f, 1.25f), new Keyframe(0.8f, 0.5f), new Keyframe(0.86f, 0f), new Keyframe(1f, 0f));
            if (moonColor == null || moonColor.colorKeys.Length < 2)
                moonColor = MakeGradient(new[] { 0f, 1f }, new[] { new Color(0.6f, 0.7f, 1f), new Color(0.6f, 0.7f, 1f) });
            if (moonIntensity == null || moonIntensity.length == 0)
                moonIntensity = new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.22f, 0.35f), new Keyframe(0.28f, 0f), new Keyframe(0.8f, 0f), new Keyframe(0.86f, 0.35f), new Keyframe(1f, 0.35f));
            if (ambientColor == null || ambientColor.colorKeys.Length < 2)
                ambientColor = MakeGradient(
                    new[] { 0f, 0.25f, 0.5f, 0.78f, 1f },
                    new[] { new Color(0.06f, 0.09f, 0.18f), new Color(0.4f, 0.4f, 0.5f), new Color(0.55f, 0.65f, 0.8f), new Color(0.35f, 0.3f, 0.4f), new Color(0.06f, 0.09f, 0.18f) });
            if (fogDensityCurve == null || fogDensityCurve.length == 0)
                fogDensityCurve = new AnimationCurve(new Keyframe(0f, 0.0045f), new Keyframe(0.25f, 0.0045f), new Keyframe(0.5f, 0.003f), new Keyframe(0.8f, 0.0042f), new Keyframe(1f, 0.0045f));
        }

        static Gradient MakeGradient(float[] times, Color[] colors)
        {
            var g = new Gradient();
            var ck = new GradientColorKey[times.Length];
            for (int i = 0; i < times.Length; i++) ck[i] = new GradientColorKey(colors[i], times[i]);
            g.SetKeys(ck, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }
    }
}
