using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChinaFishing.Reference
{
    [System.Serializable]
    public class RefCaughtFish
    {
        public string name; public float weight, length, xp; public int price; public Sprite icon;
    }

    public class RefTrophyManager : MonoBehaviour
    {
        public static RefTrophyManager Instance;

        public GameObject catchScreen;
        public TextMeshProUGUI nameText, weightText, lengthText, priceText, xpText;
        public Image fishIcon;
        public Transform fishModelParent;
        public RefFishingController fishing;
        public List<RefCaughtFish> inventory = new List<RefCaughtFish>();

        void Awake() { Instance = this; }

        public void ShowCatch(RefFishData data, float weight)
        {
            float length = weight * Random.Range(18f, 28f);
            var caught = new RefCaughtFish
            {
                name = data.fishName, weight = weight, length = length,
                price = Mathf.RoundToInt(data.sellPrice * (weight / data.maxWeight) * 1.2f),
                xp = data.xpReward * (0.8f + weight / data.maxWeight), icon = data.icon
            };
            inventory.Add(caught);

            nameText.text = caught.name;
            weightText.text = caught.weight.ToString("F2") + " кг";
            lengthText.text = caught.length.ToString("F1") + " см";
            priceText.text = "+" + caught.price + " сер.";
            xpText.text = "+" + caught.xp.ToString("F0") + " XP";
            if (fishIcon) fishIcon.sprite = caught.icon;

            if (fishModelParent != null && fishModelParent.childCount > 0) Destroy(fishModelParent.GetChild(0).gameObject);
            if (data.fishPrefab != null && fishModelParent != null)
            {
                var model = Instantiate(data.fishPrefab, fishModelParent);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one * 1.2f;
            }
            catchScreen.SetActive(true);
        }

        RefFishingController Fishing() { if (fishing == null) fishing = FindFirstObjectByType<RefFishingController>(); return fishing; }

        public void KeepFish() { catchScreen.SetActive(false); if (Fishing() != null) Fishing().ResetFishing(); }

        public void ReleaseFish()
        {
            if (inventory.Count > 0) inventory.RemoveAt(inventory.Count - 1);
            catchScreen.SetActive(false);
            if (Fishing() != null) Fishing().ResetFishing();
        }
    }
}
