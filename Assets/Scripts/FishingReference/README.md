# Модуль «поплавочная рыбалка» по присланному коду

Отдельная от рабочей игры реализация (`ChinaFishing.Reference`, классы с префиксом `Ref`):
RefFishingController, RefFloatController, RefRodController, RefFishDatabase/RefFishData, RefTrophyManager.
Использует DOTween, если он есть в проекте (символ `DOTWEEN`), иначе те же анимации на корутинах.
Рабочая игра (`ChinaFishing.FishingController`) этим модулем не затрагивается.
