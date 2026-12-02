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

        public static BiteWindowUI Create(Transform hudRoot)
        {
            if (I != null) return I;
            // логика живёт на отдельном всегда активном объекте, само окошко — его дочернее и включается/выключается
            var holder = UIKit.R("Окошко поклёвки (логика)", hudRoot); UIKit.Stretch(holder);
            I = holder.gameObject.AddComponent<BiteWindowUI>();
            I.Build(UIKit.R("Окошко поклёвки", holder));
            return I;
        }

        void OnDestroy() { if (I == this) I = null; }

        void Build(RectTransform r)
        {
            box = r;
            // квадратное окошко справа от миникарты, как на референсе
            UIKit.At(r, new Vector2(0f, 1f), new Vector2(HudRef.MiniX + 242f + 24f, -20), new Vector2(236, 236));
            var frame = UIKit.Img(r, new Color(1, 1, 1, 0.75f), false); UIKit.Stretch(frame.rectTransform);
            var bg = UIKit.Img(r, new Color(0.04f, 0.12f, 0.16f, 0.92f), false); UIKit.Stretch(bg.rectTransform, 3, 3, 3, 3);
            var num = UIKit.Txt(r, "1", 40, Color.white, TextAnchor.LowerLeft, FontStyle.Bold); UIKit.Stretch(num.rectTransform, 12, 8, 8, 8);   // номер удочки

            // поплавочный режим: вода и поплавок
            floatBox = UIKit.R("Поплавок-окно", r); UIKit.Stretch(floatBox, 6, 6, 6, 6);
            var water = UIKit.Img(floatBox, new Color(0.12f, 0.45f, 0.55f, 0.85f), false);
            water.rectTransform.anchorMin = new Vector2(0, 0); water.rectTransform.anchorMax = new Vector2(1, 0.5f);
            water.rectTransform.offsetMin = water.rectTransform.offsetMax = Vector2.zero;
            floatBody = UIKit.R("Поплавок", floatBox);
            UIKit.At(floatBody, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(18, 120));
            floatBody.pivot = new Vector2(0.5f, 0.35f);
            var stick = UIKit.Img(floatBody, new Color(0.98f, 0.85f, 0.2f), false); stick.rectTransform.anchorMin = new Vector2(0.4f, 0.55f); stick.rectTransform.anchorMax = new Vector2(0.6f, 1f); stick.rectTransform.offsetMin = stick.rectTransform.offsetMax = Vector2.zero;
            var body = UIKit.Img(floatBody, new Color(0.9f, 0.2f, 0.15f)); body.rectTransform.anchorMin = new Vector2(0.05f, 0.18f); body.rectTransform.anchorMax = new Vector2(0.95f, 0.58f); body.rectTransform.offsetMin = body.rectTransform.offsetMax = Vector2.zero;
            var keel = UIKit.Img(floatBody, Color.white, false); keel.rectTransform.anchorMin = new Vector2(0.4f, 0f); keel.rectTransform.anchorMax = new Vector2(0.6f, 0.2f); keel.rectTransform.offsetMin = keel.rectTransform.offsetMax = Vector2.zero;

            // фидерный режим: кончик удилища
            feederBox = UIKit.R("Кончик-окно", r); UIKit.Stretch(feederBox, 6, 6, 6, 6);
            tipBar = UIKit.R("Кончик", feederBox);
            tipBar.anchorMin = tipBar.anchorMax = new Vector2(0f, 0.5f); tipBar.pivot = new Vector2(0f, 0.5f);
            tipBar.anchoredPosition = new Vector2(10, 0); tipBar.sizeDelta = new Vector2(200, 8);
            var bar = tipBar.gameObject.AddComponent<Image>(); bar.color = new Color(0.1f, 0.1f, 0.12f); bar.raycastTarget = false;
            var bulb = UIKit.Img(tipBar, new Color(0.98f, 0.85f, 0.2f)); bulb.rectTransform.anchorMin = bulb.rectTransform.anchorMax = new Vector2(1, 0.5f); bulb.rectTransform.sizeDelta = new Vector2(16, 16); bulb.rectTransform.anchoredPosition = Vector2.zero;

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
            if (!show) { nibble = 0f; return; }

            float dt = Time.deltaTime;
            phase += dt * 9.5f;
            nibble = Mathf.Lerp(nibble, 0f, dt * 4.5f);
            bool bite = fc.state == FState.Поклёвка;
            float k = nibble + (bite ? 1f : 0f);

            floatBox.gameObject.SetActive(st == FishingStyle.Float);
            feederBox.gameObject.SetActive(st == FishingStyle.Feeder);
            if (st == FishingStyle.Float)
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
