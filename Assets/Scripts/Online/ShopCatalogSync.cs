using System;
using System.Collections.Generic;
using UnityEngine;

namespace ChinaFishing
{
    // Каталог товаров магазина с сервера: цены, акции, названия, скрытие и новые товары из админ-панели.
    // Последний полученный каталог хранится на устройстве и применяется при запуске, даже без связи.
    // Первичная загрузка: когда в игру входит владелец и серверный каталог пуст, игра один раз сама отправляет туда свои товары.
    public class ShopCatalogSync : MonoBehaviour
    {
        public static ShopCatalogSync I;

        [Serializable] class Item
        {
            public string id, name, desc, stat_text, category, sub, maker, color, family, compat, model;
            public int price, price_gold, sale_price, pack_size, min_level;
            public float power, stat2, length;
            public bool consumable, special, enabled, custom;
            public string[] targets;
        }
        [Serializable] class Catalog { public Item[] items; }

        const string PrefKey = "shop_catalog_v1";
        const float PollSec = 600f;
        float next;
        bool busy, importChecked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { I = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void ApplyCached()
        {
            try
            {
                string json = PlayerPrefs.GetString(PrefKey, "");
                if (!string.IsNullOrEmpty(json)) Apply(json);
            }
            catch (Exception e) { Debug.LogWarning("Каталог магазина (кеш) не применён: " + e.Message); }
        }

        public static ShopCatalogSync Create()
        {
            if (I != null) return I;
            var g = new GameObject("Каталог-магазина-сервис");
            DontDestroyOnLoad(g);
            I = g.AddComponent<ShopCatalogSync>();
            return I;
        }

        void OnDestroy() { if (I == this) I = null; }

        static void Apply(string json)
        {
            var cat = JsonUtility.FromJson<Catalog>(json);
            if (cat == null || cat.items == null) return;
            foreach (var it in cat.items)
            {
                if (it == null || string.IsNullOrEmpty(it.id)) continue;
                ItemCategory c;
                try { c = (ItemCategory)Enum.Parse(typeof(ItemCategory), it.category); }
                catch (Exception) { continue; }
                Color col;
                if (!ColorUtility.TryParseHtmlString(it.color, out col)) col = Color.gray;
                var d = new ItemDef
                {
                    id = it.id, name = it.name, desc = it.desc, statText = it.stat_text, cat = c,
                    sub = string.IsNullOrEmpty(it.sub) ? null : it.sub, maker = string.IsNullOrEmpty(it.maker) ? null : it.maker,
                    price = it.price, priceGold = it.price_gold, salePrice = it.sale_price,
                    power = it.power, stat2 = it.stat2, consumable = it.consumable, packSize = Mathf.Max(1, it.pack_size),
                    minLevel = Mathf.Max(1, it.min_level), color = col, special = it.special,
                    family = string.IsNullOrEmpty(it.family) ? null : it.family,
                    targets = it.targets != null && it.targets.Length > 0 ? it.targets : null,
                    hidden = !it.enabled
                };
                GameData.ApplyItemOverride(d);
            }
        }

        void Update()
        {
            if (busy || !ServerConfig.IsConfigured) return;
            var a = AuthManager.I;
            // владелец вошёл, и каталог на сервере пуст → сначала загружаем туда товары игры
            if (!importChecked && a != null && a.LoggedIn && !a.Offline) { importChecked = true; TryImport(a); return; }
            if (Time.unscaledTime < next) return;
            busy = true;
            Http.Send("POST", "/rest/v1/rpc/game_shop_catalog", "{}", null, r =>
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
                catch (Exception e) { Debug.LogWarning("Каталог магазина не разобран: " + e.Message); }
            });
        }

        void TryImport(AuthManager a)
        {
            busy = true;
            a.GetToken(tok =>
            {
                if (tok == null) { busy = false; return; }
                Http.Send("POST", "/rest/v1/rpc/shop_import_needed", "{}", tok, r =>
                {
                    if (!r.ok || r.body == null || !r.body.Trim().StartsWith("true")) { busy = false; return; }
                    string body = BuildImportBody();
                    Http.Send("POST", "/rest/v1/rpc/admin_shop_import", body, tok, r2 =>
                    {
                        busy = false;
                        Debug.Log("Загрузка каталога магазина на сервер: " + (r2.ok ? "готово" : "ошибка " + r2.code + " " + r2.body));
                        next = 0f;
                    }, 60);
                });
            });
        }

        [Serializable] class ExportItem
        {
            public string id, name, desc, stat_text, category, sub, maker, color, family, compat, model;
            public int price, price_gold, sale_price, pack_size, min_level;
            public float power, stat2, length;
            public bool consumable, special;
            public string[] targets;
        }
        [Serializable] class Export { public ExportItem[] items; }

        static string BuildImportBody()
        {
            var list = new List<ExportItem>();
            foreach (var d in GameData.Items)
            {
                list.Add(new ExportItem
                {
                    id = d.id, name = d.name, desc = d.desc, stat_text = d.statText, category = d.cat.ToString(),
                    sub = d.sub ?? "", maker = d.maker ?? "", color = "#" + ColorUtility.ToHtmlStringRGB(d.color),
                    family = d.family ?? "", compat = d.compat ?? "", model = d.model ?? "",
                    price = d.price, price_gold = d.priceGold, sale_price = d.salePrice, pack_size = d.packSize, min_level = d.minLevel,
                    power = d.power, stat2 = d.stat2, length = d.length, consumable = d.consumable, special = d.special,
                    targets = d.targets ?? new string[0]
                });
            }
            string json = JsonUtility.ToJson(new Export { items = list.ToArray() });
            int colon = json.IndexOf(':');
            return "{\"p_items\":" + json.Substring(colon + 1, json.Length - colon - 2) + "}";
        }
    }
}
