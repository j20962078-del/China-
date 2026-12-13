using UnityEngine;

namespace ChinaFishing
{
    // Карта «Рыбацкая слобода Цимла». Раскладка снята с плана (docs/locations / UI/map_cimla):
    // вода на севере (+Z), посёлок на южном берегу, причалы уходят в воду, кафе на востоке.
    // Метры: X от -100 до 100, Z от -60 до 118. Глубина озера до 12 м — здесь водятся все виды рыб.
    public static class CimlaMap
    {
        public const string Id = "cimla";
        public const float WaterY = 0f;
        public const float MinX = -100f, MaxX = 100f, MinZ = -60f, MaxZ = 118f;
        public static readonly Vector3 SpawnPoint = new Vector3(0f, 1.6f, -8f);

        // здания: x, z, ширина, глубина (дверь смотрит на +Z, то есть на воду)
        public static readonly Vector4 Shop = new Vector4(12.5f, -18f, 7f, 6f);
        public static readonly Vector4 Market = new Vector4(-18.8f, -29.7f, 15f, 9f);
        public static readonly Vector4 Cafe = new Vector4(64f, 0f, 10f, 7.5f);
        public static readonly Vector4[] Houses =
        {
            new Vector4(-18.8f, 3.9f, 6.5f, 5.5f), new Vector4(19.5f, 7.8f, 6.5f, 5.5f),
            new Vector4(-39.8f, -15.6f, 6.5f, 5.5f), new Vector4(38.3f, -9.4f, 6f, 5f),
            new Vector4(47.7f, -30.5f, 6.5f, 5.5f)
        };
        // x причалов; их начало и конец считаются от берега
        public static readonly float[] PierX = { -88f, -83f, -46f, -28f, -4f, 34f, 64f };
        public static readonly float[] PierLen = { 12f, 10f, 14f, 14f, 18f, 14f, 6f };

        // тропинки: ломаные линии между зданиями
        public static readonly Vector2[][] Paths =
        {
            new[] { new Vector2(-18.8f, -24f), new Vector2(0f, -22f), new Vector2(12.5f, -14f), new Vector2(26f, -9f), new Vector2(38.3f, -5f), new Vector2(58f, -2f) },
            new[] { new Vector2(12.5f, -14f), new Vector2(19.5f, 3f), new Vector2(14f, 10f), new Vector2(-4f, 15f) },
            new[] { new Vector2(19.5f, 3f), new Vector2(34f, 8f) },
            new[] { new Vector2(-18.8f, -24f), new Vector2(-30f, -20f), new Vector2(-39.8f, -11f), new Vector2(-30f, 0f), new Vector2(-18.8f, 0f), new Vector2(-4f, 15f) },
            new[] { new Vector2(-30f, 0f), new Vector2(-28f, 11f) },
            new[] { new Vector2(-39.8f, -11f), new Vector2(-46f, 8f) },
            new[] { new Vector2(-39.8f, -11f), new Vector2(-62f, -4f), new Vector2(-84f, 4f) },
            new[] { new Vector2(0f, -22f), new Vector2(8f, -45f), new Vector2(0f, -58f) },
            new[] { new Vector2(26f, -9f), new Vector2(42f, -22f), new Vector2(47.7f, -26f) },
            new[] { new Vector2(-18.8f, -24f), new Vector2(-28f, -45f), new Vector2(-34f, -58f) }
        };

        // река: течёт с южных холмов на запад посёлка и впадает в озеро
        public static readonly Vector2[] RiverPts =
        {
            new Vector2(-72f, -56f), new Vector2(-78f, -46f), new Vector2(-68f, -32f), new Vector2(-74f, -16f),
            new Vector2(-69f, -1f), new Vector2(-74f, 10f), new Vector2(-75f, 20f)
        };

        public static float DistToRiver(float x, float z)
        {
            var p = new Vector2(x, z); float best = 1e9f;
            for (int i = 0; i < RiverPts.Length - 1; i++) best = Mathf.Min(best, DistToSegment(p, RiverPts[i], RiverPts[i + 1]));
            return best;
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        // линия берега: z, где суша переходит в воду
        public static float Shore(float x)
        {
            return 13f + 5f * Mathf.Sin(x * 0.05f + 0.8f) + 2.5f * Mathf.Sin(x * 0.14f) - 8f * Smooth(60f, 100f, x) - 4f * Smooth(-70f, -100f, x);
        }

        // высота рельефа; вода на 0
        public static float Height(float x, float z)
        {
            float d = z - Shore(x);
            float bank = Smooth(-1.5f, 5f, d);
            float n1 = Mathf.PerlinNoise(x * 0.06f + 11f, z * 0.06f + 7f) - 0.5f;
            float land = 1.55f + n1 * 0.35f - 0.4f * Smooth(-9f, -2f, d) + 4.5f * Smooth(-48f, -80f, z);
            float water = -0.9f - Mathf.Max(0f, d - 4f) * 0.3f;
            water = Mathf.Max(water, -10.5f);
            water -= (Mathf.PerlinNoise(x * 0.04f + 3f, z * 0.04f + 9f)) * 1.8f * Smooth(8f, 30f, d);
            water = Mathf.Max(water, -12f);
            float h = Mathf.Lerp(land, water, bank);
            float rd = DistToRiver(x, z);
            if (rd < 6f)
            {
                float rv = Smooth(5.5f, 2.2f, rd) * Smooth(-60f, -44f, z);
                float bed = -1.5f - 0.9f * Smooth(2.4f, 0f, rd);
                h = Mathf.Min(h, Mathf.Lerp(h, bed, rv));
            }
            float far = Smooth(112f, 128f, z);
            h = Mathf.Lerp(h, 2.6f + n1 * 2f, far);
            float side = Smooth(96f, 112f, Mathf.Abs(x));
            h = Mathf.Lerp(h, 3f + n1 * 2f + (Mathf.Abs(x) - 96f) * 0.05f, side);
            return h;
        }

        public static bool Inside(float x, float z, float margin = 0f)
        {
            return x > MinX + margin && x < MaxX - margin && z > MinZ + margin && z < MaxZ - margin;
        }

        public static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (p - (a + ab * t)).magnitude;
        }

        public static float DistToPaths(float x, float z)
        {
            var p = new Vector2(x, z); float best = 1e9f;
            foreach (var path in Paths)
                for (int i = 0; i < path.Length - 1; i++) best = Mathf.Min(best, DistToSegment(p, path[i], path[i + 1]));
            return best;
        }

        // точка у здания (перед дверью), для маркера
        public static Vector2 Door(Vector4 b) { return new Vector2(b.x, b.y + b.w * 0.5f + 1.8f); }

        // посёлок: от дальнего берега до холмов на юге
        public static bool InVillage(float x, float z) { return x > -95f && x < 95f && z > -42f && z < Shore(x) + 1f; }

        // положение на плане (картинка 1280×720): u,v в 0…1, v вверх = север
        public static Vector2 Uv(float x, float z)
        {
            return new Vector2(Mathf.Clamp01((x + 100f) / 200f), Mathf.Clamp01((z + 61f) / 112.5f));   // на плане: север сверху, 6,4 пикс/м
        }
    }
}
