using UnityEngine;

namespace ChinaFishing
{
    // Вибрация заданной длительности (мс). Handheld.Vibrate() не умеет менять длину, поэтому на Android вызываем Vibrator напрямую.
    public static class Haptics
    {
        public static void Vibrate(long ms)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var act = up.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var vib = act.Call<AndroidJavaObject>("getSystemService", "vibrator"))
                {
                    if (vib != null) vib.Call("vibrate", ms);
                }
            }
            catch { Handheld.Vibrate(); }   // запасной вариант; заодно Unity сам добавит разрешение VIBRATE
#elif UNITY_IOS && !UNITY_EDITOR
            Handheld.Vibrate();
#endif
        }
    }
}
