using System.Collections.Generic;
using UnityEngine;

namespace ChinaFishing
{
    public class FishingSpot
    {
        public string name;
        public Vector3 pos;
        public float yaw;
        public bool fishing = true;
    }

    // Строит локацию «Рыбацкая слобода Цимла» целиком из кода: берег, причалы, дома, рынок, магазин, кафе, камыши, фонари.
    // Раскладка — по плану (см. CimlaMap). Модели собраны из примитивов; вывески — настоящий текст.
    public class WorldBuilder : MonoBehaviour
    {
        public const float Size = 320f, MinY = -14f, HeightRange = 24f;
        public static float WaterLevel { get { return CimlaMap.WaterY; } }
        public string MapId { get { return CimlaMap.Id; } }
        public bool HasGround { get { return terrain != null; } }
        // Камера главного меню облетает посёлок над водой
        public Vector3 menuCenter = new Vector3(0, 0, 40f), menuLook = new Vector3(0, 1f, -6f);
        public Vector2 menuRadius = new Vector2(70f, 26f);
        public float menuMinY = 9f, menuHeight = 8f;

        public static bool Inside(float x, float z, float margin = 0f) { return CimlaMap.Inside(x, z, 3f + margin); }

        // x = минимум X, y = максимум X, z = минимум Z, w = максимум Z
        public static Vector4 Limits { get { return new Vector4(CimlaMap.MinX + 3.01f, CimlaMap.MaxX - 3.01f, CimlaMap.MinZ + 3.01f, CimlaMap.MaxZ - 3.01f); } }

        public static bool IsGround(Collider c)
        {
            return c is TerrainCollider || (c != null && c.GetComponent<GroundMarker>() != null);
        }
        public static WorldBuilder I;
        void OnDestroy() { if (I == this) I = null; }
        public Terrain terrain;
        public Transform water;
        public Transform root;
        public readonly List<FishingSpot> spots = new List<FishingSpot>();
        public Vector3 spawn;
        Material waterMat;
        Texture2D waterNormal;
        Mesh coneMesh;
        Material lampGlow, winGlow;
        readonly List<Vector3> lampPos = new List<Vector3>();
        readonly List<Vector3> windowPos = new List<Vector3>();
        readonly List<float> pierShore = new List<float>(), pierY = new List<float>();
        readonly Dictionary<string, Texture2D> texCache = new Dictionary<string, Texture2D>();
        Material barkOak, barkBirch;
        CardBatch cbOak, cbOak2, cbBirch, cbWillow;

        Texture2D LogTex(Color c)
        {
            string k = "log" + ((Color32)c).r + "_" + ((Color32)c).g + "_" + ((Color32)c).b; Texture2D t;
            if (!texCache.TryGetValue(k, out t)) { t = ProcTex.LogWall(c * 1.35f, texCache.Count + 1); texCache[k] = t; }
            return t;
        }
        Texture2D ShingleTex(Color c)
        {
            string k = "sh" + ((Color32)c).r + "_" + ((Color32)c).g + "_" + ((Color32)c).b; Texture2D t;
            if (!texCache.TryGetValue(k, out t)) { t = ProcTex.Shingles(c, texCache.Count + 1); texCache[k] = t; }
            return t;
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        public static float H(float x, float z) { return CimlaMap.Height(x, z); }

        public float Ground(float x, float z)
        {
            return terrain.SampleHeight(new Vector3(x, 0, z)) + terrain.transform.position.y;
        }

        static bool OnPath(float x, float z) { return CimlaMap.DistToPaths(x, z) < 1.4f; }

        static List<Vector4> Buildings()
        {
            var l = new List<Vector4> { CimlaMap.Shop, CimlaMap.Market, CimlaMap.Cafe };
            l.AddRange(CimlaMap.Houses);
            return l;
        }

        // место занято зданием, тропой или причалом — деревья, кусты и камыши сюда не ставим
        bool Blocked(float x, float z)
        {
            if (CimlaMap.DistToPaths(x, z) < 2.4f) return true;
            foreach (var b in Buildings())
                if (Mathf.Abs(x - b.x) < b.z * 0.5f + 5f && Mathf.Abs(z - b.y) < b.w * 0.5f + 5f) return true;
            for (int i = 0; i < CimlaMap.PierX.Length; i++)
            {
                float px = CimlaMap.PierX[i], sh = CimlaMap.Shore(px);
                if (Mathf.Abs(x - px) < 3.2f && z > sh - 6f && z < sh + CimlaMap.PierLen[i] + 3f) return true;
            }
            return false;
        }

        // ---------------- ПОСТРОЕНИЕ ----------------
        public void Build()
        {
            I = this;
            Random.InitState(20260921);
            root = new GameObject("Мир").transform;
            var env = new GameObject("Окружение").transform; env.SetParent(root, false);

            BuildSky();
            Atmosphere.WaterY = WaterLevel;
            lampGlow = Mats.Glow(new Color(0.85f, 0.7f, 0.45f), new Color(1f, 0.72f, 0.3f), 0f);
            winGlow = Mats.Glow(new Color(0.18f, 0.22f, 0.27f), new Color(1f, 0.7f, 0.35f), 0.2f);
            BuildTerrain();
            BuildWater();
            BuildPiers(env);
            BuildVillage(env);
            BuildBoardwalks(env);
            BuildBridge(env);
            BuildBoats(env);
            BuildVegetation(env);
            BuildShoreProps(env);
            DefineSpots();

            try { StaticBatchingUtility.Combine(env.gameObject); } catch { }
            if (Atmosphere.I != null)
            {
                if (lampPos.Count > 0) Atmosphere.I.AddLampsFromMesh(PointMesh(lampPos), 2.5f, 1f, 0f);        // фонари
                if (windowPos.Count > 0) Atmosphere.I.AddLampsFromMesh(PointMesh(windowPos), 5f, 0.45f, 0f);   // тёплый свет из окон
            }
            spawn = new Vector3(CimlaMap.SpawnPoint.x, Ground(CimlaMap.SpawnPoint.x, CimlaMap.SpawnPoint.z) + 0.3f, CimlaMap.SpawnPoint.z);
        }

        static Mesh PointMesh(List<Vector3> pts)
        {
            var m = new Mesh(); m.name = "Лампы"; m.vertices = pts.ToArray();
            return m;
        }

        void BuildSky()
        {
            var sun = new GameObject("Солнце").AddComponent<Light>();
            sun.transform.SetParent(root, false);
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.95f, 0.84f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.8f;
            sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
            RenderSettings.sun = sun;
            // небо, ambient, туман, смену дня и ночи, дождь и ночное свечение ведёт Atmosphere
            Atmosphere.Create(sun);
        }

        void BuildTerrain()
        {
            const int res = 257;
            var td = new TerrainData();
            td.heightmapResolution = res;
            td.size = new Vector3(Size, HeightRange, Size);
            var hts = new float[res, res];
            float step = Size / (res - 1);
            for (int zi = 0; zi < res; zi++)
                for (int xi = 0; xi < res; xi++)
                    hts[zi, xi] = Mathf.Clamp01((H(-Size / 2 + xi * step, -Size / 2 + zi * step) - MinY) / HeightRange);
            td.SetHeights(0, 0, hts);

            var grass = new TerrainLayer { diffuseTexture = Mats.NoiseTex(new Color(0.22f, 0.4f, 0.12f), new Color(0.38f, 0.55f, 0.2f), 6f, 64, 1), tileSize = new Vector2(9, 9) };
            var sand = new TerrainLayer { diffuseTexture = Mats.NoiseTex(new Color(0.72f, 0.65f, 0.45f), new Color(0.85f, 0.78f, 0.58f), 9f, 64, 2), tileSize = new Vector2(7, 7) };
            var mud = new TerrainLayer { diffuseTexture = Mats.NoiseTex(new Color(0.28f, 0.21f, 0.14f), new Color(0.42f, 0.32f, 0.2f), 5f, 64, 3), tileSize = new Vector2(6, 6) };
            var dirt = new TerrainLayer { diffuseTexture = Mats.NoiseTex(new Color(0.45f, 0.36f, 0.24f), new Color(0.6f, 0.5f, 0.35f), 7f, 64, 4), tileSize = new Vector2(5, 5) };
            td.terrainLayers = new[] { grass, sand, mud, dirt };

            const int ar = 128;
            td.alphamapResolution = ar;
            var a = new float[ar, ar, 4];
            float astep = Size / ar;
            for (int zi = 0; zi < ar; zi++)
                for (int xi = 0; xi < ar; xi++)
                {
                    float wx = -Size / 2 + (xi + 0.5f) * astep, wz = -Size / 2 + (zi + 0.5f) * astep;
                    float h = H(wx, wz);
                    float n = Mathf.PerlinNoise(wx * 0.15f, wz * 0.15f);
                    float wG = 1f, wS = 0f, wM = 0f, wD = 0f;
                    if (h < 1.05f + n * 0.25f) { wS = Smooth(1.05f, 0.5f, h); wG = 1f - wS; }
                    if (h < -0.6f) { wM = Smooth(-0.6f, -1.8f, h); wS *= 1f - wM; wG *= 1f - wM; }
                    if (OnPath(wx, wz) && h > 0.3f) { wD = 0.9f; wG *= 0.1f; wS *= 0.1f; }
                    float sum = wG + wS + wM + wD; if (sum < 0.001f) { wG = 1; sum = 1; }
                    a[zi, xi, 0] = wG / sum; a[zi, xi, 1] = wS / sum; a[zi, xi, 2] = wM / sum; a[zi, xi, 3] = wD / sum;
                }
            td.SetAlphamaps(0, 0, a);

            // трава
            td.SetDetailResolution(256, 16);
            td.detailPrototypes = new[]
            {
                new DetailPrototype
                {
                    prototypeTexture = ProcTex.GrassTuft(31), renderMode = DetailRenderMode.GrassBillboard, usePrototypeMesh = false,
                    minWidth = 0.9f, maxWidth = 1.5f, minHeight = 0.5f, maxHeight = 1.0f, noiseSpread = 0.4f,
                    healthyColor = new Color(0.7f, 0.9f, 0.55f), dryColor = new Color(0.75f, 0.75f, 0.4f)
                }
            };
            var det = new int[256, 256];
            float dstep = Size / 256f;
            for (int zi = 0; zi < 256; zi++)
                for (int xi = 0; xi < 256; xi++)
                {
                    float wx = -Size / 2 + (xi + 0.5f) * dstep, wz = -Size / 2 + (zi + 0.5f) * dstep;
                    float h = H(wx, wz);
                    if (h > 1.0f && !OnPath(wx, wz) && !(CimlaMap.InVillage(wx, wz) && Mathf.PerlinNoise(wx * 0.2f, wz * 0.2f) < 0.5f))
                        det[zi, xi] = Mathf.PerlinNoise(wx * 0.07f + 3f, wz * 0.07f) > 0.35f ? Random.Range(1, 4) : 0;
                }
            td.SetDetailLayer(0, 0, 0, det);

            var go = Terrain.CreateTerrainGameObject(td);
            go.name = "Ландшафт";
            go.transform.SetParent(root, false);
            go.transform.position = new Vector3(-Size / 2, MinY, -Size / 2);
            terrain = go.GetComponent<Terrain>();
            // Материал ландшафта не подменяем: стандартный материал движка надёжно рисуется в сборке
            terrain.drawInstanced = false;
            terrain.heightmapPixelError = 8;
            terrain.detailObjectDistance = Game.S.quality == 0 ? 35f : Game.S.quality == 1 ? 60f : 90f;
            terrain.detailObjectDensity = Game.S.quality == 0 ? 0.4f : Game.S.quality == 1 ? 0.7f : 1f;
            terrain.basemapDistance = 120f;
        }

        void BuildWater()
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Plane);
            g.name = "Вода";
            g.transform.SetParent(root, false);
            g.transform.position = new Vector3(0, WaterLevel, 0);
            g.transform.localScale = new Vector3(Size / 10f, 1f, Size / 10f);
            Object.Destroy(g.GetComponent<Collider>());
            waterNormal = Mats.WaterNormal();
            var col = new Color(0.05f, 0.17f, 0.2f, 0.86f);   // тёмная спокойная вода
            waterMat = Mats.Water(col, waterNormal, new Vector2(60, 60));
            g.GetComponent<Renderer>().sharedMaterial = waterMat;
            water = g.transform;
        }

