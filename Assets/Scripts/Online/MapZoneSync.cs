using System;
using System.Collections.Generic;
using UnityEngine;

namespace ChinaFishing
{
    // Места клёва (зоны) с сервера. Редактируются в админ-панели: форма, глубина, список рыб, шанс поклёвки.
    // Последний полученный каталог хранится на устройстве и применяется при запуске, даже без связи.
    public class MapZoneSync : MonoBehaviour
    {
        public static MapZoneSync I;

        [Serializable] public class Geom { public float cx, cz, r, x1, z1, x2, z2; }
        [Serializable] public class ZoneFish { public string id; public float weight; }
        [Serializable] public class Zone
        {
            public string id, map, name, shape;
            public Geom geom;
            public float[] pts;                 // для polygon: x0,z0,x1,z1,...
            public float depth_min, depth_max;  // -1 — без ограничения
            public float bite_mult, rare_mult;
            public ZoneFish[] fish;
            public string[] baits;
            public int priority;
        }
        [Serializable] class MapInfo { public string id, name; public int min_level; public bool enabled, tester_only; }
        [Serializable] class Catalog { public MapInfo[] maps; public Zone[] zones; }

        const string PrefKey = "zones_catalog_v1";
        const float PollSec = 600f;
        static Zone[] zones = new Zone[0];
        float next; bool busy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { I = null; zones = new Zone[0]; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void ApplyCached()
        {
            try { string json = PlayerPrefs.GetString(PrefKey, ""); if (!string.IsNullOrEmpty(json)) Apply(json); }
            catch (Exception e) { Debug.LogWarning("Места клёва (кеш) не применены: " + e.Message); }
        }

        public static MapZoneSync Create()
        {
            if (I != null) return I;
            var g = new GameObject("Места-клёва-сервис");
            DontDestroyOnLoad(g);
            I = g.AddComponent<MapZoneSync>();
            return I;
        }

        void OnDestroy() { if (I == this) I = null; }

        static void Apply(string json)
        {
            var c = JsonUtility.FromJson<Catalog>(json);
            if (c == null || c.zones == null) return;
            zones = c.zones;
        }

        void Update()
        {
            if (busy || Time.unscaledTime < next) return;
            if (!ServerConfig.IsConfigured) return;
            busy = true;
            Http.Send("POST", "/rest/v1/rpc/game_zones_catalog", "{}", null, r =>
            {
                busy = false;
                if (!r.ok) { next = Time.unscaledTime + 60f; return; }
                next = Time.unscaledTime + PollSec;
                try { Apply(r.body); PlayerPrefs.SetString(PrefKey, r.body); PlayerPrefs.Save(); }
                catch (Exception e) { Debug.LogWarning("Места клёва не разобраны: " + e.Message); }
            });
        }

        // ---------- Поиск зоны под поплавком ----------
        public static string CurrentMapId()
        {
            return KamMap.Data != null ? KamMap.Id : AmurMap.Data != null ? AmurMap.Id : "lake";
        }

        // Зона с наибольшим приоритетом, в которую попадает точка (x,z) на данной глубине. null — зоны нет.
        public static Zone Find(float x, float z, float depth)
        {
            string map = CurrentMapId();
            Zone best = null;
            foreach (var zn in zones)
            {
                if (zn == null || zn.map != map || zn.geom == null) continue;
                if (best != null && zn.priority <= best.priority) continue;   // список уже по убыванию приоритета
                if (zn.depth_min >= 0f && depth < zn.depth_min) continue;
                if (zn.depth_max >= 0f && depth > zn.depth_max) continue;
                if (Contains(zn, x, z)) best = zn;
            }
            return best;
        }

        static bool Contains(Zone zn, float x, float z)
        {
            var g = zn.geom;
            switch (zn.shape)
            {
                case "circle": { float dx = x - g.cx, dz = z - g.cz; return dx * dx + dz * dz <= g.r * g.r; }
                case "rect": return x >= g.x1 && x <= g.x2 && z >= g.z1 && z <= g.z2;
                case "polygon":
                {
                    var p = zn.pts; if (p == null || p.Length < 6) return false;
                    int n = p.Length / 2; bool inside = false;
                    for (int i = 0, j = n - 1; i < n; j = i++)
                    {
                        float xi = p[i * 2], zi = p[i * 2 + 1], xj = p[j * 2], zj = p[j * 2 + 1];
                        if (((zi > z) != (zj > z)) && (x < (xj - xi) * (z - zi) / (zj - zi) + xi)) inside = !inside;
                    }
                    return inside;
                }
            }
            return false;
        }

        // Множитель веса вида в зоне: 1 — без изменений, 0 — в этой зоне вида нет.
        public static float FishWeight(Zone zn, FishDef f)
        {
            if (zn == null || zn.fish == null || zn.fish.Length == 0) return 1f;
            foreach (var e in zn.fish) if (e != null && e.id == f.id) return Mathf.Max(0f, e.weight);
            return 0f;
        }

        public static bool LikesBait(Zone zn, string baitId)
        {
            return zn != null && zn.baits != null && !string.IsNullOrEmpty(baitId) && Array.IndexOf(zn.baits, baitId) >= 0;
        }
    }
}
