using UnityEngine;

namespace ChinaFishing
{
    // Покачивание камыша и растений. Для телефона: объекты дальше cullDistance от камеры не обновляются.
    // Для очень плотных камышей лучше качать шейдером (у игры уже есть ветер в Atmosphere); этот скрипт — для отдельных групп.
    public class VegetationSway : MonoBehaviour
    {
        [Header("Настройки")]
        public float swayAmount = 0.045f;
        public float swaySpeed = 1.15f;
        public float rotationMultiplier = 13f;
        public float cullDistance = 40f;

        Transform tr;
        Vector3 startPosition;
        Quaternion startRotation;
        float randomOffset;
        Camera cam;

        void Start()
        {
            tr = transform;
            startPosition = tr.localPosition;
            startRotation = tr.localRotation;
            randomOffset = Random.Range(0f, 100f);
        }

        void Update()
        {
            if (cam == null) cam = Camera.main;
            if (cam != null && (cam.transform.position - tr.position).sqrMagnitude > cullDistance * cullDistance) return;

            float time = Time.time * swaySpeed + randomOffset;
            float swayX = Mathf.Sin(time) * swayAmount;
            float swayZ = Mathf.Cos(time * 0.73f) * swayAmount * 0.7f;

            tr.localPosition = startPosition + new Vector3(swayX, 0f, swayZ);
            tr.localRotation = startRotation * Quaternion.Euler(swayX * rotationMultiplier, 0f, swayZ * rotationMultiplier * 0.8f);
        }
    }
}