        // ---------------- ПРИМИТИВЫ ----------------
        public static GameObject Prim(PrimitiveType t, Transform parent, Vector3 lp, Vector3 scale, Material m, bool collider = false, Vector3? euler = null)
        {
            var g = GameObject.CreatePrimitive(t);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = lp;
            g.transform.localScale = scale;
            if (euler.HasValue) g.transform.localEulerAngles = euler.Value;
            g.GetComponent<Renderer>().sharedMaterial = m;
            if (!collider) { var c = g.GetComponent<Collider>(); if (c != null) Object.Destroy(c); }
            return g;
        }

        static GameObject Box(Transform parent, Vector3 lp, Vector3 scale, Material m, bool collider = false, Vector3? euler = null)
        {
            return Prim(PrimitiveType.Cube, parent, lp, scale, m, collider, euler);
        }

        static void Quad(List<Vector3> v, List<Vector3> nrm, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 center)
        {
            var n = Vector3.Cross(b - a, c - a).normalized;
            var cen = (a + b + c + d) / 4f;
            if (Vector3.Dot(n, cen - center) < 0f) { var tmp = b; b = d; d = tmp; n = -n; }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            for (int k = 0; k < 4; k++) nrm.Add(n);
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        static Mesh RoofMesh(float w, float d, float h, float over)
        {
            float hx = w / 2f + over, hz = d / 2f + over;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            var cen = new Vector3(0, h * 0.4f, 0);
            Quad(v, n, t, new Vector3(-hx, 0, -hz), new Vector3(-hx, 0, hz), new Vector3(0, h, hz), new Vector3(0, h, -hz), cen);
            Quad(v, n, t, new Vector3(hx, 0, -hz), new Vector3(hx, 0, hz), new Vector3(0, h, hz), new Vector3(0, h, -hz), cen);
            float gz = d / 2f, gx = w / 2f;
            Quad(v, n, t, new Vector3(-gx, 0, -gz), new Vector3(gx, 0, -gz), new Vector3(0, h, -gz), new Vector3(0, h, -gz), cen);
            Quad(v, n, t, new Vector3(-gx, 0, gz), new Vector3(gx, 0, gz), new Vector3(0, h, gz), new Vector3(0, h, gz), cen);
            Quad(v, n, t, new Vector3(-hx, 0, -hz), new Vector3(-hx, 0, hz), new Vector3(hx, 0, hz), new Vector3(hx, 0, -hz), new Vector3(0, 5f, 0)); // низ
            var m = new Mesh { name = "Крыша" };
            var uvs = new List<Vector2>();
            foreach (var p in v) uvs.Add(new Vector2(p.z * 0.6f, Mathf.Sqrt(p.x * p.x + p.y * p.y) * 0.6f));
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uvs); m.SetTriangles(t, 0);
            return m;
        }

