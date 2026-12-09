using UnityEngine;
using TMPro;

namespace ChinaFishing
{
    // Часы на экране (ЧЧ:ММ) из DayNightCycle.
    public class TimeDisplayUI : MonoBehaviour
    {
        public DayNightCycle dayNightCycle;
        public TextMeshProUGUI timeText;

        int lastMinute = -1;

        void Update()
        {
            if (dayNightCycle == null || timeText == null) return;

            int hours = Mathf.FloorToInt(dayNightCycle.currentTime);
            int minutes = Mathf.FloorToInt((dayNightCycle.currentTime - hours) * 60f);
            int stamp = hours * 60 + minutes;
            if (stamp == lastMinute) return;   // текст меняем только раз в минуту
            lastMinute = stamp;
            timeText.text = string.Format("{0:00}:{1:00}", hours, minutes);
        }
    }
}
