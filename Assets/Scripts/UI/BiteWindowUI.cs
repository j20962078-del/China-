using UnityEngine;
using UnityEngine.UI;

namespace ChinaFishing
{
    // Окошко поклёвки (строится кодом, настройка в инспекторе не нужна).
    //  • Поплавочная — окошко появляется сразу после заброса, в нём дёргается поплавок.
    //  • Фидерная   — окошко появляется только при настоящей поклёвке, в нём трясётся кончик удилища.
    //  • Спиннинг   — окошка нет.
    public class BiteWindowUI : MonoBehaviour
    {
        public static BiteWindowUI I;

        RectTransform box, floatBox, feederBox, floatBody, tipBar;
        float nibble, phase;
        // живой вид поплавка: отдельная камера рисует в маленькую текстуру
        Camera liveCam; RenderTexture liveRT; RawImage liveImg;

        public static BiteWindowUI Create(Transform hudRoot)
        {
            if (I != null) return I;
            // логика живёт на отдельном всегда активном объекте, само окошко — его дочернее и включается/выключается
            var holder = UIKit.R("Окошко поклёвки (логика)", hudRoot); UIKit.Stretch(holder);
            I = holder.gameObject.AddComponent<BiteWindowUI>();
            I.Build(UIKit.R("Окошко поклёвки", holder));
            return I;
        }

        void OnDestroy()
        {
            if (I == this) I = null;
            if (liveRT != null) { liveRT.Release(); Destroy(liveRT); }
        }

        // Камера ставится рядом с поплавком сверху-сбоку со стороны игрока и смотрит на него; если поплавка нет — рисованный запасной вид
        bool UpdateLiveView(FishingController fc)
        {
            var bob = fc.BobberTransform;
            bool ok = liveCam != null && bob != null && bob.gameObject.activeInHierarchy;
            if (liveImg != null && liveImg.gameObject.activeSelf != ok) liveImg.gameObject.SetActive(ok);
            if (liveCam != null) liveCam.enabled = ok;
            if (!ok) return false;
            Vector3 p = bob.position;
            Vector3 toPlayer = fc.player != null ? fc.player.transform.position - p : Vector3.back;
            toPlayer.y = 0f; if (toPlayer.sqrMagnitude < 0.01f) toPlayer = Vector3.back;
            toPlayer.Normalize();
            liveCam.transform.position = p + toPlayer * 0.55f + Vector3.up * 0.38f;
            liveCam.transform.LookAt(p + Vector3.up * 0.06f);
            return true;
        }

