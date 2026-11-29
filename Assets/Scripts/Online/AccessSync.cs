using System;
using UnityEngine;

namespace ChinaFishing
{
    // Статусы и права игрока с сервера (Tester, VIP и т.д.) и применение уровня/опыта,
    // изменённых из админ-панели. Без входа или без связи ничего не делает.
    public class AccessSync : MonoBehaviour
    {
        public static AccessSync I;

        [Serializable] public class StatusInfo { public string id; public string title; public string color; public string icon; }
        [Serializable] class Access { public StatusInfo[] statuses; public string[] permissions; }

        const float PollSec = 60f;

        public StatusInfo[] Statuses = new StatusInfo[0];
        string[] perms = new string[0];
        bool busy;
        float next;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { I = null; }

        public static AccessSync Create()
        {
            if (I != null) return I;
            var g = new GameObject("Статусы-сервис");
            DontDestroyOnLoad(g);
            I = g.AddComponent<AccessSync>();
            return I;
        }

        void OnDestroy() { if (I == this) I = null; }

        // Есть ли у игрока право с таким ключом (ключи задаются в админ-панели)
        public static bool Has(string perm)
        {
            if (I == null || string.IsNullOrEmpty(perm)) return false;
            foreach (var p in I.perms) if (p == perm) return true;
            return false;
        }

        // Например: "  [Tester · VIP]" (пусто, если статусов нет)
        public string BadgeText()
        {
            if (Statuses == null || Statuses.Length == 0) return "";
            string s = "";
            for (int i = 0; i < Statuses.Length; i++) s += (i > 0 ? " · " : "") + Statuses[i].title;
            return "  [" + s + "]";
        }

        void Update()
        {
            var a = AuthManager.I;
            ApplyStats(a);

            bool can = a != null && a.LoggedIn && !a.Offline && ServerConfig.IsConfigured;
            if (!can)
            {
                if (Statuses.Length > 0 || perms.Length > 0) { Statuses = new StatusInfo[0]; perms = new string[0]; }
                next = 0f;
                return;
            }
            if (busy || Time.unscaledTime < next) return;
            busy = true;
            a.GetToken(tok =>
            {
                if (tok == null) { busy = false; next = Time.unscaledTime + 15f; return; }
                Http.Send("POST", "/rest/v1/rpc/my_access", "{}", tok, r =>
                {
                    busy = false;
                    if (!r.ok) { next = Time.unscaledTime + 15f; return; }
                    next = Time.unscaledTime + PollSec;
                    try
                    {
                        var acc = JsonUtility.FromJson<Access>(r.body);
                        if (acc != null)
                        {
                            Statuses = acc.statuses != null ? acc.statuses : new StatusInfo[0];
                            perms = acc.permissions != null ? acc.permissions : new string[0];
                        }
                    }
                    catch (Exception e) { Debug.LogWarning("Статусы не разобраны: " + e.Message); }
                });
            });
        }

        // Администратор изменил уровень/опыт: применяем один раз (по номеру ревизии)
        static void ApplyStats(AuthManager a)
        {
            if (a == null || a.Profile == null || Game.S == null) return;
            if (a.Profile.stats_rev <= Game.S.statsRev) return;
            Game.S.level = Mathf.Clamp(a.Profile.level, 1, 99);
            Game.S.xp = (int)Math.Min(Math.Max(a.Profile.xp, 0L), 2000000000L);
            Game.S.statsRev = a.Profile.stats_rev;
            Game.Save(); Game.Notify();
        }
    }
}
