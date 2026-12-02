using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ChinaFishing
{
    // Окно выбора карты (после «Играть»): панорама, название, описание, рейтинги снастей, «Войти», «Бесплатно», ряд миниатюр карт.
    // Названия берутся из кода карт (KamMap.Id / AmurMap.Id). Рейтинги и описания — в таблице Maps ниже, правятся в одном месте.
    public class MapSelectUI : MonoBehaviour
    {
        class MapEntry { public string id, name, desc, photo; public int donk, spin, floatRod; }

        static readonly MapEntry[] Maps =
        {
            new MapEntry { id = KamMap.Id, photo = "UI/map_kamyshevskoe", name = "Камышевское озеро", desc = "Тихое деревенское озеро с мостками и камышами. Хорошо для донной и поплавочной ловли.", donk = 5, spin = 2, floatRod = 4 },
            new MapEntry { id = AmurMap.Id, name = "Река Амур",         desc = "Широкая река с глубинами и крупной рыбой. Подходит для спиннинга и донной снасти.",      donk = 4, spin = 4, floatRod = 2 },
        };

        static Texture2D Photo(MapEntry m)
        {
            if (m.photo == null) return GameUI.MenuBg();
            var ta = Resources.Load<TextAsset>(m.photo);
            if (ta == null) return GameUI.MenuBg();
            var t = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (!t.LoadImage(ta.bytes, true)) return GameUI.MenuBg();
            t.wrapMode = TextureWrapMode.Clamp; t.filterMode = FilterMode.Bilinear;
            return t;
        }
        Texture2D[] photos;

        RawImage pano;
        Text title, desc;
        RectTransform[] starRows = new RectTransform[3];
        Button enter;
        Image[] thumbFrames;
        int sel;

        public static MapSelectUI Build(RectTransform menuRoot)
        {
            var r = UIKit.R("Выбор карты", menuRoot); UIKit.Stretch(r);
            var m = r.gameObject.AddComponent<MapSelectUI>();
            m.Create(r);
            r.gameObject.SetActive(false);
            return m;
        }

        public void Open()
        {
            // по умолчанию выбрана карта, на которой сейчас построен мир
            string cur = WorldBuilder.I != null ? WorldBuilder.I.MapId : "";
            for (int i = 0; i < Maps.Length; i++) if (Maps[i].id == cur) sel = i;
            gameObject.SetActive(true); transform.SetAsLastSibling(); Show(sel);
        }

        void Close() { gameObject.SetActive(false); }

        void Create(RectTransform r)
        {
            var bg = UIKit.R("Фон", r); UIKit.Stretch(bg);
            var bgi = bg.gameObject.AddComponent<Image>(); bgi.color = new Color(0.04f, 0.06f, 0.08f, 1f);
            pano = UIKit.R("Панорама", r).gameObject.AddComponent<RawImage>(); UIKit.Stretch(pano.rectTransform, 0, 260, 0, 0);
            photos = new Texture2D[Maps.Length];
            for (int i = 0; i < Maps.Length; i++) photos[i] = Photo(Maps[i]);
            pano.color = Color.white;
            pano.raycastTarget = false;

            // название и описание
            var card = UIKit.Img(r, new Color(0.05f, 0.14f, 0.2f, 0.78f)); UIKit.At(card.rectTransform, new Vector2(0, 1), new Vector2(50, -40), new Vector2(1100, 200));
            title = UIKit.Txt(card.transform, "", 64, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold); UIKit.At(title.rectTransform, new Vector2(0, 1), new Vector2(30, -14), new Vector2(1040, 80));
            desc = UIKit.Txt(card.transform, "", 34, UIKit.Dim, TextAnchor.UpperLeft); UIKit.At(desc.rectTransform, new Vector2(0, 1), new Vector2(30, -100), new Vector2(1040, 90));

            // рейтинги: донная снасть / спиннинг / поплавок
            string[] names = { "Донная снасть", "Спиннинг", "Поплавок" };
            for (int i = 0; i < 3; i++)
            {
                var col = UIKit.R("Рейтинг " + i, r); UIKit.At(col, new Vector2(0, 0), new Vector2(60 + i * 320, 460), new Vector2(300, 90));
                var t = UIKit.Txt(col, names[i], 30, Color.white, TextAnchor.UpperLeft); UIKit.At(t.rectTransform, new Vector2(0, 1), Vector2.zero, new Vector2(300, 40));
                starRows[i] = UIKit.R("Звёзды", col); UIKit.At(starRows[i], new Vector2(0, 0), new Vector2(0, 0), new Vector2(300, 40));
            }

            // «Войти» и «Бесплатно»
            enter = UIKit.Btn(r, "Войти", UIKit.Green, Enter, 56); UIKit.At(enter.GetComponent<RectTransform>(), new Vector2(0, 0), new Vector2(60, 330), new Vector2(340, 110));
            var free = UIKit.Img(r, new Color(0, 0, 0, 0.55f)); UIKit.At(free.rectTransform, new Vector2(0, 0), new Vector2(430, 355), new Vector2(240, 60));
            var ft = UIKit.Txt(free.transform, "Бесплатно", 32, Color.white); UIKit.Stretch(ft.rectTransform);

            // назад
            var back = UIKit.Btn(r, "Назад", UIKit.Gray, Close, 40); UIKit.At(back.GetComponent<RectTransform>(), new Vector2(1, 1), new Vector2(-50, -40), new Vector2(240, 90));

            // ряд миниатюр
            var strip = UIKit.R("Миниатюры", r); UIKit.At(strip, new Vector2(0, 0), new Vector2(60, 40), new Vector2(1700, 240));
            thumbFrames = new Image[Maps.Length];
            for (int i = 0; i < Maps.Length; i++)
            {
                int k = i;
                var fr = UIKit.Img(strip, new Color(1, 1, 1, 0.15f)); UIKit.At(fr.rectTransform, new Vector2(0, 0), new Vector2(i * 440, 0), new Vector2(420, 230));
                var b = fr.gameObject.AddComponent<Button>(); b.targetGraphic = fr; fr.raycastTarget = true; b.onClick.AddListener(() => Show(k));
                var im = UIKit.R("Картинка", fr.transform).gameObject.AddComponent<RawImage>(); UIKit.Stretch(im.rectTransform, 6, 6, 6, 6); im.raycastTarget = false;
                if (photos[i] != null) { im.texture = photos[i]; im.uvRect = new Rect(0, 0.1f, 1, 0.8f); }
                var lab = UIKit.Img(fr.transform, new Color(0, 0, 0, 0.6f), false); UIKit.At(lab.rectTransform, new Vector2(0.5f, 0), new Vector2(0, 6), new Vector2(408, 56));
                var lt = UIKit.Txt(lab.transform, Maps[i].name, 32, Color.white); UIKit.Stretch(lt.rectTransform);
                thumbFrames[i] = fr;
            }
        }

        void Show(int i)
        {
            sel = Mathf.Clamp(i, 0, Maps.Length - 1);
            var m = Maps[sel];
            title.text = m.name; desc.text = m.desc;
            if (photos != null && photos[sel] != null) { pano.texture = photos[sel]; pano.uvRect = new Rect(0, 0.1f, 1, 0.8f); }
            Stars(starRows[0], m.donk); Stars(starRows[1], m.spin); Stars(starRows[2], m.floatRod);
            for (int k = 0; k < thumbFrames.Length; k++) thumbFrames[k].color = k == sel ? new Color(0.96f, 0.64f, 0.16f, 1f) : new Color(1, 1, 1, 0.15f);
        }

        static void Stars(RectTransform row, int n)
        {
            UIKit.Clear(row);
            for (int i = 0; i < 5; i++)
            {
                var s = UIKit.Img(row, i < n ? new Color(1f, 0.82f, 0.15f) : new Color(1, 1, 1, 0.22f));
                UIKit.At(s.rectTransform, new Vector2(0, 0.5f), new Vector2(i * 44, 0), new Vector2(34, 34));
                s.rectTransform.localRotation = Quaternion.Euler(0, 0, 45f);
            }
        }

        void Enter()
        {
            var m = Maps[sel];
            string cur = WorldBuilder.I != null ? WorldBuilder.I.MapId : "";
            if (m.id == cur) { Close(); GameManager.I.Play(); return; }
            // мир строится один раз при запуске, поэтому для другой карты запоминаем выбор и перезапускаем сцену
            PlayerPrefs.SetString("start_map", m.id); PlayerPrefs.Save();
            Game.Save();
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }
}
