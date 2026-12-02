using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ChinaFishing
{
    // Окно «Выберите компонент» (как на референс-видео): тёмный экран, заголовок по центру, красный крестик справа,
    // секции с подписью и линией (Черви, Личинки, Тесто, Натуральные насадки, Приманки…) и ряды карточек:
    // значок «!», картинка, строки «Тип / Эффект / Количество», название зелёным. Показываются только имеющиеся компоненты.
    // Открывается нажатием на слоты наживки и прикормки слева от миникарты. Строится кодом.
    public class ComponentPickerUI : MonoBehaviour
    {
        RectTransform root;
        ScrollRect scroll;
        bool groundbait;
        static readonly Color CardC = new Color(0.27f, 0.27f, 0.28f, 1f), CardSel = new Color(0.36f, 0.42f, 0.16f, 1f), NameC = new Color(0.66f, 0.76f, 0.26f);
        public bool IsOpen { get { return root != null && root.gameObject.activeSelf; } }

        public static ComponentPickerUI Build(RectTransform hudRoot)
        {
            var holder = UIKit.R("Выбор компонента", hudRoot); UIKit.Stretch(holder);
            var p = holder.gameObject.AddComponent<ComponentPickerUI>();
            p.Create(holder);
            holder.gameObject.SetActive(false);
            return p;
        }

        void Create(RectTransform r)
        {
            root = r;
            var dim = UIKit.Img(r, new Color(0.02f, 0.03f, 0.04f, 0.88f), false); UIKit.Stretch(dim.rectTransform); dim.raycastTarget = true;   // ловит касания, камера не крутится
            var t = UIKit.Txt(r, "Выберите компонент", 46, Color.white);
            t.rectTransform.anchorMin = new Vector2(0, 1); t.rectTransform.anchorMax = new Vector2(1, 1); t.rectTransform.pivot = new Vector2(0.5f, 1);
            t.rectTransform.offsetMin = new Vector2(300, -90); t.rectTransform.offsetMax = new Vector2(-300, -14);
            var close = UIKit.Btn(r, "X", new Color(0.8f, 0.12f, 0.2f), Close, 40);
            UIKit.At(close.GetComponent<RectTransform>(), new Vector2(1, 1), new Vector2(-24, -20), new Vector2(76, 76));
            scroll = UIKit.Scroll(r, false, Vector2.zero, 1);
            var gr = scroll.GetComponent<RectTransform>(); gr.anchorMin = Vector2.zero; gr.anchorMax = Vector2.one; gr.offsetMin = new Vector2(30, 16); gr.offsetMax = new Vector2(-30, -104);
        }

        static string KeyOf(ItemDef d)
        {
            if (d.cat == ItemCategory.Прикормки) return string.IsNullOrEmpty(d.sub) ? "Прикормки" : d.sub;
            return string.IsNullOrEmpty(d.sub) ? d.cat.ToString() : d.sub;
        }

        // gb = false: наживки и приманки; gb = true: прикормки
        public void Open(bool gb = false)
        {
            groundbait = gb;
            root.gameObject.SetActive(true); root.SetAsLastSibling();
            Inp.UiBlocking = true; Inp.Move = Vector2.zero; Inp.LookDelta = Vector2.zero;
            Rebuild();
        }

        public void Close()
        {
            root.gameObject.SetActive(false);
            Inp.UiBlocking = false;
        }

        void Rebuild()
        {
            UIKit.Clear(scroll.content);
            var keys = new List<string>(); var groups = new Dictionary<string, List<ItemDef>>();
            foreach (var d in GameData.Items)
            {
                bool ok = groundbait ? d.cat == ItemCategory.Прикормки : (d.cat == ItemCategory.Наживки || d.cat == ItemCategory.Приманки);
                if (!ok || !Game.Owns(d.id)) continue;
                var k = KeyOf(d);
                if (!groups.ContainsKey(k)) { groups[k] = new List<ItemDef>(); keys.Add(k); }
                groups[k].Add(d);
            }
            if (keys.Count == 0)
            {
                var t = UIKit.Txt(scroll.content, groundbait ? "Нет прикормки. Загляните в магазин." : "Нет наживок и приманок. Загляните в магазин.", 36, UIKit.Dim);
                t.gameObject.AddComponent<LayoutElement>().preferredHeight = 140;
                return;
            }
            string curId = groundbait ? Game.S.groundbaitSel : Game.S.bait;
            foreach (var k in keys)
            {
                var head = UIKit.Txt(scroll.content, k, 28, Color.white, TextAnchor.LowerLeft);
                head.gameObject.AddComponent<LayoutElement>().preferredHeight = 52;
                var line = UIKit.Img(scroll.content, new Color(1, 1, 1, 0.35f), false);
                line.gameObject.AddComponent<LayoutElement>().preferredHeight = 2;
                var gridR = UIKit.R("Ряд", scroll.content);
                var g = gridR.gameObject.AddComponent<GridLayoutGroup>();
                g.cellSize = new Vector2(205, 420); g.spacing = new Vector2(12, 12);
                g.constraint = GridLayoutGroup.Constraint.FixedColumnCount; g.constraintCount = 8; g.childAlignment = TextAnchor.UpperLeft;
                g.padding = new RectOffset(0, 0, 8, 12);
                foreach (var d in groups[k]) Card(gridR, d, d.id == curId);
            }
        }

        void Card(Transform parent, ItemDef d, bool sel)
        {
            var d_ = d;
            var card = UIKit.Img(parent, sel ? CardSel : CardC, false); card.raycastTarget = true;
            var btn = card.gameObject.AddComponent<Button>(); btn.targetGraphic = card; btn.onClick.AddListener(() => Pick(d_));

            var icon = UIKit.R("Картинка", card.transform); icon.anchorMin = icon.anchorMax = new Vector2(0.5f, 1); icon.pivot = new Vector2(0.5f, 1);
            icon.anchoredPosition = new Vector2(0, -34); icon.sizeDelta = new Vector2(150, 150);
            var ri = icon.gameObject.AddComponent<RawImage>(); ri.texture = IconFactory.Get(d); ri.raycastTarget = false;

            // «!» — описание компонента по нажатию
            var info = UIKit.Btn(card.transform, "!", Color.white, () => { if (GameUI.I != null) GameUI.I.Toast(d_.name + ": " + d_.desc); }, 26);
            UIKit.At(info.GetComponent<RectTransform>(), new Vector2(0, 1), new Vector2(8, -8), new Vector2(40, 40));
            info.GetComponentInChildren<Text>().color = new Color(0.2f, 0.2f, 0.2f);

            Row(card.transform, "Тип", KeyOf(d), 196);
            Row(card.transform, "Эффект", d.power > 0f ? d.power.ToString("0.0#") : "—", 160);
            Row(card.transform, "Количество", Game.Count(d.id).ToString(), 124);
            var ln = UIKit.Img(card.transform, new Color(1, 1, 1, 0.5f), false); UIKit.At(ln.rectTransform, new Vector2(0.5f, 0), new Vector2(0, 102), new Vector2(180, 2)); ln.rectTransform.pivot = new Vector2(0.5f, 0);
            var nm = UIKit.Txt(card.transform, d.name, 28, NameC, TextAnchor.MiddleCenter);
            nm.rectTransform.anchorMin = new Vector2(0, 0); nm.rectTransform.anchorMax = new Vector2(1, 0); nm.rectTransform.pivot = new Vector2(0.5f, 0);
            nm.rectTransform.offsetMin = new Vector2(6, 8); nm.rectTransform.offsetMax = new Vector2(-6, 96);
        }

        static void Row(Transform p, string label, string val, float yFromBottom)
        {
            var l = UIKit.Txt(p, label, 22, Color.white, TextAnchor.MiddleLeft); UIKit.At(l.rectTransform, new Vector2(0, 0), new Vector2(12, yFromBottom), new Vector2(110, 32));
            var v = UIKit.Txt(p, val, 22, Color.white, TextAnchor.MiddleRight); UIKit.At(v.rectTransform, new Vector2(1, 0), new Vector2(-12, yFromBottom), new Vector2(110, 32));
        }

        void Pick(ItemDef d)
        {
            Game.Equip(d);
            if (GameUI.I != null) GameUI.I.Toast("Выбрано: " + d.name);
            Close();
        }
    }
}
