using System.Collections.Generic;
using UnityEngine;

namespace ChinaFishing
{
    // Процедурные текстуры для зданий, деревьев, травы и камышей + склейка «карточек» растительности в один меш.
    public static class ProcTex
    {
        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
            }
        }

        static Texture2D Finish(Color32[] px, int w, int h, bool clamp, bool alpha)
        {
            var t = new Texture2D(w, h, alpha ? TextureFormat.RGBA32 : TextureFormat.RGB24, true);
            t.SetPixels32(px);
            t.wrapMode = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            t.filterMode = FilterMode.Bilinear;
            t.anisoLevel = 2;
            t.Apply(true);
            return t;
        }

        static Color32 C(Color c, float shade)
        {
            return new Color32((byte)(Mathf.Clamp01(c.r * shade) * 255f), (byte)(Mathf.Clamp01(c.g * shade) * 255f), (byte)(Mathf.Clamp01(c.b * shade) * 255f), 255);
        }

        // Бревенчатая стена: 4 бревна на плитку, круглое сечение, швы, волокна (бесшовна по X)
        public static Texture2D LogWall(Color c, int seed = 1)
        {
            const int N = 128, logH = 32;
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int row = y / logH; float t = (y % logH) / (float)logH;
                    float round = 0.45f + 0.55f * Mathf.Sin(t * Mathf.PI);
                    float seam = (y % logH) < 2 ? 0.45f : 1f;
                    float grain = 0.82f + 0.18f * Mathf.Sin(x / (float)N * Mathf.PI * 2f * (3 + row % 3) + row * 1.7f + Hash(x / 4, row, seed) * 2f);
                    float knot = Hash(x / 12, row, seed + 5) > 0.93f ? 0.7f : 1f;
                    px[y * N + x] = C(c, round * seam * grain * knot * 1.15f);
                }
            return Finish(px, N, N, false, false);
        }

        // Дранка: ряды закруглённых чешуек со смещением
        public static Texture2D Shingles(Color c, int seed = 2)
        {
            const int N = 128, rowH = 16, sw = 16;
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int row = y / rowH; int xo = (x + (row % 2) * (sw / 2)) % N; int col = xo / sw;
                    float ty = (y % rowH) / (float)rowH;
                    float tone = 0.75f + 0.25f * Hash(col, row, seed);
                    float edge = (xo % sw) < 1 ? 0.55f : 1f;
                    float shade = (0.55f + 0.45f * ty) * (ty < 0.12f ? 0.5f : 1f);
                    px[y * N + x] = C(c, tone * edge * shade * 1.2f);
                }
            return Finish(px, N, N, false, false);
        }

        // Кора: вертикальные борозды; берёза — белая с тёмными штрихами
        public static Texture2D Bark(Color c, bool birch, int seed = 3)
        {
            const int N = 128;
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float streak = 0.65f + 0.35f * Mathf.Sin(x / (float)N * Mathf.PI * 2f * 9f + Hash(x / 8, y / 32, seed) * 3f);
                    float v = streak * (0.85f + 0.3f * Hash(x / 2, y / 6, seed + 1));
                    if (birch)
                    {
                        bool dash = Hash(x / 10, y / 8, seed + 2) < 0.12f && (y % 8) < 3;
                        v = dash ? 0.18f : 0.92f + 0.12f * Hash(x, y, seed);
                    }
                    px[y * N + x] = C(c, v);
                }
            return Finish(px, N, N, false, false);
        }

        // Листва: прозрачная карточка, усыпанная листьями
        public static Texture2D LeafCard(Color a, Color b, int seed = 4, int leaves = 90, float leafSize = 9f)
        {
            const int N = 128;
            var px = new Color32[N * N];
            var rnd = new System.Random(seed);
            for (int i = 0; i < px.Length; i++) px[i] = new Color32((byte)(a.r * 255), (byte)(a.g * 255), (byte)(a.b * 255), 0);
            for (int i = 0; i < leaves; i++)
            {
                float ang = (float)rnd.NextDouble() * Mathf.PI * 2f, rad = Mathf.Sqrt((float)rnd.NextDouble()) * 0.46f;
                float cx = N * (0.5f + Mathf.Cos(ang) * rad), cy = N * (0.5f + Mathf.Sin(ang) * rad * 0.9f);
                float rot = (float)rnd.NextDouble() * Mathf.PI, L = leafSize * (0.7f + (float)rnd.NextDouble() * 0.7f), Wd = L * 0.45f;
                float cr = Mathf.Cos(rot), sr = Mathf.Sin(rot);
                float shade = 0.7f + 0.5f * (cy / N) * (0.6f + 0.4f * (float)rnd.NextDouble());
                var col = Color.Lerp(a, b, (float)rnd.NextDouble());
                int x0 = Mathf.Max(0, (int)(cx - L)), x1 = Mathf.Min(N - 1, (int)(cx + L)), y0 = Mathf.Max(0, (int)(cy - L)), y1 = Mathf.Min(N - 1, (int)(cy + L));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - cx, dy = y - cy;
                        float u = (dx * cr + dy * sr) / L, v = (-dx * sr + dy * cr) / Wd;
                        if (u * u + v * v <= 1f) { var cc = C(col, shade); cc.a = 255; px[y * N + x] = cc; }
                    }
            }
            return Finish(px, N, N, true, true);
        }

        // Ива: свисающие плети с листочками
        public static Texture2D WillowCard(Color a, Color b, int seed = 5)
        {
            const int N = 128;
            var px = new Color32[N * N];
            var rnd = new System.Random(seed);
            for (int i = 0; i < px.Length; i++) px[i] = new Color32((byte)(a.r * 255), (byte)(a.g * 255), (byte)(a.b * 255), 0);
            for (int s = 0; s < 22; s++)
            {
                float bx = 6 + (float)rnd.NextDouble() * (N - 12); int len = 55 + rnd.Next(70); float sway = ((float)rnd.NextDouble() - 0.5f) * 10f;
                for (int k = 0; k < len; k++)
                {
                    int y = N - 1 - k; float t = k / (float)len; int x = Mathf.RoundToInt(bx + sway * t * t + Mathf.Sin(k * 0.12f + s) * 1.2f);
                    var col = Color.Lerp(a, b, t);
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx; if (xx < 0 || xx >= N) continue;
                        var cc = C(col, 0.8f + 0.4f * t); cc.a = 255; px[y * N + xx] = cc;
                    }
                    if (k % 5 == 0)
                        for (int side = -1; side <= 1; side += 2)
                            for (int j = 1; j < 6; j++)
                            {
                                int xx = x + side * j, yy = y + (j > 2 ? 1 : 0); if (xx < 0 || xx >= N || yy < 0 || yy >= N) continue;
                                var cc = C(col, 1f); cc.a = 255; px[yy * N + xx] = cc;
                            }
                }
            }
            return Finish(px, N, N, true, true);
        }

        // Пучок травы
        public static Texture2D GrassTuft(int seed = 6)
        {
            const int N = 128;
            var px = new Color32[N * N];
            var rnd = new System.Random(seed);
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(70, 110, 40, 0);
            for (int i = 0; i < 34; i++)
            {
                float bx = 6 + (float)rnd.NextDouble() * (N - 12), h = N * (0.35f + (float)rnd.NextDouble() * 0.62f), lean = ((float)rnd.NextDouble() - 0.5f) * 26f;
                float hue = (float)rnd.NextDouble();
                for (int y = 0; y < h; y++)
                {
                    float t = y / h; int cx = Mathf.RoundToInt(bx + lean * t * t); int w = Mathf.Max(0, Mathf.RoundToInt(3.2f * (1f - t)));
                    var col = Color.Lerp(new Color(0.16f, 0.3f, 0.1f), Color.Lerp(new Color(0.42f, 0.62f, 0.2f), new Color(0.6f, 0.68f, 0.28f), hue), t);
                    for (int dx = -w; dx <= w; dx++) { int xx = cx + dx; if (xx < 0 || xx >= N) continue; var cc = C(col, 1f); cc.a = 255; px[y * N + xx] = cc; }
                }
            }
            return Finish(px, N, N, true, true);
        }

        // Камыш: высокие тонкие листья и коричневые початки
        public static Texture2D ReedCard(int seed = 7)
        {
            const int N = 128;
            var px = new Color32[N * N];
            var rnd = new System.Random(seed);
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(90, 110, 50, 0);
            for (int i = 0; i < 15; i++)
            {
                float bx = 5 + (float)rnd.NextDouble() * (N - 10), h = N * (0.6f + (float)rnd.NextDouble() * 0.38f), lean = ((float)rnd.NextDouble() - 0.5f) * 14f;
                bool head = rnd.NextDouble() < 0.45;
                for (int y = 0; y < h; y++)
                {
                    float t = y / h; int cx = Mathf.RoundToInt(bx + lean * t * t); int w = t > 0.8f ? 0 : 1;
                    var col = Color.Lerp(new Color(0.22f, 0.34f, 0.12f), new Color(0.55f, 0.62f, 0.28f), t);
                    for (int dx = -w; dx <= w; dx++) { int xx = cx + dx; if (xx < 0 || xx >= N) continue; var cc = C(col, 1f); cc.a = 255; px[y * N + xx] = cc; }
                }
                if (head)
                {
                    int cx = Mathf.RoundToInt(bx + lean * 0.8f), y0 = (int)(h * 0.74f);
                    for (int y = y0; y < y0 + 16 && y < N; y++)
                        for (int dx = -2; dx <= 2; dx++) { int xx = cx + dx; if (xx < 0 || xx >= N) continue; var cc = C(new Color(0.36f, 0.2f, 0.1f), 0.8f + 0.4f * Hash(xx, y, seed)); cc.a = 255; px[y * N + xx] = cc; }
                }
            }
            return Finish(px, N, N, true, true);
        }

        // Материал с текстурой на базе обычного Lit
        public static Material Textured(Texture2D tex, Color tint, float smooth, Vector2 tile)
        {
            var m = new Material(Mats.Lit(Color.white, smooth));
            m.mainTexture = tex; m.mainTextureScale = tile;
            Mats.Col(m, "_Color", tint); Mats.Col(m, "_BaseColor", tint);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            return m;
        }
    }

    // Склейка карточек (перекрёстных плоскостей) растительности в мало мешей
    public class CardBatch
    {
        readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> t = new List<int>();
        readonly Material mat; readonly Transform parent; readonly string name;
        public CardBatch(Transform parent, Material mat, string name) { this.parent = parent; this.mat = mat; this.name = name; }

        // центр, поворот, наклон, размеры; нормаль — наружу от кроны (мягкое объёмное освещение)
        public void Add(Vector3 center, float yaw, float tilt, float w, float h, Vector3 normal)
        {
            var q = Quaternion.Euler(tilt, yaw, 0f);
            var r = q * Vector3.right * (w * 0.5f); var u = q * Vector3.up * (h * 0.5f);
            int i0 = v.Count;
            v.Add(center - r - u); v.Add(center + r - u); v.Add(center + r + u); v.Add(center - r + u);
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
            for (int k = 0; k < 4; k++) n.Add(normal);
            t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 1); t.Add(i0); t.Add(i0 + 3); t.Add(i0 + 2);
            t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3);
            if (v.Count > 60000) Flush();
        }

        // две перекрёстные карточки
        public void AddCross(Vector3 center, float yaw, float w, float h, Vector3 normal)
        {
            Add(center, yaw, 0f, w, h, normal); Add(center, yaw + 90f, 0f, w, h, normal);
        }

        public void Flush()
        {
            if (v.Count == 0) return;
            var m = new Mesh(); m.name = name;
            m.SetVertices(v); m.SetUVs(0, uv); m.SetNormals(n); m.SetTriangles(t, 0); m.RecalculateBounds();
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            v.Clear(); n.Clear(); uv.Clear(); t.Clear();
        }
    }
}
