using System.Collections;
using UnityEngine;
#if DOTWEEN
using DG.Tweening;
#endif

namespace ChinaFishing.Reference
{
    // Поплавок. Если в проекте есть DOTween (символ DOTWEEN) — анимации на DOTween как в присланном коде,
    // иначе те же движения на корутинах, чтобы проект собирался и без пакета.
    public class RefFloatController : MonoBehaviour
    {
        public float waterY = 0.04f;
        public float flyArc = 4.3f;

        RefBiteType biteType;
        bool biting, bobbing;
        float biteIntensity;

#if DOTWEEN
        Tween bobTween, biteTween;

        public IEnumerator FlyTo(Vector3 target, float duration)
        {
            transform.DOKill();
            Vector3 start = transform.position;
            Tween t = DOVirtual.Float(0f, 1f, duration, v =>
            {
                Vector3 pos = Vector3.Lerp(start, target, v);
                pos.y += Mathf.Sin(v * Mathf.PI) * flyArc;
                transform.position = pos;
            }).SetEase(Ease.OutQuad);
            yield return t.WaitForCompletion();
            transform.position = target;
            StartIdleBob();
        }

        void StartIdleBob()
        {
            bobTween?.Kill();
            bobTween = transform.DOMoveY(waterY + 0.03f, 1.6f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine);
        }

        public void StartBite(RefBiteType type)
        {
            biteType = type; biting = true;
            bobTween?.Kill();
            float k = type == RefBiteType.Heavy ? 1.5f : (type == RefBiteType.Medium ? 1f : 0.55f);
            biteTween?.Kill();
            biteTween = transform.DOShakePosition(999f, new Vector3(0.05f, 0.11f, 0.04f) * k, 25, 90f, false, true).SetLoops(-1);
        }

        public IEnumerator LiftOutOfWater(float height)
        {
            biting = false;
            biteTween?.Kill(); bobTween?.Kill();
            yield return transform.DOMoveY(transform.position.y + height, 0.7f).SetEase(Ease.OutCubic).WaitForCompletion();
        }

        public void ResetFloat(Vector3 handPos)
        {
            transform.DOKill(); biting = false; transform.position = handPos;
        }
#else
        float baseY;

        public IEnumerator FlyTo(Vector3 target, float duration)
        {
            bobbing = false; biting = false;
            Vector3 start = transform.position;
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float v = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / duration), 2f);   // OutQuad
                Vector3 pos = Vector3.Lerp(start, target, v);
                pos.y += Mathf.Sin(v * Mathf.PI) * flyArc;
                transform.position = pos;
                yield return null;
            }
            transform.position = target;
            baseY = waterY;
            bobbing = true;
        }

        public void StartBite(RefBiteType type)
        {
            biteType = type; biting = true; bobbing = false;
            biteIntensity = type == RefBiteType.Heavy ? 1.5f : (type == RefBiteType.Medium ? 1f : 0.55f);
        }

        public IEnumerator LiftOutOfWater(float height)
        {
            biting = false; bobbing = false;
            float y0 = transform.position.y;
            for (float t = 0f; t < 0.7f; t += Time.deltaTime)
            {
                float v = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / 0.7f), 3f);       // OutCubic
                var p = transform.position; p.y = y0 + height * v; transform.position = p;
                yield return null;
            }
        }

        public void ResetFloat(Vector3 handPos) { biting = false; bobbing = false; transform.position = handPos; }

        void Update()
        {
            if (bobbing)
            {
                var p = transform.position; p.y = baseY + 0.03f * (0.5f + 0.5f * Mathf.Sin(Time.time * Mathf.PI / 1.6f)); transform.position = p;
            }
            else if (biting)
            {
                float n = Time.time * 25f;
                var p = transform.position;
                p.x += (Mathf.PerlinNoise(n, 0f) - 0.5f) * 0.05f * biteIntensity;
                p.z += (Mathf.PerlinNoise(0f, n) - 0.5f) * 0.04f * biteIntensity;
                p.y = waterY + (Mathf.PerlinNoise(n, n) - 0.5f) * 0.11f * biteIntensity;
                transform.position = p;
            }
        }
#endif

        public void PullTowards(Vector3 playerPos, float speed)
        {
            Vector3 dir = playerPos - transform.position; dir.y = 0f;
            if (dir.magnitude > 0.08f)
            {
                var pos = transform.position + dir.normalized * speed * Time.deltaTime;
                pos.y = waterY;
                transform.position = pos;
            }
        }
    }
}