        void Build(RectTransform r)
        {
            box = r;
            // квадратное окошко справа от миникарты, как на референсе
            UIKit.At(r, new Vector2(0f, 1f), new Vector2(HudRef.MiniX + 242f + 24f, -24), new Vector2(210, 210));
            var frame = UIKit.Img(r, new Color(0.82f, 0.86f, 0.9f, 0.95f), false); UIKit.Stretch(frame.rectTransform);
            var bg = UIKit.Img(r, new Color(0.04f, 0.10f, 0.09f, 0.97f), false); UIKit.Stretch(bg.rectTransform, 3, 3, 3, 3);
            var num = UIKit.Txt(r, "1", 42, new Color(0.05f, 0.05f, 0.05f), TextAnchor.LowerLeft); UIKit.Stretch(num.rectTransform, 12, 8, 8, 8);   // номер удочки

            // поплавочный режим (как на видео): тёмная зелёная вода, красно-жёлтый поплавок с рябью, белая леска наискосок
            floatBox = UIKit.R("Поплавок-окно", r); UIKit.Stretch(floatBox, 6, 6, 6, 6);
            var ripple = UIKit.Img(floatBox, new Color(1, 1, 1, 0.10f)); ripple.rectTransform.anchorMin = ripple.rectTransform.anchorMax = new Vector2(0.5f, 0.52f); ripple.rectTransform.sizeDelta = new Vector2(70, 24);
            var ln = UIKit.Img(floatBox, new Color(1, 1, 1, 0.9f), false); ln.rectTransform.anchorMin = ln.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            ln.rectTransform.pivot = new Vector2(0.5f, 0f); ln.rectTransform.sizeDelta = new Vector2(3, 90); ln.rectTransform.anchoredPosition = new Vector2(14, 0); ln.rectTransform.localRotation = Quaternion.Euler(0, 0, -16f);
            floatBody = UIKit.R("Поплавок", floatBox);
            UIKit.At(floatBody, new Vector2(0.5f, 0.5f), new Vector2(0, 14), new Vector2(26, 88));
            floatBody.pivot = new Vector2(0.5f, 0.2f);
            var stick = UIKit.Img(floatBody, new Color(0.85f, 0.2f, 0.15f), false); stick.rectTransform.anchorMin = new Vector2(0.42f, 0.4f); stick.rectTransform.anchorMax = new Vector2(0.58f, 0.92f); stick.rectTransform.offsetMin = stick.rectTransform.offsetMax = Vector2.zero;
            var tipBall = UIKit.Img(floatBody, new Color(0.9f, 0.15f, 0.12f)); tipBall.rectTransform.anchorMin = new Vector2(0.25f, 0.84f); tipBall.rectTransform.anchorMax = new Vector2(0.75f, 1f); tipBall.rectTransform.offsetMin = tipBall.rectTransform.offsetMax = Vector2.zero;
            var body = UIKit.Img(floatBody, new Color(0.85f, 0.16f, 0.1f)); body.rectTransform.anchorMin = new Vector2(0.05f, 0.1f); body.rectTransform.anchorMax = new Vector2(0.95f, 0.42f); body.rectTransform.offsetMin = body.rectTransform.offsetMax = Vector2.zero;
            var ring = UIKit.Img(floatBody, new Color(0.95f, 0.8f, 0.1f), false); ring.rectTransform.anchorMin = new Vector2(0.1f, 0.06f); ring.rectTransform.anchorMax = new Vector2(0.9f, 0.16f); ring.rectTransform.offsetMin = ring.rectTransform.offsetMax = Vector2.zero;

            liveImg = UIKit.R("Живой вид", floatBox).gameObject.AddComponent<RawImage>(); UIKit.Stretch(liveImg.rectTransform); liveImg.raycastTarget = false;
            liveRT = new RenderTexture(320, 320, 16); liveRT.name = "ВидПоплавка";
            liveImg.texture = liveRT; liveImg.gameObject.SetActive(false);
            var cg = new GameObject("Камера поплавка"); cg.transform.SetParent(transform, false);
            liveCam = cg.AddComponent<Camera>();
            liveCam.targetTexture = liveRT; liveCam.fieldOfView = 38f; liveCam.nearClipPlane = 0.03f; liveCam.farClipPlane = 120f;
            liveCam.clearFlags = CameraClearFlags.Skybox; liveCam.depth = -10; liveCam.enabled = false;
            var al = cg.GetComponent<AudioListener>(); if (al != null) Destroy(al);

            // фидерный режим: кончик удилища
            feederBox = UIKit.R("Кончик-окно", r); UIKit.Stretch(feederBox, 6, 6, 6, 6);
            tipBar = UIKit.R("Кончик", feederBox);
            tipBar.anchorMin = tipBar.anchorMax = new Vector2(0f, 0.5f); tipBar.pivot = new Vector2(0f, 0.5f);
            tipBar.anchoredPosition = new Vector2(10, 0); tipBar.sizeDelta = new Vector2(200, 8);
            var bar = tipBar.gameObject.AddComponent<Image>(); bar.color = new Color(0.1f, 0.1f, 0.12f); bar.raycastTarget = false;
            var bulb = UIKit.Img(tipBar, new Color(0.98f, 0.85f, 0.2f)); bulb.rectTransform.anchorMin = bulb.rectTransform.anchorMax = new Vector2(1, 0.5f); bulb.rectTransform.sizeDelta = new Vector2(16, 16); bulb.rectTransform.anchoredPosition = Vector2.zero;

            num.transform.SetAsLastSibling();   // номер удочки поверх живого вида
            phase = Random.value * 10f;
            box.gameObject.SetActive(false);
        }

        // Сила клевка: качает поплавок и кончик удилища
        public void Pulse(float k) { nibble = Mathf.Max(nibble, Mathf.Clamp(k, 0.3f, 3f)); }

        void Update()
        {
            var fc = FishingController.I;
            var st = fc != null ? fc.Style : FishingStyle.None;
            bool show = false;
            if (fc != null)
            {
                if (st == FishingStyle.Float) show = fc.state == FState.Ожидание || fc.state == FState.Поклёвка;
                else if (st == FishingStyle.Feeder) show = fc.state == FState.Поклёвка;   // только настоящая поклёвка
            }
            if (box.gameObject.activeSelf != show) box.gameObject.SetActive(show);
            if (!show) { nibble = 0f; if (liveCam != null) liveCam.enabled = false; return; }

            float dt = Time.deltaTime;
            phase += dt * 9.5f;
            nibble = Mathf.Lerp(nibble, 0f, dt * 4.5f);
            bool bite = fc.state == FState.Поклёвка;
            float k = nibble + (bite ? 1f : 0f);

            floatBox.gameObject.SetActive(st == FishingStyle.Float);
            feederBox.gameObject.SetActive(st == FishingStyle.Feeder);
            bool live = st == FishingStyle.Float && UpdateLiveView(fc);
            if (st != FishingStyle.Float && liveCam != null) liveCam.enabled = false;
            if (live) { }   // поплавок живой: качает его сама игра
            else if (st == FishingStyle.Float)
            {
                float idle = Mathf.Sin(phase * 0.7f) * 3.5f;
                float dip = -k * 16f + Mathf.Sin(phase * 2.8f) * (k > 0.05f ? 4f : 0f);
                floatBody.anchoredPosition = new Vector2(0, idle + dip);
                floatBody.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(phase) * 4f - k * 3f);
            }
            else
            {
                float idle = Mathf.Sin(phase * 1.1f) * 2f;
                float jerk = Mathf.Sin(phase * 4.2f) * k * 7f;
                tipBar.localRotation = Quaternion.Euler(0, 0, idle - k * 9f + jerk);
            }
        }
    }
}
