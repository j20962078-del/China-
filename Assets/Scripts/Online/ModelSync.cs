using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Networking;

namespace ChinaFishing
{
    // 3D-модели с сервера (админ-панель → «3D-модели»). Файлы GLB скачиваются один раз, хранятся на устройстве
    // по номеру версии, проверяются по SHA-256 и загружаются через glTFast. Модель из панели заменяет встроенную
    // у рыбы (type = fish, target = id рыбы) или у предмета (type = item, target = id товара). Нет связи — работает кеш;
    // нет модели или ошибка — игра показывает встроенную, как раньше.
    public class ModelSync : MonoBehaviour
    {
        public static ModelSync I;

        [Serializable] class Item
        {
            public string id, type, target, path, sha256;
            public int version, size;
            public float scale, rot_x, rot_y, rot_z, off_x, off_y, off_z;
        }
        [Serializable] class Catalog { public Item[] models; }

        const string PrefKey = "models_catalog_v1";
        const float PollSec = 600f;
        static readonly Dictionary<string, GameObject> templates = new Dictionary<string, GameObject>();
        static readonly Dictionary<string, Item> loaded = new Dictionary<string, Item>();   // что уже загружено: ключ → запись
        static GameObject store;
        float next; bool busy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { I = null; templates.Clear(); loaded.Clear(); store = null; }

        public static ModelSync Create()
        {
            if (I != null) return I;
            var g = new GameObject("Модели-сервис");
            DontDestroyOnLoad(g);
            I = g.AddComponent<ModelSync>();
            string cached = PlayerPrefs.GetString(PrefKey, "");
            if (!string.IsNullOrEmpty(cached)) I.StartCoroutine(I.Sync(cached, false));
            return I;
        }

        void OnDestroy() { if (I == this) I = null; }

        static string Key(string type, string id) { return type + ":" + id; }
        static string Dir { get { return Path.Combine(Application.persistentDataPath, "models"); } }

        public static bool Has(string type, string targetId) { return templates.ContainsKey(Key(type, targetId)); }

        // Копия модели с настройками из панели (масштаб, поворот, сдвиг). Корень в нуле. Null — модели нет.
        public static GameObject Clone(string type, string targetId)
        {
            GameObject tpl; Item it;
            if (!templates.TryGetValue(Key(type, targetId), out tpl) || tpl == null || !loaded.TryGetValue(Key(type, targetId), out it)) return null;
            var root = new GameObject("Модель_" + it.id);
            var inst = UnityEngine.Object.Instantiate(tpl, root.transform, false);
            inst.name = "Сервер";
            inst.transform.localScale = Vector3.one * Mathf.Max(0.01f, it.scale);
            inst.transform.localRotation = Quaternion.Euler(it.rot_x, it.rot_y, it.rot_z);
            inst.transform.localPosition = new Vector3(it.off_x, it.off_y, it.off_z);
            return root;
        }

        void Update()
        {
            if (busy || Time.unscaledTime < next) return;
            if (!ServerConfig.IsConfigured) return;
            busy = true;
            Http.Send("POST", "/rest/v1/rpc/game_models_catalog", "{}", null, r =>
            {
                if (!r.ok) { busy = false; next = Time.unscaledTime + 60f; return; }
                next = Time.unscaledTime + PollSec;
                StartCoroutine(Sync(r.body, true));
            });
        }

        IEnumerator Sync(string json, bool fromServer)
        {
            Catalog cat = null;
            try { cat = JsonUtility.FromJson<Catalog>(json); } catch (Exception e) { Debug.LogWarning("Каталог моделей не разобран: " + e.Message); }
            if (cat != null && cat.models != null)
            {
                var alive = new HashSet<string>();
                foreach (var it in cat.models)
                {
                    if (it == null || string.IsNullOrEmpty(it.target) || (it.type != "fish" && it.type != "item")) continue;
                    string key = Key(it.type, it.target); alive.Add(key);
                    Item cur;
                    if (loaded.TryGetValue(key, out cur) && cur.version == it.version && cur.id == it.id)
                    {   // файл тот же — обновим только настройки (масштаб/поворот/сдвиг)
                        loaded[key] = it; continue;
                    }
                    yield return LoadOne(key, it);
                }
                // модели, снятые с публикации в панели, убираем
                foreach (var k in new List<string>(loaded.Keys))
                    if (!alive.Contains(k)) { loaded.Remove(k); GameObject t; if (templates.TryGetValue(k, out t) && t != null) Destroy(t); templates.Remove(k); }
                if (fromServer) { PlayerPrefs.SetString(PrefKey, json); PlayerPrefs.Save(); }
            }
            busy = false;
        }

        IEnumerator LoadOne(string key, Item it)
        {
            string file = Path.Combine(Dir, it.id + "_v" + it.version + ".glb");
            byte[] data = null;
            try { if (File.Exists(file)) { data = File.ReadAllBytes(file); if (!HashOk(data, it)) { data = null; File.Delete(file); } } }
            catch (Exception e) { Debug.LogWarning("Кеш модели не прочитан: " + e.Message); data = null; }

            if (data == null)
            {
                if (!ServerConfig.IsConfigured) yield break;
                string url = ServerConfig.Url.TrimEnd('/') + "/storage/v1/object/public/models/" + it.path;
                using (var req = UnityWebRequest.Get(url))
                {
                    req.timeout = 60;
                    yield return req.SendWebRequest();
                    if (req.result != UnityWebRequest.Result.Success) { Debug.LogWarning("Модель " + it.id + " не скачана: " + req.error); yield break; }
                    data = req.downloadHandler.data;
                }
                if (!HashOk(data, it)) { Debug.LogWarning("Модель " + it.id + ": контрольная сумма не совпала, файл отброшен"); yield break; }
                try
                {
                    Directory.CreateDirectory(Dir);
                    File.WriteAllBytes(file, data);
                    foreach (var old in Directory.GetFiles(Dir, it.id + "_v*.glb")) if (old != file) File.Delete(old);   // старые версии на устройстве не нужны
                }
                catch (Exception e) { Debug.LogWarning("Модель не сохранена на устройстве: " + e.Message); }
            }

            if (store == null) { store = new GameObject("Хранилище-моделей"); store.SetActive(false); DontDestroyOnLoad(store); }
            var tpl = new GameObject("Шаблон_" + it.id);
            tpl.transform.SetParent(store.transform, false);
            var gltf = new GLTFast.GltfImport();
            var load = gltf.LoadGltfBinary(data, new Uri(file));
            while (!load.IsCompleted) yield return null;
            if (load.IsFaulted || !load.Result) { Debug.LogWarning("Модель " + it.id + " не разобрана (повреждённый GLB)"); Destroy(tpl); yield break; }
            var inst = gltf.InstantiateMainSceneAsync(tpl.transform);
            while (!inst.IsCompleted) yield return null;
            if (inst.IsFaulted || !inst.Result) { Debug.LogWarning("Модель " + it.id + " не создана"); Destroy(tpl); yield break; }

            GameObject old2;
            if (templates.TryGetValue(key, out old2) && old2 != null) Destroy(old2);
            templates[key] = tpl; loaded[key] = it;
        }

        static bool HashOk(byte[] data, Item it)
        {
            if (data == null || data.Length == 0) return false;
            if (string.IsNullOrEmpty(it.sha256)) return true;
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(data); var sb = new System.Text.StringBuilder(64);
                foreach (var b in h) sb.Append(b.ToString("x2"));
                return sb.ToString() == it.sha256;
            }
        }
    }
}
