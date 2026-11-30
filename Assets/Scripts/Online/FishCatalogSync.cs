using System;
using System.Collections;
using UnityEngine;

namespace ChinaFishing
{
    // Каталог рыб с сервера: характеристики, цены за кг (уже с коэффициентами), шанс появления, включение/отключение.
    // Последний полученный каталог хранится на устройстве и применяется при запуске игры, даже без связи.
    public class FishCatalogSync : MonoBehaviour
    {
        public static FishCatalogSync I;

        [Serializable] class Item
        {
            public string id, name, desc, habitat;
            public int rarity;
            public float min_w, max_w, min_l, max_l, resistance, aggression, depth_min, depth_max;
            public string[] baits;
            public int price_per_kg, xp;
            public float spawn_weight;
            public bool enabled, custom;
        }
        [Serializable] class Catalog { public float global_mult; public Item[] fish; }

        const string PrefKey = "fish_catalog_v1";
        const float PollSec = 600f; // раз в 10 минут
        float next;
        bool busy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { I = null; }

        // Применить сохранённый каталог до построения интерфейса
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void ApplyCached()
        {
            try
            {
                string json = PlayerPrefs.GetString(PrefKey, "");
                if (!string.IsNullOrEmpty(json)) Apply(json);
            }
            catch (Exception e) { Debug.LogWarning("Каталог рыб (кеш) не применён: " + e.Message); }
        }

        public static FishCatalogSync Create()
        {
            if (I != null) return I;
            var g = new GameObject("Каталог-рыб-сервис");
            DontDestroyOnLoad(g);
            I = g.AddComponent<FishCatalogSync>();
            return I;
        }

        void OnDestroy() { if (I == this) I = null; }

        static void Apply(string json)
        {
            var cat = JsonUtility.FromJson<Catalog>(json);
            if (cat == null || cat.fish == null) return;
            foreach (var it in cat.fish)
            {
                if (it == null || string.IsNullOrEmpty(it.id)) continue;
                var d = new FishDef
                {
                    id = it.id, name = it.name, desc = it.desc, habitat = it.habitat,
                    minW = it.min_w, maxW = it.max_w, minL = it.min_l, maxL = it.max_l,
                    rarity = (Rarity)Mathf.Clamp(it.rarity, 0, 3),
                    resistance = it.resistance, aggression = it.aggression,
                    depthMin = it.depth_min, depthMax = it.depth_max,
                    baits = it.baits != null ? it.baits : new string[0],
                    pricePerKg = it.price_per_kg, xp = it.xp, spawnWeight = it.spawn_weight
                };
                GameData.ApplyFishOverride(d);
            }
        }

        void Update()
        {
            if (busy || Time.unscaledTime < next) return;
            if (!ServerConfig.IsConfigured) return;
            busy = true;
            Http.Send("POST", "/rest/v1/rpc/game_fish_catalog", "{}", null, r =>
            {
                busy = false;
                if (!r.ok) { next = Time.unscaledTime + 60f; return; }
                next = Time.unscaledTime + PollSec;
                try
                {
                    Apply(r.body);
                    PlayerPrefs.SetString(PrefKey, r.body);
                    PlayerPrefs.Save();
                }
                catch (Exception e) { Debug.LogWarning("Каталог рыб не разобран: " + e.Message); }
            });
        }
    }
}
