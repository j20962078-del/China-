using UnityEngine;

// Модуль по присланному коду: поплавочная рыбалка с DOTween. Живёт отдельно в ChinaFishing.Reference,
// не пересекается с рабочей системой (ChinaFishing.FishingController) и компилируется без DOTween (см. RefFloatController).
namespace ChinaFishing.Reference
{
    public enum RefFishingState { Idle, Casting, WaitingBite, Fighting, Landing, Caught }

    public enum RefBiteType { Light, Medium, Heavy }

    [System.Serializable]
    public class RefFishData
    {
        public string fishName;
        public GameObject fishPrefab;
        public float minWeight = 0.1f;
        public float maxWeight = 2.5f;
        public RefBiteType preferredBite = RefBiteType.Medium;
        public float pullMultiplier = 1f;
        public float xpReward = 10f;
        public int sellPrice = 5;
        public Sprite icon;
    }

    public class RefFishDatabase : MonoBehaviour
    {
        public static RefFishDatabase Instance;
        public RefFishData[] allFish;

        void Awake() { Instance = this; }

        public RefFishData GetRandomFish(RefBiteType bite)
        {
            if (allFish == null || allFish.Length == 0) return null;
            var suitable = System.Array.FindAll(allFish, f => f.preferredBite == bite);
            if (suitable.Length == 0) suitable = allFish;
            return suitable[Random.Range(0, suitable.Length)];
        }
    }
}
