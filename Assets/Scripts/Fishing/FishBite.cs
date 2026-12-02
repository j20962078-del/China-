using UnityEngine;

namespace ChinaFishing
{
    // Логика поклёвки: пружина, которая гнёт вершинку удилища (RodBend) — лёгкие клевки, резкий загиб при подсечке и рывки рыбы.
    // Параметры пружины и рывков зависят от стиля ловли (Configure).
    public class FishBite : MonoBehaviour
    {
        public RodBend rod;
        public float maxFishWeight = 25f;   // кг, при таком весе изгиб максимальный
        public float spring = 52f;
        public float damping = 8.5f;
        public float jerk = 0.42f;          // сила рывков рыбы
        public float jerkSpeed = 3.4f;
        public float nibbleForce = 2.8f;    // сила лёгкого клевка

        public float extraBend;             // дополнительный изгиб (подъём удилища при вываживании), 0..1
        float pos, vel, fishPower, seed, nibbleTimer;
        bool hooked;

        public void Configure(FishingStyle st)
        {
            switch (st)
            {
                case FishingStyle.Feeder:   spring = 58f; damping = 9.2f; jerk = 0.48f; jerkSpeed = 2.9f; nibbleForce = 3.4f; break;
                case FishingStyle.Float:    spring = 48f; damping = 7.8f; jerk = 0.33f; jerkSpeed = 3.8f; nibbleForce = 2.2f; break;
                case FishingStyle.Spinning: spring = 62f; damping = 8.0f; jerk = 0.55f; jerkSpeed = 4.2f; nibbleForce = 3.8f; break;
                default:                    spring = 52f; damping = 8.5f; jerk = 0.42f; jerkSpeed = 3.4f; nibbleForce = 2.8f; break;
            }
        }

        // лёгкий клевок до подсечки
        public void Nibble(float strength = 1f)
        {
            vel += nibbleForce * strength;
            nibbleTimer = 0.35f + Random.Range(0f, 0.25f);
        }

        // подсечка: рыба села на крючок
        public void Hook(float weightKg)
        {
            hooked = true;
            fishPower = Mathf.Clamp01(weightKg / maxFishWeight);
            seed = Random.value * 100f;
            vel += Mathf.Lerp(3.2f, 6.5f, fishPower);   // резкий загиб при подсечке
        }

        public void Release() { hooked = false; extraBend = 0f; fishPower = 0f; }   // рыба сошла или поймана

        void Update()
        {
            float target = 0f;
            if (hooked)
            {
                target = Mathf.Lerp(0.28f, 0.92f, fishPower);
                float n = Mathf.PerlinNoise(Time.time * jerkSpeed, seed) - 0.5f;
                float n2 = Mathf.PerlinNoise(Time.time * jerkSpeed * 1.7f, seed + 20f) - 0.5f;
                target += (n * 1.8f + n2 * 0.7f) * jerk * fishPower;
                if (Random.value < 0.008f * fishPower) vel += Random.Range(1.8f, 3.5f) * fishPower;   // редкий сильный рывок
            }
            else if (nibbleTimer > 0f)
            {
                nibbleTimer -= Time.deltaTime;
                target = Mathf.Sin(nibbleTimer * 18f) * 0.15f * Mathf.Clamp01(nibbleTimer / 0.5f);
            }
            if (hooked && extraBend > target) target = extraBend;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);   // защита пружины от больших кадров
            vel += ((target - pos) * spring - vel * damping) * dt;
            pos += vel * dt;
            pos = Mathf.Clamp(pos, -0.15f, 1.15f);
            if (rod != null) rod.bend = Mathf.Clamp01(pos);   // удилища может не быть (например, меняется в рюкзаке)
        }
    }
}
