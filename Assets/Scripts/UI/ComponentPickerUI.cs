using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ChinaFishing
{
    // Окно «Выберите компонент»: категории-вкладки сверху (Черви, Личинки, Тесто, Натуральные насадки, Приманки, Прикормки…)
    // и сетка карточек (иконка, название, тип, количество). Показываются только те компоненты, что есть у игрока.
    // Открывается нажатием на кнопку наживки в HUD. Строится кодом, настройки в инспекторе не нужны.
    public class ComponentPickerUI : MonoBehaviour
    {
        RectTransform root, chips;
        ScrollRect grid;
        string cat = "";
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
            var dim = UIKit.Img(r, new Color(0, 0.03f, 0.06f, 0.78f), false); UIKit.Stretch(dim.rectTransform); dim.raycastTarget = true;   // ловит касания, чтобы не крутилась камера
            var box = UIKit.Img(r, UIKit.PanelC); UIKit.Stretch(box.rectTransform, 120, 50, 120, 50); box.raycastTarget = true;
            var t = UIKit.Txt(box.transform, "Выберите компонент", 52, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            UIKit.At(t.rectTransform, new Vector2(0, 1), new Vector2(40, -18), new Vector2(1000, 80));
            var close = UIKit.Btn(box.transform, "Закрыть", UIKit.Gray, Close, 36);
            UIKit.At(close.GetComponent<RectTransform>(), new Vector2(1, 1), new Vector2(-30, -22), new Vector2(240, 80));

            chips = UIKit.R("Категории", box.transform);
            chips.anchorMin = new Vector2(0, 1); chips.anchorMax = new Vector2(1, 1); chips.pivot = new Vector2(0, 1);
            chips.offsetMin = new Vector2(40, -190); chips.offsetMax = new Vector2(-40, -110);
            var h = chips.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 14; h.childForceExpandWidth = false; h.childForceExpandHeight = true; h.childControlWidth = false; h.childControlHeight = true;

            grid = UIKit.Scroll(box.transform, true, new Vector2(330, 300), 4);
            var gr = grid.GetComponent<RectTransform>(); gr.anchorMin = Vector2.zero; gr.anchorMax = Vector2.one; gr.offsetMin = new Vector2(30, 24); gr.offsetMax = new Vector2(-30, -205);
        }

        static string KeyOf(ItemDef d)
        {
            if (d.cat == ItemCategory.Прикормки) return "Прикормки";
            return string.IsNullOrEmpty(d.sub) ? d.cat.ToString() : d.sub;
        }

        public void Open()
        {
            var fc = FishingController.I;
            // для спиннинга сразу показываем приманки, иначе — группу текущей наживки
            var cur = GameData.GetItem(Game.S.bait);
            cat = fc != null && fc.Style == FishingStyle.Spinning ? "" : (cur != null ? KeyOf(cur) : "");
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
            // собираем имеющиеся компоненты и их категории
            var items = new List<ItemDef>(); var keys = new List<string>();
            foreach (var d in GameData.Items)
            {
                if (d.cat != ItemCategory.Наживки && d.cat != ItemCategory.Приманки && d.cat != ItemCategory.Прикормки) continue;
                if (!Game.Owns(d.id)) continue;
                items.Add(d);
                var k = KeyOf(d); if (!keys.Contains(k)) keys.Add(k);
            }
            if (cat == "" && keys.Count > 0) cat = keys.Contains("Приманки") && FishingController.I != null && FishingController.I.Style == FishingStyle.Spinning ? "Приманки" : keys[0];
            if (!keys.Contains(cat) && keys.Count > 0) cat = keys[0];

            UIKit.Clear(chips); UIKit.Clear(grid.content);
            foreach (var k in keys)
            {
                var k_ = k;
                var b = UIKit.Btn(chips, k, k == cat ? UIKit.Accent : UIKit.Panel2, () => { cat = k_; Rebuild(); }, 30);
                var le = b.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = 60 + k.Length * 22; le.minWidth = 160;
            }
            if (items.Count == 0)
            {
                var t = UIKit.Txt(grid.content, "Нет компонентов. Загляните в магазин.", 36, UIKit.Dim);
                t.gameObject.AddComponent<LayoutElement>().preferredHeight = 120;
                return;
            }
            foreach (var d in items)
            {
                if (KeyOf(d) != cat) continue;
                var d_ = d;
                bool eq = Game.IsEquipped(d.id);
                var card = UIKit.Img(grid.content, eq ? new Color(0.45f, 0.32f, 0.08f, 1f) : UIKit.Panel2); card.raycastTarget = true;
                var btn = card.gameObject.AddComponent<Button>(); btn.targetGraphic = card;
                btn.onClick.AddListener(() => Pick(d_));
                var icon = UIKit.R("Иконка", card.transform); UIKit.At(icon, new Vector2(0.5f, 1), new Vector2(0, -14), new Vector2(120, 120)); icon.pivot = new Vector2(0.5f, 1);
                var ri = icon.gameObject.AddComponent<RawImage>(); ri.texture = IconFactory.Get(d); ri.raycastTarget = false;
                var nm = UIKit.Txt(card.transform, d.name, 30, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); UIKit.At(nm.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -140), new Vector2(310, 76)); nm.rectTransform.pivot = new Vector2(0.5f, 1);
                var ty = UIKit.Txt(card.transform, KeyOf(d), 24, UIKit.Dim); UIKit.At(ty.rectTransform, new Vector2(0.5f, 0), new Vector2(0, 52), new Vector2(310, 34)); ty.rectTransform.pivot = new Vector2(0.5f, 0);
                var qt = UIKit.Txt(card.transform, eq ? "Выбрано · ×" + Game.Count(d.id) : "×" + Game.Count(d.id), 28, UIKit.Accent, TextAnchor.MiddleCenter, FontStyle.Bold); UIKit.At(qt.rectTransform, new Vector2(0.5f, 0), new Vector2(0, 10), new Vector2(310, 40)); qt.rectTransform.pivot = new Vector2(0.5f, 0);
            }
        }

        void Pick(ItemDef d)
        {
            Game.Equip(d);
            if (GameUI.I != null) GameUI.I.Toast("Выбрано: " + d.name);
            Close();
        }
    }
}
