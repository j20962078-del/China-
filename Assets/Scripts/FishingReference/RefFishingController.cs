using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChinaFishing.Reference
{
    public class RefFishingController : MonoBehaviour
    {
        [Header("References")]
        public Transform rodTip;
        public Transform floatTransform;
        public LineRenderer lineRenderer;
        public RefRodController rodController;
        public RefFloatController floatController;
        public AudioSource audioSource;

        [Header("UI")]
        public Slider castPowerSlider;
        public Slider fightProgressSlider;   // тонкая зелёная полоска внизу
        public GameObject castUI;
        public GameObject fightUI;
        public GameObject liftRodHint;
        public RectTransform reelTouchZone;  // большая невидимая зона подмотки

        [Header("Settings")]
        public float maxCastDistance = 23f;
        public float biteWaitMin = 3.2f;
        public float biteWaitMax = 12f;
        public float landingDistance = 3.5f;
        public float reelSpeed = 1.9f;
        public float baseFishPull = 0.65f;
        public float swipeUpFraction = 0.12f;   // доля высоты экрана для свайпа вверх

        [Header("Line")]
        public int linePoints = 18;
        public float lineSag = 0.55f;

        [Header("Sounds")]
        public AudioClip castSound, splashSound, biteSound, reelSound, liftSound, catchSound;

        [Header("Vibration (мс)")]
        public int vibLight = 35;
        public int vibMedium = 70;
        public int vibHeavy = 130;

        RefFishingState state = RefFishingState.Idle;
        float castPower, fightProgress, swipeY;
        bool isHoldingCast, isReeling, swiping, lifting;
        RefBiteType currentBite;
        RefFishData currentFish;
        GameObject spawnedFish;
        Vector3[] linePositions;
        const float WaterY = 0.04f;

        void Start()
        {
            linePositions = new Vector3[linePoints];
            lineRenderer.positionCount = linePoints;
            if (fightProgressSlider) fightProgressSlider.gameObject.SetActive(false);
            if (liftRodHint) liftRodHint.SetActive(false);
            SetState(RefFishingState.Idle);

            if (reelTouchZone != null)
            {
                var trigger = reelTouchZone.GetComponent<EventTrigger>();
                if (trigger == null) trigger = reelTouchZone.gameObject.AddComponent<EventTrigger>();
                AddTrigger(trigger, EventTriggerType.PointerDown, true);
                AddTrigger(trigger, EventTriggerType.PointerUp, false);
                AddTrigger(trigger, EventTriggerType.PointerExit, false);
            }
        }

        void AddTrigger(EventTrigger t, EventTriggerType type, bool value)
        {
            var e = new EventTrigger.Entry { eventID = type };
            e.callback.AddListener(_ => isReeling = value);
            t.triggers.Add(e);
        }

        void Update()
        {
            UpdateLine();
            switch (state)
            {
                case RefFishingState.Casting: HandleCasting(); break;
                case RefFishingState.Fighting: HandleFighting(); break;
                case RefFishingState.Landing: HandleLanding(); break;
            }
        }

        // кнопка заброса: повесить на Pointer Down / Pointer Up
        public void OnCastPointerDown()
        {
            if (state != RefFishingState.Idle) return;
            isHoldingCast = true; castPower = 0f;
            castPowerSlider.gameObject.SetActive(true);
            SetState(RefFishingState.Casting);
        }

        public void OnCastPointerUp()
        {
            if (!isHoldingCast) return;
            isHoldingCast = false;
            castPowerSlider.gameObject.SetActive(false);
            StartCoroutine(DoCast(Mathf.Clamp01(castPower)));
        }

        void HandleCasting()
        {
            if (!isHoldingCast) return;
            castPower += Time.deltaTime * 1.4f;
            if (castPower > 1f) castPower = 0f;
            castPowerSlider.value = castPower;
        }

        IEnumerator DoCast(float power)
        {
            rodController.PlayCast();
            Play(castSound);
            yield return new WaitForSeconds(0.32f);

            Vector3 target = transform.position + transform.forward * (8.5f + power * maxCastDistance);
            target += Random.insideUnitSphere * 1.4f;
            target.y = WaterY;

            yield return floatController.FlyTo(target, 1.05f + power * 0.15f);
            Play(splashSound);
            ChinaFishing.Haptics.Vibrate(30);

            SetState(RefFishingState.WaitingBite);
            yield return new WaitForSeconds(Random.Range(biteWaitMin, biteWaitMax));

            float r = Random.value;
            currentBite = r < 0.45f ? RefBiteType.Light : (r < 0.8f ? RefBiteType.Medium : RefBiteType.Heavy);
            currentFish = RefFishDatabase.Instance != null ? RefFishDatabase.Instance.GetRandomFish(currentBite) : null;
            if (currentFish == null) { Debug.LogWarning("RefFishDatabase пуст — добавьте рыб."); ResetFishing(); yield break; }

            floatController.StartBite(currentBite);
            Play(biteSound);
            ChinaFishing.Haptics.Vibrate(currentBite == RefBiteType.Heavy ? vibHeavy : currentBite == RefBiteType.Medium ? vibMedium : vibLight);

            fightProgress = 0f; lifting = false;
            if (fightProgressSlider) { fightProgressSlider.value = 0f; fightProgressSlider.gameObject.SetActive(true); }
            if (fightUI) fightUI.SetActive(true);
            SetState(RefFishingState.Fighting);
        }

        void HandleFighting()
        {
            float pull = baseFishPull * currentFish.pullMultiplier;
            if (currentBite == RefBiteType.Light) pull *= 0.55f;
            if (currentBite == RefBiteType.Heavy) pull *= 1.45f;

            if (isReeling)
            {
                fightProgress += reelSpeed * Time.deltaTime;
                fightProgress -= pull * Time.deltaTime * Random.Range(0.7f, 1.15f);
                rodController.SetBend(0.75f + fightProgress * 0.25f);
                floatController.PullTowards(transform.position, 3.1f);
            }
            else
            {
                fightProgress -= pull * 0.7f * Time.deltaTime;
                rodController.SetBend(fightProgress * 0.5f);
                floatController.PullTowards(transform.position, 0.35f);
            }
            fightProgress = Mathf.Clamp01(fightProgress);
            if (fightProgressSlider) fightProgressSlider.value = fightProgress;

            float d = Vector3.Distance(transform.position, floatTransform.position);
            if (d <= landingDistance && fightProgress > 0.5f)
            {
                SetState(RefFishingState.Landing);
                if (liftRodHint) liftRodHint.SetActive(true);
                ChinaFishing.Haptics.Vibrate(25);
            }
        }

        // исправлено: в исходнике ветка подмотки была недостижима; теперь подъём — свайп вверх (или стрелка вверх на ПК), подмотка продолжается
        void HandleLanding()
        {
            if (lifting) return;
            if (isReeling) floatController.PullTowards(transform.position, 2.4f);
            rodController.SetBend(0.9f);

            if (Input.GetMouseButtonDown(0)) { swiping = true; swipeY = Input.mousePosition.y; }
            if (!Input.GetMouseButton(0)) swiping = false;
            bool swipe = swiping && Input.mousePosition.y - swipeY > Screen.height * swipeUpFraction;
            if (swipe || Input.GetKeyDown(KeyCode.UpArrow))
            {
                swiping = false; lifting = true;
                StartCoroutine(LiftSequence());
            }
        }

        IEnumerator LiftSequence()
        {
            if (liftRodHint) liftRodHint.SetActive(false);
            rodController.PlayLift();
            Play(liftSound);
            ChinaFishing.Haptics.Vibrate(50);

            yield return floatController.LiftOutOfWater(1.65f);

            if (currentFish.fishPrefab != null && spawnedFish == null)
            {
                spawnedFish = Instantiate(currentFish.fishPrefab, floatTransform);
                spawnedFish.transform.localPosition = new Vector3(0f, -0.38f, 0f);
                spawnedFish.transform.localRotation = Quaternion.Euler(-15f, 90f, 0f);
            }

            for (float t = 0f; t < 1.1f; t += Time.deltaTime)
            {
                floatController.PullTowards(transform.position, 4f);
                rodController.SetBend(1f);
                yield return null;
            }

            Play(catchSound);
            ChinaFishing.Haptics.Vibrate(70);

            float weight = Random.Range(currentFish.minWeight, currentFish.maxWeight);
            if (RefTrophyManager.Instance != null) RefTrophyManager.Instance.ShowCatch(currentFish, weight);
            SetState(RefFishingState.Caught);
            if (fightUI) fightUI.SetActive(false);
        }

        public void ResetFishing()
        {
            if (spawnedFish) Destroy(spawnedFish);
            spawnedFish = null; lifting = false;
            floatController.ResetFloat(rodTip.position);
            rodController.ResetBend();
            if (fightProgressSlider) fightProgressSlider.gameObject.SetActive(false);
            if (liftRodHint) liftRodHint.SetActive(false);
            SetState(RefFishingState.Idle);
        }

        void SetState(RefFishingState s)
        {
            state = s;
            if (castUI) castUI.SetActive(s == RefFishingState.Idle || s == RefFishingState.Casting);
        }

        // провисающая леска: чем больше натяжение, тем меньше провис
        void UpdateLine()
        {
            if (lineRenderer == null || rodTip == null || floatTransform == null) return;
            Vector3 a = rodTip.position, b = floatTransform.position;
            float tension = (state == RefFishingState.Fighting || state == RefFishingState.Landing) ? fightProgress : 0.15f;
            for (int i = 0; i < linePoints; i++)
            {
                float t = i / (float)(linePoints - 1);
                Vector3 p = Vector3.Lerp(a, b, t);
                p.y -= Mathf.Sin(t * Mathf.PI) * lineSag * (1f - tension * 0.85f);
                linePositions[i] = p;
            }
            lineRenderer.SetPositions(linePositions);
        }

        void Play(AudioClip c) { if (audioSource && c) audioSource.PlayOneShot(c); }
    }
}
