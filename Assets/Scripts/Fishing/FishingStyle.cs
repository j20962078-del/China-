using UnityEngine;

namespace ChinaFishing
{
    // Стиль ловли определяется категорией удилища: Фидерные/Карповые/Пикерные/Маркерные — Фидер, Поплавочные — Поплавок, Спиннинговые — Спиннинг
    public enum FishingStyle { None, Feeder, Float, Spinning }

    public static class FishingStyles
    {
        public static FishingStyle Detect(ItemDef rod, ItemDef rig)
        {
            if (rod != null)
            {
                switch (rod.cat)
                {
                    case ItemCategory.Фидерные:
                    case ItemCategory.Карповые:
                    case ItemCategory.Пикерные:
                    case ItemCategory.Маркерные:
                        return FishingStyle.Feeder;
                    case ItemCategory.Поплавочные: return FishingStyle.Float;
                    case ItemCategory.Спиннинговые: return FishingStyle.Spinning;
                }
            }
            // базовые удилища («Удочки») — по оснастке
            if (rig != null)
            {
                if (rig.id == "rig_bottom") return FishingStyle.Feeder;
                if (rig.id == "rig_spin") return FishingStyle.Spinning;
            }
            return FishingStyle.Float;
        }
    }
}