        Mesh ConeMesh()
        {
            if (coneMesh != null) return coneMesh;
            const int seg = 9;
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < seg; i++) { float a = i * Mathf.PI * 2f / seg; v.Add(new Vector3(Mathf.Cos(a) * 0.5f, 0, Mathf.Sin(a) * 0.5f)); }
            int apexStart = v.Count;
            for (int i = 0; i < seg; i++) v.Add(new Vector3(0, 1, 0));
            for (int i = 0; i < seg; i++) { t.Add(i); t.Add(apexStart + i); t.Add((i + 1) % seg); }
            coneMesh = new Mesh { name = "Конус" };
            coneMesh.SetVertices(v); coneMesh.SetTriangles(t, 0); coneMesh.RecalculateNormals();
            return coneMesh;
        }

        GameObject Cone(Transform parent, Vector3 lp, Vector3 scale, Material m)
        {
            var g = new GameObject("Крона");
            g.transform.SetParent(parent, false);
            g.transform.localPosition = lp; g.transform.localScale = scale;
            g.AddComponent<MeshFilter>().sharedMesh = ConeMesh();
            g.AddComponent<MeshRenderer>().sharedMaterial = m;
            return g;
        }

        // ---------------- ФОНАРИ, ВЫВЕСКИ, ЛОДКИ ----------------
        void LampPost(Transform parent, Vector3 basePos, float h = 2.6f)
        {
            var dark = Mats.Lit(38, 36, 34, 0.3f);
            var t = new GameObject("Фонарь").transform; t.SetParent(parent, false); t.position = basePos;
            Prim(PrimitiveType.Cylinder, t, new Vector3(0, h * 0.5f, 0), new Vector3(0.1f, h * 0.5f, 0.1f), dark);
            Box(t, new Vector3(0, h + 0.02f, 0), new Vector3(0.4f, 0.06f, 0.4f), dark);
            Box(t, new Vector3(0, h + 0.27f, 0), new Vector3(0.28f, 0.4f, 0.28f), lampGlow);
            Box(t, new Vector3(0, h + 0.52f, 0), new Vector3(0.44f, 0.07f, 0.44f), dark);
            lampPos.Add(basePos + new Vector3(0, h + 0.3f, 0));
        }

        void HangLamp(Transform parent, Vector3 worldPos)
        {
            Box(parent, worldPos, new Vector3(0.22f, 0.3f, 0.22f), lampGlow);
            Box(parent, worldPos + new Vector3(0, 0.19f, 0), new Vector3(0.28f, 0.05f, 0.28f), Mats.Lit(38, 36, 34, 0.3f));
            lampPos.Add(worldPos);
        }

        // вывеска: доска с настоящим текстом; читается со стороны +Z (там двери)
        void Sign(Transform parent, Vector3 lp, float width, string text)
        {
            Box(parent, lp, new Vector3(width, 0.62f, 0.1f), Mats.Lit(58, 38, 24, 0.1f));
            var tg = new GameObject("Вывеска: " + text); tg.transform.SetParent(parent, false);
            tg.transform.localPosition = lp + new Vector3(0, 0, 0.07f);
            tg.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var font = UIKit.Font != null ? UIKit.Font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var tm = tg.AddComponent<TextMesh>();
            tm.font = font; tm.text = text; tm.fontSize = 64; tm.characterSize = 0.05f;
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.93f, 0.8f, 0.5f);
            tg.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            var fit = tg.AddComponent<FitText>(); fit.maxW = width * 0.86f; fit.maxH = 0.44f;
        }

        void Boat(Transform parent, Vector3 pos, float yaw, Color col)
        {
            var b = new GameObject("Лодка").transform; b.SetParent(parent, false);
            b.position = new Vector3(pos.x, WaterLevel + 0.08f, pos.z); b.rotation = Quaternion.Euler(0, yaw, Random.Range(-2f, 2f));
            var hull = Mats.Lit(col, 0.15f); var inner = Mats.Lit(150, 118, 78, 0.1f);
            Box(b, new Vector3(0, 0.05f, 0), new Vector3(1.25f, 0.42f, 3.3f), hull);
            Box(b, new Vector3(0, 0.3f, 0), new Vector3(1.0f, 0.08f, 3.0f), inner);
            Box(b, new Vector3(0, 0.05f, 1.9f), new Vector3(0.7f, 0.4f, 0.9f), hull, false, new Vector3(0, 0, 0)).transform.localRotation = Quaternion.Euler(0, 35, 0);
            Box(b, new Vector3(0, 0.05f, 1.9f), new Vector3(0.7f, 0.4f, 0.9f), hull, false, new Vector3(0, -35, 0));
            Box(b, new Vector3(0, 0.38f, 0.2f), new Vector3(1.1f, 0.06f, 0.3f), inner);
            Box(b, new Vector3(0, 0.38f, -0.9f), new Vector3(1.1f, 0.06f, 0.3f), inner);
        }

        void BuildBoats(Transform env)
        {
            var bs = new GameObject("Лодки").transform; bs.SetParent(env, false);
            var cols = new[] { new Color(0.16f, 0.27f, 0.38f), new Color(0.35f, 0.2f, 0.14f), new Color(0.2f, 0.32f, 0.26f), new Color(0.3f, 0.3f, 0.32f) };
            for (int i = 0; i < CimlaMap.PierX.Length; i++)
            {
                float x = CimlaMap.PierX[i] + (i % 2 == 0 ? 3.4f : -3.4f), sh = pierShore[i];
                Boat(bs, new Vector3(x, 0, sh + CimlaMap.PierLen[i] * 0.55f), Random.Range(70f, 110f) + (i % 2 == 0 ? 0 : 180), cols[i % cols.Length]);
            }
            Boat(bs, new Vector3(CimlaMap.PierX[3] + 7f, 0, CimlaMap.Shore(CimlaMap.PierX[3]) + 10f), 20f, cols[1]);
            Boat(bs, new Vector3(88f, 0, 3f), 80f, cols[2]);
            Boat(bs, new Vector3(84f, 0, -3f), 100f, cols[0]);
        }

        // ---------------- ПРИЧАЛЫ ----------------
        void BuildPiers(Transform env)
        {
            for (int i = 0; i < CimlaMap.PierX.Length; i++)
            {
                float x = CimlaMap.PierX[i], sh = CimlaMap.Shore(x) + 2.4f;
                for (float z = CimlaMap.Shore(x) - 12f; z < CimlaMap.Shore(x) + 12f; z += 0.5f) if (H(x, z) < 0.25f) { sh = z; break; }
                float z0 = sh - 3.5f, z1 = sh + CimlaMap.PierLen[i];
                float g = Mathf.Max(H(x - 1.2f, z0), Mathf.Max(H(x + 1.2f, z0), H(x, z0)));
                float y = Mathf.Clamp(g + 0.1f, 0.9f, 1.3f);
                pierShore.Add(sh); pierY.Add(y);
                BuildPier(env, x, z0, z1, y, i);
                string name = i == CimlaMap.PierX.Length - 1 ? "Причал у кафе" : "Причал " + (i + 1);
                spots.Add(new FishingSpot { name = name, pos = new Vector3(x, y + 0.2f, z1 - 1.8f), yaw = 0f });
            }
        }

        void BuildPier(Transform env, float x, float z0, float z1, float y, int idx)
        {
            var p = new GameObject("Причал " + (idx + 1)).transform; p.SetParent(env, false);
            var wood = Mats.Lit(112, 86, 58, 0.08f);
            var dark = Mats.Lit(62, 46, 32, 0.08f);
            float wdt = 2.2f, mid = (z0 + z1) / 2f, len = z1 - z0;
            var deck = new GameObject("Настил"); deck.transform.SetParent(p, false);
            var bc = deck.AddComponent<BoxCollider>();
            bc.center = new Vector3(x, y - 0.06f, mid); bc.size = new Vector3(wdt, 0.12f, len);
            for (float z = z0; z < z1; z += 0.5f)
                Box(p, new Vector3(x + Random.Range(-0.03f, 0.03f), y, z + 0.25f), new Vector3(wdt, 0.1f, 0.46f), Random.value < 0.15f ? dark : wood);
            foreach (float sx in new[] { -1f, 1f })
                Box(p, new Vector3(x + sx * (wdt / 2 - 0.15f), y - 0.2f, mid), new Vector3(0.18f, 0.25f, len), dark);
            for (float z = z0 + 1f; z < z1; z += 3.2f)
                foreach (float sx in new[] { -1f, 1f })
                {
                    float px = x + sx * (wdt / 2 - 0.1f);
                    float bottom = Mathf.Min(-3f, H(px, z) - 0.5f);
                    Prim(PrimitiveType.Cylinder, p, new Vector3(px, (y + 0.7f + bottom) / 2f, z), new Vector3(0.2f, (y + 0.7f - bottom) / 2f, 0.2f), dark);
                }
            foreach (float sx in new[] { -1f, 1f })
            {
                float px = x + sx * (wdt / 2 - 0.1f);
                Box(p, new Vector3(px, y + 0.95f, mid), new Vector3(0.07f, 0.07f, len), wood);
                Box(p, new Vector3(px, y + 0.5f, mid), new Vector3(0.05f, 0.05f, len), wood);
                var rail = new GameObject("Перила"); rail.transform.SetParent(p, false);
                var rc = rail.AddComponent<BoxCollider>();
                rc.center = new Vector3(px, y + 0.8f, mid + 1f); rc.size = new Vector3(0.1f, 1.2f, len - 2.4f);
            }
            Box(p, new Vector3(x, y + 0.01f, z1 + 0.6f), new Vector3(wdt + 1.2f, 0.1f, 1.2f), wood);
            var endCol = new GameObject("Площадка").AddComponent<BoxCollider>(); endCol.transform.SetParent(p, false);
            endCol.center = new Vector3(x, y - 0.05f, z1 + 0.6f); endCol.size = new Vector3(wdt + 1.2f, 0.1f, 1.2f);
            var endRail = new GameObject("Ограждение конца").AddComponent<BoxCollider>(); endRail.transform.SetParent(p, false);
            endRail.center = new Vector3(x, y + 0.8f, z1 + 1.25f); endRail.size = new Vector3(wdt + 1.2f, 1.2f, 0.1f);
            LampPost(p, new Vector3(x + wdt / 2 - 0.1f, y, z1 - 0.3f), 2.0f);
            if (len > 12f) LampPost(p, new Vector3(x - wdt / 2 + 0.1f, y, z0 + len * 0.45f), 2.0f);
        }

        // деревянные тропы по сырым местам
        void BuildBoardwalks(Transform env)
        {
            var b = new GameObject("Мостки-тропы").transform; b.SetParent(env, false);
            var wood = Mats.Lit(100, 76, 50, 0.08f); var dark = Mats.Lit(60, 44, 30, 0.08f);
            var pts = new[] { new Vector2(-39.8f, -11f), new Vector2(-62f, -4f), new Vector2(-84f, 4f) };
            for (int s = 0; s < pts.Length - 1; s++)
            {
                var a = pts[s]; var c = pts[s + 1]; var dir = (c - a); float len = dir.magnitude; dir.Normalize();
                float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
                for (float t = 0; t < len; t += 0.55f)
                {
                    var q = a + dir * t; if (H(q.x, q.y) < 0.4f) continue;   // над рекой — мост
                    float gy = Ground(q.x, q.y);
                    Box(b, new Vector3(q.x, gy + 0.07f, q.y), new Vector3(1.7f, 0.07f, 0.48f), Random.value < 0.2f ? dark : wood, false, new Vector3(0, yaw, 0));
                }
            }
        }

        // мост через реку на западной тропе
        void BuildBridge(Transform env)
        {
            var mid = new Vector2(-69f, -1.4f);
            var dir = (new Vector2(-84f, 4f) - new Vector2(-62f, -4f)).normalized;
            float len = 15f, y = 1.9f, wd = 2.4f;
            var bt = new GameObject("Мост через реку").transform; bt.SetParent(env, false);
            bt.position = new Vector3(mid.x, 0, mid.y); bt.rotation = Quaternion.Euler(0, Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg, 0);
            var wood = Mats.Lit(104, 78, 52, 0.08f); var dark = Mats.Lit(58, 42, 28, 0.08f);
            var deck = new GameObject("Настил моста"); deck.transform.SetParent(bt, false);
            var bc = deck.AddComponent<BoxCollider>(); bc.center = new Vector3(0, y - 0.08f, 0); bc.size = new Vector3(wd, 0.16f, len);
            for (float z = -len / 2f; z < len / 2f; z += 0.5f)
                Box(bt, new Vector3(0, y, z + 0.25f), new Vector3(wd, 0.1f, 0.46f), Random.value < 0.2f ? dark : wood);
            foreach (float sx in new[] { -1f, 1f })
            {
                float px = sx * (wd / 2f - 0.08f);
                Box(bt, new Vector3(px, y - 0.25f, 0), new Vector3(0.18f, 0.3f, len), dark);
                Box(bt, new Vector3(px, y + 0.95f, 0), new Vector3(0.09f, 0.09f, len), wood);
                Box(bt, new Vector3(px, y + 0.5f, 0), new Vector3(0.06f, 0.06f, len), wood);
                for (float z = -len / 2f + 0.4f; z < len / 2f; z += 2.2f) Box(bt, new Vector3(px, y + 0.45f, z), new Vector3(0.14f, 1f, 0.14f), dark);
                var rc = new GameObject("Перила моста").AddComponent<BoxCollider>(); rc.transform.SetParent(bt, false);
                rc.center = new Vector3(px, y + 0.8f, 0); rc.size = new Vector3(0.12f, 1.3f, len - 1.4f);
            }
            for (float z = -len / 2f + 2.5f; z < len / 2f - 2f; z += 4.4f)
                foreach (float sx in new[] { -1f, 1f })
                    Prim(PrimitiveType.Cylinder, bt, new Vector3(sx * 0.9f, (y - 3f) / 2f, z), new Vector3(0.3f, (y + 3f) / 2f, 0.3f), dark);
            Box(bt, new Vector3(0, y - 0.18f, len / 2f + 0.3f), new Vector3(wd, 0.2f, 0.7f), wood);
            Box(bt, new Vector3(0, y - 0.18f, -len / 2f - 0.3f), new Vector3(wd, 0.2f, 0.7f), wood);
            LampPost(bt, bt.TransformPoint(new Vector3(wd / 2f - 0.1f, y, len / 2f - 0.4f)), 1.9f);
            LampPost(bt, bt.TransformPoint(new Vector3(-wd / 2f + 0.1f, y, -len / 2f + 0.4f)), 1.9f);
            spots.Add(new FishingSpot { name = "Мост через реку", pos = new Vector3(mid.x, y + 0.2f, mid.y), yaw = 0f });
        }

        // ---------------- ДОМА ----------------
        void House(Transform parent, Vector3 pos, float yaw, float w, float d, float hgt, Color wall, Color roofC, bool chimney, string sign = null)
        {
            var h = new GameObject(sign != null ? "Здание: " + sign : "Дом").transform;
            h.SetParent(parent, false);
            h.position = pos; h.rotation = Quaternion.Euler(0, yaw, 0);
            var wm = ProcTex.Textured(LogTex(wall), Color.white, 0.08f, new Vector2(Mathf.Max(w, d) / 3f, hgt / 1.28f));
            var logM = ProcTex.Textured(LogTex(wall), new Color(0.9f, 0.9f, 0.9f), 0.05f, new Vector2(1f, 2f));
            Box(h, new Vector3(0, 0.15f, 0), new Vector3(w + 0.25f, 0.4f, d + 0.25f), Mats.Lit(86, 84, 78, 0.05f));
            Box(h, new Vector3(0, hgt / 2f + 0.2f, 0), new Vector3(w, hgt, d), wm, true);
            int lv = 0;
            for (float yy = 0.5f; yy < hgt; yy += 0.42f, lv++)   // выступающие концы брёвен на углах
            {
                if (lv % 2 == 0)
                    foreach (float sz in new[] { -1f, 1f })
                        Prim(PrimitiveType.Cylinder, h, new Vector3(0, yy + 0.2f, sz * d / 2f), new Vector3(0.36f, (w + 0.5f) / 2f, 0.36f), logM, false, new Vector3(0, 0, 90));
                else
                    foreach (float sx in new[] { -1f, 1f })
                        Prim(PrimitiveType.Cylinder, h, new Vector3(sx * w / 2f, yy + 0.2f, 0), new Vector3(0.36f, (d + 0.5f) / 2f, 0.36f), logM, false, new Vector3(90, 0, 0));
            }
            var roof = new GameObject("Крыша"); roof.transform.SetParent(h, false);
            roof.transform.localPosition = new Vector3(0, hgt + 0.2f, 0);
            roof.AddComponent<MeshFilter>().sharedMesh = RoofMesh(w, d, w * 0.36f, 0.6f);
            roof.AddComponent<MeshRenderer>().sharedMaterial = ProcTex.Textured(ShingleTex(roofC * 1.6f), Color.white, 0.1f, Vector2.one);
            Box(h, new Vector3(0, hgt + w * 0.36f + 0.25f, 0), new Vector3(0.18f, 0.16f, d + 1.4f), Mats.Lit(40, 32, 26, 0.1f));   // конёк
            Box(h, new Vector3(0, 1.15f, d / 2f + 0.04f), new Vector3(0.95f, 1.9f, 0.1f), Mats.Lit(60, 38, 22, 0.1f));
            var frame = Mats.Lit(70, 48, 30, 0.1f);
            var shut = Mats.Lit(46, 70, 66, 0.1f);
            foreach (float sx in new[] { -1f, 1f })
            {
                float wx = sx * w * 0.3f;
                Box(h, new Vector3(wx, 1.6f, d / 2f + 0.02f), new Vector3(1.0f, 1.0f, 0.08f), frame);
                Box(h, new Vector3(wx, 1.6f, d / 2f + 0.06f), new Vector3(0.78f, 0.78f, 0.05f), winGlow);
                Box(h, new Vector3(wx + sx * 0.62f, 1.6f, d / 2f + 0.06f), new Vector3(0.3f, 0.96f, 0.05f), shut);
                Box(h, new Vector3(wx - sx * 0.62f, 1.6f, d / 2f + 0.06f), new Vector3(0.3f, 0.96f, 0.05f), shut);
                windowPos.Add(h.TransformPoint(new Vector3(wx, 1.6f, d / 2f + 0.4f)));
            }
            Box(h, new Vector3(w / 2f + 0.03f, 1.6f, 0), new Vector3(0.08f, 0.9f, 0.9f), winGlow);
            if (chimney) Box(h, new Vector3(w * 0.25f, hgt + w * 0.3f, -d * 0.15f), new Vector3(0.6f, w * 0.5f, 0.6f), Mats.Lit(72, 60, 56, 0.05f));
            Box(h, new Vector3(0, 0.14f, d / 2f + 0.9f), new Vector3(2.2f, 0.18f, 1.5f), Mats.Lit(96, 72, 48, 0.08f));
            LampPost(h, h.TransformPoint(new Vector3(1.3f, 0.2f, d / 2f + 1.5f)), 1.7f);
            if (sign != null) Sign(h, new Vector3(0, hgt - 0.1f, d / 2f + 0.12f), Mathf.Min(w * 0.85f, 5.6f), sign);
        }

        void Yard(Transform v, Vector4 b)
        {
            float hw = b.z * 0.5f + 4.5f, hd = b.w * 0.5f + 4f, cx = b.x, cz = b.y;
            var tl = new Vector3(cx - hw, 0, cz - hd); var tr = new Vector3(cx + hw, 0, cz - hd);
            var bl = new Vector3(cx - hw, 0, cz + hd); var br = new Vector3(cx + hw, 0, cz + hd);
            Fence(v, tl, tr); Fence(v, tl, bl); Fence(v, tr, br);
            Fence(v, bl, new Vector3(cx - 2.2f, 0, cz + hd)); Fence(v, br, new Vector3(cx + 2.2f, 0, cz + hd));
        }

        void BuildMarket(Transform v, Vector4 b)
        {
            var m = new GameObject("Здание: Рыбный рынок").transform; m.SetParent(v, false);
            float cx = b.x, cz = b.y, w = b.z, d = b.w, gy = Ground(cx, cz);
            var wood = Mats.Lit(96, 70, 46, 0.08f); var dark = Mats.Lit(58, 42, 28, 0.08f);
            Box(m, new Vector3(cx, gy + 0.1f, cz), new Vector3(w + 1f, 0.2f, d + 1f), Mats.Lit(84, 66, 48, 0.05f));
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    Box(m, new Vector3(cx + sx * (w / 2f - 0.2f), gy + 1.5f, cz + sz * (d / 2f - 0.2f)), new Vector3(0.3f, 3f, 0.3f), dark, true);
            var back = Box(m, new Vector3(cx, gy + 1.5f, cz - d / 2f + 0.1f), new Vector3(w, 3f, 0.2f), wood, true);
            var roof = new GameObject("Крыша рынка"); roof.transform.SetParent(m, false);
            roof.transform.position = new Vector3(cx, gy + 3f, cz);
            roof.AddComponent<MeshFilter>().sharedMesh = RoofMesh(w, d, 1.7f, 0.9f);
            roof.AddComponent<MeshRenderer>().sharedMaterial = Mats.Lit(52, 46, 40, 0.1f);
            Box(m, new Vector3(cx, gy + 2.75f, cz + d / 2f - 0.15f), new Vector3(w, 0.35f, 0.25f), dark);
            foreach (float tx in new[] { -w * 0.27f, w * 0.27f })
            {
                Box(m, new Vector3(cx + tx, gy + 0.95f, cz + 0.4f), new Vector3(w * 0.42f, 0.1f, 1.3f), wood, true);
                foreach (float lx in new[] { -1f, 1f }) Box(m, new Vector3(cx + tx + lx * w * 0.19f, gy + 0.45f, cz + 0.4f), new Vector3(0.12f, 0.9f, 1.1f), dark);
            }
            for (int i = 0; i < 6; i++)
                Box(m, new Vector3(cx - w * 0.4f + i * 0.75f, gy + 0.3f + (i % 2) * 0.35f, cz - d / 2f + 0.9f), new Vector3(0.7f, 0.5f, 0.55f), wood, true);
            for (int i = 0; i < 3; i++)
                Prim(PrimitiveType.Cylinder, m, new Vector3(cx + w * 0.4f - i * 0.8f, gy + 0.5f, cz - d / 2f + 0.8f), new Vector3(0.6f, 0.5f, 0.6f), dark, true);
            HangLamp(m, new Vector3(cx - w * 0.35f, gy + 2.5f, cz + d / 2f - 0.5f));
            HangLamp(m, new Vector3(cx, gy + 2.5f, cz + d / 2f - 0.5f));
            HangLamp(m, new Vector3(cx + w * 0.35f, gy + 2.5f, cz + d / 2f - 0.5f));
            Sign(m, new Vector3(cx, gy + 3.25f, cz + d / 2f + 0.1f), Mathf.Min(w * 0.7f, 6f), "Рыбный рынок");
            Box(m, new Vector3(cx, gy + 2.75f, cz + d / 2f - 0.15f), new Vector3(0.05f, 0.05f, 0.05f), dark);
        }

        void BuildCafe(Transform v, Vector4 b, Color wall, Color roofC)
        {
            var c = new Vector3(b.x, 0, b.y); c.y = Ground(c.x, c.z);
            House(v, c, 0f, b.z * 0.8f, b.w * 0.75f, 3.4f, wall, roofC, true, "Кафе");
            var m = new GameObject("Веранда кафе").transform; m.SetParent(v, false);
            var wood = Mats.Lit(112, 86, 58, 0.08f); var dark = Mats.Lit(62, 46, 32, 0.08f);
            float vz = b.y + b.w * 0.375f + 3.2f, vy = 1.2f, vw = b.z, vd = 5.2f;
            var deck = new GameObject("Настил веранды"); deck.transform.SetParent(m, false);
            var bc = deck.AddComponent<BoxCollider>(); bc.center = new Vector3(b.x, vy - 0.07f, vz); bc.size = new Vector3(vw, 0.14f, vd);
            for (float zz = vz - vd / 2f; zz < vz + vd / 2f; zz += 0.5f)
                Box(m, new Vector3(b.x, vy, zz + 0.25f), new Vector3(vw, 0.1f, 0.46f), Random.value < 0.15f ? dark : wood);
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    Prim(PrimitiveType.Cylinder, m, new Vector3(b.x + sx * (vw / 2f - 0.2f), (vy - 2f) / 2f + 0.3f, vz + sz * (vd / 2f - 0.2f)), new Vector3(0.22f, (vy + 2.6f) / 2f, 0.22f), dark);
            foreach (float sx in new[] { -1f, 1f })
            {
                Box(m, new Vector3(b.x + sx * (vw / 2f - 0.1f), vy + 0.95f, vz), new Vector3(0.08f, 0.08f, vd), wood);
                Box(m, new Vector3(b.x + sx * (vw / 2f - 0.1f), vy + 0.5f, vz), new Vector3(0.06f, 0.06f, vd), wood);
                var rc = new GameObject("Перила веранды").AddComponent<BoxCollider>(); rc.transform.SetParent(m, false);
                rc.center = new Vector3(b.x + sx * (vw / 2f - 0.1f), vy + 0.7f, vz); rc.size = new Vector3(0.1f, 1.2f, vd);
            }
            Box(m, new Vector3(b.x, vy + 0.95f, vz + vd / 2f - 0.1f), new Vector3(vw, 0.08f, 0.08f), wood);
            Box(m, new Vector3(b.x, vy + 0.5f, vz + vd / 2f - 0.1f), new Vector3(vw, 0.06f, 0.06f), wood);
            var fc = new GameObject("Ограждение веранды").AddComponent<BoxCollider>(); fc.transform.SetParent(m, false);
            fc.center = new Vector3(b.x, vy + 0.7f, vz + vd / 2f - 0.1f); fc.size = new Vector3(vw, 1.2f, 0.1f);
            for (int i = 0; i < 4; i++)
            {
                float tx = b.x - vw * 0.33f + (i % 2) * vw * 0.33f * 1.3f, tz = vz - 0.4f + (i / 2) * 1.8f;
                Box(m, new Vector3(tx, vy + 0.8f, tz), new Vector3(0.95f, 0.06f, 0.95f), dark);
                Prim(PrimitiveType.Cylinder, m, new Vector3(tx, vy + 0.4f, tz), new Vector3(0.12f, 0.4f, 0.12f), dark);
                foreach (float cx in new[] { -0.75f, 0.75f }) Box(m, new Vector3(tx + cx, vy + 0.45f, tz), new Vector3(0.45f, 0.08f, 0.45f), wood);
            }
            foreach (float sx in new[] { -1f, 1f }) HangLamp(m, new Vector3(b.x + sx * (vw / 2f - 0.6f), vy + 2.4f, vz + vd / 2f - 0.6f));
            HangLamp(m, new Vector3(b.x, vy + 2.4f, vz));
        }

        void BuildVillage(Transform env)
        {
            var v = new GameObject("Посёлок").transform; v.SetParent(env, false);
            var walls = new[] { new Color(0.30f, 0.21f, 0.14f), new Color(0.36f, 0.26f, 0.17f), new Color(0.27f, 0.2f, 0.14f), new Color(0.33f, 0.24f, 0.15f), new Color(0.4f, 0.3f, 0.2f) };
            var roofs = new[] { new Color(0.2f, 0.19f, 0.18f), new Color(0.26f, 0.23f, 0.2f), new Color(0.22f, 0.2f, 0.17f) };
            var s = CimlaMap.Shop; var sp = new Vector3(s.x, 0, s.y); sp.y = Ground(sp.x, sp.z);
            House(v, sp, 0f, s.z, s.w, 3.3f, walls[1], roofs[0], true, "Рыбный магазин");
            Yard(v, s);
            BuildMarket(v, CimlaMap.Market);
            BuildCafe(v, CimlaMap.Cafe, walls[4], roofs[1]);
            for (int i = 0; i < CimlaMap.Houses.Length; i++)
            {
                var b = CimlaMap.Houses[i]; var c = new Vector3(b.x, 0, b.y); c.y = Ground(c.x, c.z);
                House(v, c, Random.Range(-6f, 6f), b.z, b.w, Random.Range(2.9f, 3.4f), walls[(i * 2) % walls.Length], roofs[i % roofs.Length], i % 2 == 0);
                Yard(v, b);
                if (i % 2 == 0) Garden(v, new Vector3(c.x + 3f, 0, c.z - b.w * 0.5f - 2.2f));
                if (i % 2 == 1) Shed(v, new Vector3(c.x - b.z * 0.5f - 2.6f, 0, c.z - 2f));
                if (i % 3 == 0) Woodpile(v, new Vector3(c.x - b.z * 0.5f - 1.8f, 0, c.z + 2.5f));
            }
        }

        void Fence(Transform parent, Vector3 a, Vector3 b)
        {
            var wood = Mats.Lit(150, 120, 80, 0.1f);
            var dir = b - a; float len = dir.magnitude; dir.y = 0; dir.Normalize();
            int n = Mathf.Max(1, Mathf.RoundToInt(len / 1.6f));
            var seg = new GameObject("Забор"); seg.transform.SetParent(parent, false);
            var mid = (a + b) / 2f; mid.y = Ground(mid.x, mid.z);
            var bc = seg.AddComponent<BoxCollider>();
            seg.transform.position = mid; seg.transform.rotation = Quaternion.LookRotation(dir);
            bc.center = new Vector3(0, 0.55f, 0); bc.size = new Vector3(0.12f, 1.1f, len);
            for (int i = 0; i <= n; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)n);
                float gy = Ground(p.x, p.z);
                Box(parent, new Vector3(p.x, gy + 0.55f, p.z), new Vector3(0.12f, 1.1f, 0.12f), wood);
                if (i < n)
                {
                    var q = Vector3.Lerp(a, b, (i + 0.5f) / n);
                    float qy = Ground(q.x, q.z);
                    var rot = Quaternion.LookRotation(dir).eulerAngles;
                    Box(parent, new Vector3(q.x, qy + 0.85f, q.z), new Vector3(0.05f, 0.1f, len / n), wood, false, rot);
                    Box(parent, new Vector3(q.x, qy + 0.45f, q.z), new Vector3(0.05f, 0.1f, len / n), wood, false, rot);
                }
            }
        }

        void Garden(Transform parent, Vector3 c)
        {
            float gy = Ground(c.x, c.z);
            var soil = Mats.Lit(70, 48, 32, 0.05f);
            var green = Mats.Lit(70, 130, 50, 0.1f);
            var green2 = Mats.Lit(110, 160, 60, 0.1f);
            Box(parent, new Vector3(c.x, gy + 0.08f, c.z), new Vector3(5f, 0.2f, 3f), soil);
            for (int i = 0; i < 5; i++)
                for (int j = 0; j < 4; j++)
                    Prim(PrimitiveType.Sphere, parent, new Vector3(c.x - 2f + i, gy + 0.32f, c.z - 1.1f + j * 0.7f), new Vector3(0.45f, 0.32f, 0.45f), (i + j) % 2 == 0 ? green : green2);
        }

        void Shed(Transform parent, Vector3 p)
        {
            p.y = Ground(p.x, p.z);
            var s = new GameObject("Сарай").transform; s.SetParent(parent, false); s.position = p; s.rotation = Quaternion.Euler(0, Random.Range(-10, 10), 0);
            Box(s, new Vector3(0, 1.15f, 0), new Vector3(3.2f, 2.3f, 2.8f), Mats.Lit(110, 90, 65, 0.05f), true);
            var r = new GameObject("Крыша"); r.transform.SetParent(s, false); r.transform.localPosition = new Vector3(0, 2.3f, 0);
            r.AddComponent<MeshFilter>().sharedMesh = RoofMesh(3.2f, 2.8f, 0.9f, 0.3f);
            r.AddComponent<MeshRenderer>().sharedMaterial = Mats.Lit(70, 70, 75, 0.2f);
            Box(s, new Vector3(0, 0.9f, 1.42f), new Vector3(1.2f, 1.7f, 0.08f), Mats.Lit(70, 50, 32, 0.1f));
        }

        void Woodpile(Transform parent, Vector3 p)
        {
            p.y = Ground(p.x, p.z);
            var wp = new GameObject("Поленница").transform; wp.SetParent(parent, false); wp.position = p;
            var m = Mats.Lit(150, 110, 70, 0.05f);
            var col = new GameObject("Коллайдер").AddComponent<BoxCollider>(); col.transform.SetParent(wp, false);
            col.center = new Vector3(0, 0.5f, 0); col.size = new Vector3(2f, 1f, 0.8f);
            for (int row = 0; row < 3; row++)
                for (int i = 0; i < 5 - row; i++)
                    Prim(PrimitiveType.Cylinder, wp, new Vector3(-0.8f + i * 0.4f + row * 0.2f, 0.18f + row * 0.32f, 0), new Vector3(0.3f, 0.4f, 0.3f), m, false, new Vector3(0, 0, 90)).transform.localEulerAngles = new Vector3(90, 0, 0);
        }

        // ---------------- РАСТИТЕЛЬНОСТЬ ----------------
        void Tree(Transform parent, Vector3 p, float s, bool pine)
        {
            if (pine) PineTree(parent, p, s);
            else LeafTree(parent, p, s, Random.value < 0.4f ? 0 : 1);
        }

        void PineTree(Transform parent, Vector3 p, float s)
        {
            p.y = Ground(p.x, p.z) - 0.1f;
            var t = new GameObject("Ель").transform;
            t.SetParent(parent, false); t.position = p; t.rotation = Quaternion.Euler(0, Random.Range(0, 360f), 0);
            float g = Random.Range(0.85f, 1.15f);
            Prim(PrimitiveType.Cylinder, t, new Vector3(0, 1.5f * s, 0), new Vector3(0.45f * s, 1.5f * s, 0.45f * s), barkOak, true);
            var gm = Mats.Lit(new Color(0.07f * g, 0.22f * g, 0.1f * g), 0.1f);
            for (int k = 0; k < 5; k++)
            {
                float y = (1.5f + k * 1.25f) * s, r = (4.4f - k * 0.75f) * s;
                Cone(t, new Vector3(0, y, 0), new Vector3(r, 2.4f * s, r), gm);
            }
        }

        // kind: 0 — берёза, 1 — дуб/липа, 2 — ива. Крона из карточек с листьями (склеены в общие меши)
        void LeafTree(Transform parent, Vector3 p, float s, int kind)
        {
            p.y = Ground(p.x, p.z) - 0.1f;
            var t = new GameObject(kind == 0 ? "Берёза" : kind == 2 ? "Ива" : "Дерево").transform;
            t.SetParent(parent, false); t.position = p;
            var bark = kind == 0 ? barkBirch : barkOak;
            float trunkH = (kind == 0 ? 4.4f : kind == 2 ? 2.4f : 3.3f) * s;
            float dia = (kind == 0 ? 0.3f : kind == 2 ? 0.7f : 0.6f) * s;
            Prim(PrimitiveType.Cylinder, t, new Vector3(0, trunkH * 0.3f, 0), new Vector3(dia * 1.25f, trunkH * 0.3f, dia * 1.25f), bark, true);
            Prim(PrimitiveType.Cylinder, t, new Vector3(0, trunkH * 0.65f, 0), new Vector3(dia, trunkH * 0.4f, dia), bark);
            int branches = Random.Range(3, 6);
            for (int i = 0; i < branches; i++)
            {
                var b = new GameObject("Ветка").transform; b.SetParent(t, false);
                b.localPosition = new Vector3(0, trunkH * Random.Range(0.55f, 0.95f), 0);
                b.localRotation = Quaternion.Euler(0, Random.Range(0, 360f), 0) * Quaternion.Euler(Random.Range(40f, 70f), 0, 0);
                float len = Random.Range(1.2f, 2.2f) * s;
                Prim(PrimitiveType.Cylinder, b, new Vector3(0, len * 0.5f, 0), new Vector3(dia * 0.35f, len * 0.5f, dia * 0.35f), bark);
            }
            float R = (kind == 0 ? 1.9f : kind == 2 ? 2.8f : 2.8f) * s;
            var center = p + new Vector3(0, trunkH + R * 0.45f, 0);
            int clusters = Game.S.quality == 0 ? 9 : Game.S.quality == 1 ? 13 : 17;
            var oak = Random.value < 0.5f ? cbOak : cbOak2;
            var leaf = kind == 0 ? cbBirch : oak;
            for (int i = 0; i < clusters; i++)
            {
                var o = Random.insideUnitSphere; o = new Vector3(o.x * R, o.y * R * 0.75f, o.z * R);
                var pos = center + o; float sz = Random.Range(2.3f, 3.4f) * s * (kind == 0 ? 0.85f : 1f);
                var nrm = (o.normalized * 0.7f + Vector3.up * 0.3f).normalized;
                float yaw = Random.Range(0f, 180f);
                leaf.Add(pos, yaw, 0f, sz, sz, nrm); leaf.Add(pos, yaw + 90f, 0f, sz, sz, nrm); leaf.Add(pos, yaw, Random.Range(70f, 95f), sz, sz, Vector3.up);
            }
            if (kind == 2)
            {
                int strands = Game.S.quality == 0 ? 10 : 16;
                for (int i = 0; i < strands; i++)
                {
                    float a = i / (float)strands * Mathf.PI * 2f + Random.Range(-0.2f, 0.2f), rr = Random.Range(1.4f, 2.9f) * s;
                    var pos = p + new Vector3(Mathf.Cos(a) * rr, trunkH + 0.6f * s - 1.3f * s, Mathf.Sin(a) * rr);
                    var nrm = new Vector3(Mathf.Cos(a), 0.2f, Mathf.Sin(a)).normalized;
                    float yaw = a * Mathf.Rad2Deg + 90f;
                    cbWillow.Add(pos, yaw, 0f, 1.9f * s, 3.6f * s, nrm); cbWillow.Add(pos, yaw + 90f, 0f, 1.6f * s, 3.2f * s, nrm);
                }
            }
        }

        void Bush(Transform parent, Vector3 p, float s)
        {
            p.y = Ground(p.x, p.z);
            var b = Random.value < 0.5f ? cbOak : cbOak2;
            for (int i = 0; i < 5; i++)
            {
                var o = new Vector3(Random.Range(-0.6f, 0.6f) * s, Random.Range(0.35f, 0.9f) * s, Random.Range(-0.6f, 0.6f) * s);
                float sz = Random.Range(1.1f, 1.7f) * s, yaw = Random.Range(0f, 180f);
                var nrm = (o.normalized * 0.6f + Vector3.up * 0.4f).normalized;
                b.Add(p + o, yaw, 0f, sz, sz, nrm); b.Add(p + o, yaw + 90f, 0f, sz, sz, nrm);
            }
        }

        // ---------------- РАСТИТЕЛЬНОСТЬ ----------------
        void Tree(Transform parent, Vector3 p, float s, bool pine)
        {
            p.y = Ground(p.x, p.z) - 0.1f;
            var t = new GameObject(pine ? "Ель" : "Дерево").transform;
            t.SetParent(parent, false); t.position = p; t.rotation = Quaternion.Euler(0, Random.Range(0, 360f), 0);
            var bark = Mats.Lit(pine ? new Color(0.30f, 0.20f, 0.12f) : new Color(0.38f, 0.28f, 0.2f), 0.05f);
            float g = Random.Range(0.85f, 1.15f);
            if (pine)
            {
                Prim(PrimitiveType.Cylinder, t, new Vector3(0, 1.5f * s, 0), new Vector3(0.45f * s, 1.5f * s, 0.45f * s), bark, true);
                var gm = Mats.Lit(new Color(0.10f * g, 0.30f * g, 0.14f * g), 0.1f);
                Cone(t, new Vector3(0, 1.8f * s, 0), new Vector3(4.2f * s, 3.2f * s, 4.2f * s), gm);
                Cone(t, new Vector3(0, 3.4f * s, 0), new Vector3(3.2f * s, 3f * s, 3.2f * s), gm);
                Cone(t, new Vector3(0, 5.0f * s, 0), new Vector3(2.2f * s, 2.8f * s, 2.2f * s), gm);
            }
            else
            {
                Prim(PrimitiveType.Cylinder, t, new Vector3(0, 1.7f * s, 0), new Vector3(0.5f * s, 1.7f * s, 0.5f * s), bark, true);
                var gm = Mats.Lit(new Color(0.20f * g, 0.42f * g, 0.14f * g), 0.1f);
                var gm2 = Mats.Lit(new Color(0.28f * g, 0.5f * g, 0.18f * g), 0.1f);
                Prim(PrimitiveType.Sphere, t, new Vector3(0, 4.4f * s, 0), new Vector3(4.2f * s, 3.4f * s, 4.2f * s), gm);
                Prim(PrimitiveType.Sphere, t, new Vector3(1.4f * s, 3.7f * s, 0.6f * s), new Vector3(2.8f * s, 2.4f * s, 2.8f * s), gm2);
                Prim(PrimitiveType.Sphere, t, new Vector3(-1.3f * s, 3.9f * s, -0.7f * s), new Vector3(3f * s, 2.6f * s, 3f * s), gm2);
            }
        }

        void Bush(Transform parent, Vector3 p, float s)
        {
            p.y = Ground(p.x, p.z);
            float g = Random.Range(0.8f, 1.2f);
            var m = Mats.Lit(new Color(0.18f * g, 0.38f * g, 0.13f * g), 0.1f);
            var b = new GameObject("Куст").transform; b.SetParent(parent, false); b.position = p;
            for (int i = 0; i < 3; i++)
                Prim(PrimitiveType.Sphere, b, new Vector3(Random.Range(-0.5f, 0.5f) * s, 0.45f * s, Random.Range(-0.5f, 0.5f) * s), new Vector3(1.2f, 0.9f, 1.2f) * s * Random.Range(0.8f, 1.1f), m);
        }

        // ---------------- РАСТИТЕЛЬНОСТЬ ----------------
        void BuildVegetation(Transform env)
        {
            var veg = new GameObject("Растительность").transform; veg.SetParent(env, false);
            int q = Game.S.quality;
            barkOak = ProcTex.Textured(ProcTex.Bark(new Color(0.46f, 0.34f, 0.24f), false), Color.white, 0.05f, new Vector2(1f, 2f));
            barkBirch = ProcTex.Textured(ProcTex.Bark(new Color(0.92f, 0.92f, 0.88f), true), Color.white, 0.05f, new Vector2(1f, 2f));
            cbOak = new CardBatch(veg, Mats.Foliage(ProcTex.LeafCard(new Color(0.1f, 0.28f, 0.09f), new Color(0.22f, 0.42f, 0.13f), 11), Color.white, 0.45f, 0.12f, 1.0f, 0.05f), "Листва");
            cbOak2 = new CardBatch(veg, Mats.Foliage(ProcTex.LeafCard(new Color(0.18f, 0.34f, 0.1f), new Color(0.38f, 0.52f, 0.16f), 12), Color.white, 0.45f, 0.12f, 1.0f, 0.05f), "Листва светлая");
            cbBirch = new CardBatch(veg, Mats.Foliage(ProcTex.LeafCard(new Color(0.3f, 0.45f, 0.14f), new Color(0.55f, 0.65f, 0.22f), 13, 110, 7f), Color.white, 0.45f, 0.14f, 1.1f, 0.06f), "Листва берёз");
            cbWillow = new CardBatch(veg, Mats.Foliage(ProcTex.WillowCard(new Color(0.22f, 0.36f, 0.12f), new Color(0.5f, 0.62f, 0.22f), 14), Color.white, 0.4f, 0.16f, 0.9f, 0.04f), "Ива");
            int trees = q == 0 ? 90 : q == 1 ? 140 : 200, placed = 0, guard = 0;
            var tpos = new List<Vector2>();
            while (placed < trees && guard++ < 9000)
            {
                float x = Random.Range(-108f, 108f), z = Random.Range(-60f, 122f);
                float h = H(x, z);
                if (h < 1.0f || Blocked(x, z)) continue;
                if (CimlaMap.InVillage(x, z) && Random.value < 0.8f) continue;
                bool tooClose = false;
                foreach (var t in tpos) if ((t - new Vector2(x, z)).sqrMagnitude < 20f) { tooClose = true; break; }
                if (tooClose) continue;
                tpos.Add(new Vector2(x, z));
                Tree(veg, new Vector3(x, 0, z), Random.Range(0.9f, 1.5f), z < -38f ? Random.value < 0.55f : Random.value < 0.2f);
                placed++;
            }
            int bushes = 0; guard = 0;
            int maxB = q == 0 ? 70 : q == 1 ? 110 : 160;
            while (bushes < maxB && guard++ < 5000)
            {
                float x = Random.Range(-105f, 105f), z = Random.Range(-60f, 60f);
                float h = H(x, z);
                if (h < 1.0f || Blocked(x, z)) continue;
                Bush(veg, new Vector3(x, 0, z), Random.Range(0.8f, 1.5f));
                bushes++;
            }
            int willows = q == 0 ? 8 : 14; guard = 0; int wp = 0;
            while (wp < willows && guard++ < 3000)
            {
                float x = Random.Range(-96f, 96f), z = CimlaMap.Shore(x) - Random.Range(1.0f, 4.0f);
                if (H(x, z) < 0.7f || Blocked(x, z)) continue;
                LeafTree(veg, new Vector3(x, 0, z), Random.Range(1.0f, 1.4f), 2); wp++;
            }
            BuildGrass(veg);
            BuildReeds(veg);
            BuildLilies(veg);
            cbOak.Flush(); cbOak2.Flush(); cbBirch.Flush(); cbWillow.Flush();
        }

        // Густая трава: пучки-карточки на суше (кроме тропинок и построек)
        void BuildGrass(Transform parent)
        {
            var gb = new CardBatch(parent, Mats.Foliage(ProcTex.GrassTuft(), Color.white, 0.4f, 0.1f, 1.4f), "Трава");
            int q = Game.S.quality, n = q == 0 ? 1600 : q == 1 ? 2800 : 4200, made = 0, guard = 0;
            var bl = Buildings();
            while (made < n && guard++ < n * 6)
            {
                float x = Random.Range(-98f, 98f), z = Random.Range(-58f, 62f);
                float h = H(x, z);
                if (h < 1.05f || CimlaMap.DistToPaths(x, z) < 1.3f) continue;
                bool inB = false;
                foreach (var b in bl) if (Mathf.Abs(x - b.x) < b.z * 0.5f + 1f && Mathf.Abs(z - b.y) < b.w * 0.5f + 1f) { inB = true; break; }
                if (inB) continue;
                float sz = Random.Range(0.9f, 1.6f), hh = sz * Random.Range(0.6f, 0.95f);
                gb.AddCross(new Vector3(x, Ground(x, z) + hh * 0.45f, z), Random.Range(0f, 180f), sz, hh, Vector3.up);
                made++;
            }
            gb.Flush();
        }

        // Плотные высокие камыши: перекрёстные карточки с початками, склеены в несколько мешей; по озеру и вдоль реки
        void BuildReeds(Transform parent)
        {
            var cb = new CardBatch(parent, Mats.Foliage(ProcTex.ReedCard(), Color.white, 0.4f, 0.07f, 1.2f), "Камыши");
            int q = Game.S.quality;
            int spots = q == 0 ? 500 : q == 1 ? 850 : 1300, made = 0, guard = 0;
            while (made < spots && guard++ < 60000)
            {
                float x = Random.Range(-98f, 98f);
                float z = CimlaMap.Shore(x) + Random.Range(1.6f, 7.5f);
                float h = H(x, z);
                if (h > -0.1f || h < -1.5f || Blocked(x, z)) continue;
                if (Mathf.PerlinNoise(x * 0.07f + 40f, z * 0.07f + 40f) < 0.3f && Random.value < 0.8f) continue;
                ReedClump(cb, x, z);
                made++;
            }
            // вдоль реки
            var rp = CimlaMap.RiverPts; int rmade = 0; guard = 0;
            while (rmade < spots / 4 && guard++ < 20000)
            {
                int sg = Random.Range(0, rp.Length - 1);
                var pt = Vector2.Lerp(rp[sg], rp[sg + 1], Random.value);
                var dir = (rp[sg + 1] - rp[sg]).normalized; var nr = new Vector2(-dir.y, dir.x);
                var pos = pt + nr * (Random.value < 0.5f ? -1f : 1f) * Random.Range(2.3f, 4.6f);
                float h = H(pos.x, pos.y);
                if (h > -0.1f || h < -1.6f || Vector2.Distance(pos, new Vector2(-69f, -1.4f)) < 6f) continue;
                ReedClump(cb, pos.x, pos.y);
                rmade++;
            }
            cb.Flush();
        }

        void ReedClump(CardBatch cb, float x, float z)
        {
            for (int c = 0; c < 3; c++)
            {
                float rx = x + Random.Range(-0.9f, 0.9f), rz = z + Random.Range(-0.9f, 0.9f);
                float hh = Random.Range(2.0f, 3.2f), ww = Random.Range(1.3f, 2.1f), yaw = Random.Range(0f, 180f);
                var center = new Vector3(rx, -0.3f + hh * 0.5f, rz);
                cb.Add(center, yaw, 0f, ww, hh, Vector3.up); cb.Add(center, yaw + 90f, 0f, ww, hh, Vector3.up);
            }
        }

        // Кувшинки: круглые листья одним мешом + белые цветки
        void BuildLilies(Transform parent)
        {
            var padMat = Mats.Lit(46, 104, 42, 0.5f); var flMat = Mats.Lit(245, 228, 238, 0.3f);
            int q = Game.S.quality;
            int clusters = q == 0 ? 25 : q == 1 ? 45 : 70, made = 0, guard = 0;
            var pv = new List<Vector3>(); var pt = new List<int>(); var fv = new List<Vector3>(); var ft = new List<int>();
            while (made < clusters && guard++ < 20000)
            {
                float x = Random.Range(-95f, 95f), z = CimlaMap.Shore(x) + Random.Range(5f, 22f);
                float h = H(x, z);
                if (h > -0.5f || h < -4f || Blocked(x, z)) continue;
                if (Mathf.PerlinNoise(x * 0.06f + 10f, z * 0.06f + 90f) < 0.45f) continue;
                int count = Random.Range(8, 15);
                for (int i = 0; i < count; i++)
                {
                    float rx = x + Random.Range(-2.5f, 2.5f), rz = z + Random.Range(-2.5f, 2.5f);
                    float hr = H(rx, rz); if (hr > -0.4f || hr < -4.5f || Blocked(rx, rz)) continue;
                    float r = Random.Range(0.3f, 0.55f); int i0 = pv.Count;
                    pv.Add(new Vector3(rx, 0.04f, rz));
                    for (int k = 0; k < 8; k++) { float a = k / 8f * Mathf.PI * 2f; pv.Add(new Vector3(rx + Mathf.Cos(a) * r, 0.04f, rz + Mathf.Sin(a) * r)); }
                    for (int k = 0; k < 8; k++) { pt.Add(i0); pt.Add(i0 + 1 + (k + 1) % 8); pt.Add(i0 + 1 + k); }
                    if (Random.value < 0.3f)
                    {
                        int f0 = fv.Count; float fr = 0.12f;
                        fv.Add(new Vector3(rx, 0.2f, rz));
                        for (int k = 0; k < 5; k++) { float a = k / 5f * Mathf.PI * 2f; fv.Add(new Vector3(rx + Mathf.Cos(a) * fr, 0.07f, rz + Mathf.Sin(a) * fr)); }
                        for (int k = 0; k < 5; k++) { ft.Add(f0); ft.Add(f0 + 1 + (k + 1) % 5); ft.Add(f0 + 1 + k); ft.Add(f0); ft.Add(f0 + 1 + k); ft.Add(f0 + 1 + (k + 1) % 5); }
                    }
                }
                made++;
            }
            MakeMesh(parent, "Листья кувшинок", pv, pt, padMat);
            MakeMesh(parent, "Цветки кувшинок", fv, ft, flMat);
        }

        static void MakeMesh(Transform parent, string name, List<Vector3> v, List<int> t, Material m)
        {
            if (v.Count == 0) return;
            var mesh = new Mesh(); mesh.name = name;
            if (v.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = m; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void BuildShoreProps(Transform env)
        {
            var p = new GameObject("Камни").transform; p.SetParent(env, false);
            int rocks = 0, guard = 0;
            while (rocks < 70 && guard++ < 5000)
            {
                float x = Random.Range(-98f, 98f), z = CimlaMap.Shore(x) + Random.Range(-3f, 4f);
                float h = H(x, z);
                if (h < -0.5f || h > 1.1f || Blocked(x, z)) continue;
                float s = Random.Range(0.4f, 1.4f); float g = Random.Range(0.32f, 0.55f);
                var r = Prim(PrimitiveType.Sphere, p, new Vector3(x, Mathf.Max(h, -0.2f) + 0.15f * s, z),
                    new Vector3(s * Random.Range(1f, 1.5f), s * 0.7f, s * Random.Range(0.9f, 1.3f)), Mats.Lit(new Color(g, g, g * 0.95f), 0.08f), s > 1f);
                r.transform.rotation = Quaternion.Euler(Random.Range(-10, 10), Random.Range(0, 360), Random.Range(-10, 10));
                rocks++;
            }
        }

        // Идём от суши к воде и берём последнюю точку, где берег ещё выше воды
        bool ShoreAlong(Vector2 from, Vector2 toWater, out Vector3 pos, out float yaw)
        {
            pos = Vector3.zero; yaw = 0f;
            var dir = (toWater - from).normalized;
            float total = (toWater - from).magnitude;
            if (H(from.x, from.y) < 0.4f) return false;               // старт должен быть на суше
            Vector2 last = from;
            for (float d = 0f; d < total; d += 0.5f)
            {
                var q = from + dir * d;
                if (H(q.x, q.y) < 0.3f)
                {
                    // убедиться, что дальше действительно вода, а не ямка
                    var ahead = q + dir * 6f;
                    if (H(ahead.x, ahead.y) > -0.3f) { last = q; continue; }
                    pos = new Vector3(last.x, Ground(last.x, last.y) + 0.2f, last.y);
                    yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
                    return true;
                }
                last = q;
            }
            return false;
        }

        void DefineSpots()
        {
            Vector3 p; float yaw;
            float[] xs = { -68f, 12f, 84f };
            string[] names = { "Западный берег", "Камышовая заводь", "Восточный берег" };
            for (int i = 0; i < xs.Length; i++)
            {
                float sh = CimlaMap.Shore(xs[i]);
                if (ShoreAlong(new Vector2(xs[i], sh - 6f), new Vector2(xs[i], sh + 24f), out p, out yaw)) spots.Add(new FishingSpot { name = names[i], pos = p, yaw = yaw });
            }
            var sp = new Vector3(0f, 0f, -8f); sp.y = Ground(sp.x, sp.z) + 0.2f;
            spots.Add(new FishingSpot { name = "Площадь посёлка", pos = sp, yaw = 0f, fishing = false });
        }

        public void ApplyTerrainQuality()
        {
            if (terrain == null || Game.S == null) return;   // у карты Амура рельеф — обычный меш, настроек качества нет
            int q = Game.S.quality;
            terrain.detailObjectDistance = q == 0 ? 35f : q == 1 ? 60f : 90f;
            terrain.detailObjectDensity = q == 0 ? 0.4f : q == 1 ? 0.7f : 1f;
            terrain.heightmapPixelError = q == 0 ? 14f : q == 1 ? 8f : 5f;
            terrain.basemapDistance = q == 0 ? 60f : 120f;
        }

        // ---------------- КАРТА ----------------
        public float MapAspect { get { return 1280f / 720f; } }

        // Точка мира → положение на плане посёлка (0…1 по обеим осям)
        public Vector2 MapUv(Vector3 w) { return CimlaMap.Uv(w.x, w.z); }

        // План карты — картинка из Resources/UI/map_cimla
        public Texture2D MakeMap(int res)
        {
            var ta = Resources.Load<TextAsset>("UI/map_cimla");
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (ta != null && tex.LoadImage(ta.bytes, true)) { tex.wrapMode = TextureWrapMode.Clamp; tex.filterMode = FilterMode.Bilinear; return tex; }
            tex = new Texture2D(res, res, TextureFormat.RGB24, false);
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    var uv = new Vector2(x / (float)res, y / (float)res);
                    float h = H(uv.x * 200f - 100f, uv.y * 112.5f - 61f);
                    tex.SetPixel(x, y, h < 0f ? new Color(0.1f, 0.3f, 0.4f) : new Color(0.3f, 0.45f, 0.22f));
                }
            tex.Apply();
            return tex;
        }
    }

    // Подгоняет размер текста вывески под доску (когда шрифт построил меш)
    public class FitText : MonoBehaviour
    {
        public float maxW = 3f, maxH = 0.44f;
        void Update()
        {
            var r = GetComponent<Renderer>();
            if (r == null) { enabled = false; return; }
            var sz = r.localBounds.size;
            if (sz.x < 0.01f || sz.y < 0.01f) return;
            float k = Mathf.Min(maxW / sz.x, maxH / sz.y);
            transform.localScale = transform.localScale * k;
            enabled = false;
        }
    }

    public class WaterAnimator : MonoBehaviour
    {
        Material m; Vector2 off;
        public void Init(Material mat) { m = mat; }
        void Update()
        {
            if (m == null) return;
            off += new Vector2(0.004f, 0.0025f) * Time.deltaTime * 6f;
            if (m.HasProperty("_BumpMap")) m.SetTextureOffset("_BumpMap", off);
            if (m.HasProperty("_MainTex")) m.SetTextureOffset("_MainTex", off * 0.5f);
            if (m.HasProperty("_BaseMap")) m.SetTextureOffset("_BaseMap", off * 0.5f);
        }
    }

    // Метка на кусках рельефа: по ней отличают землю от мостков и домов
    public class GroundMarker : MonoBehaviour { }
}
