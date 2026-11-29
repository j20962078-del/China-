using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ChinaFishing
{
    // Серверный кошелёк. Баланс хранит сервер; игра держит его копию в Game.S.money / Game.S.gold
    // (для интерфейса и сохранения), сообщает серверу о каждом списании и начислении
    // и раз в 30 секунд подтягивает актуальный баланс (так выдача из админ-панели доходит до игрока).
    // Без входа в аккаунт или без связи игра работает как раньше, по локальному балансу.
    public class WalletSync : MonoBehaviour
    {
        public static WalletSync I;

        [Serializable] class Bal { public long silver; public long gold; public bool seeded; }
        class Op { public long silver; public long gold; public bool spend; public string reason; }

        const float PollSec = 30f;
        const long MaxEarnPerOp = 5000000L; // совпадает с пределом в wallet_earn на сервере

        // true, когда баланс игрока принадлежит серверу
        public bool Active { get; private set; }

        readonly Queue<Op> queue = new Queue<Op>();
        bool initBusy, opBusy, pollBusy;
        float nextPoll, retryAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { I = null; }

        public static WalletSync Create()
        {
            if (I != null) return I;
            var g = new GameObject("Кошелёк-сервис");
            DontDestroyOnLoad(g);
            I = g.AddComponent<WalletSync>();
            return I;
        }

        void OnDestroy() { if (I == this) I = null; }

        // Вызывается из CurrencyManager при каждом изменении баланса
        public static void Report(long silver, long gold, bool spend, string reason)
        {
            if (I == null || !I.Active) return;
            if (spend)
            {
                if (silver <= 0 && gold <= 0) return;
                I.queue.Enqueue(new Op { silver = silver, gold = gold, spend = true, reason = reason });
            }
            else
            {
                // начисляется только серебро; большие суммы режем на части под предел сервера
                long left = silver;
                while (left > 0)
                {
                    long part = Math.Min(left, MaxEarnPerOp);
                    I.queue.Enqueue(new Op { silver = part, spend = false, reason = reason });
                    left -= part;
                }
            }
        }

        void Update()
        {
            var a = AuthManager.I;
            bool can = a != null && a.LoggedIn && !a.Offline && ServerConfig.IsConfigured && Game.S != null;
            if (!can)
            {
                if (Active) { Active = false; queue.Clear(); }
                return;
            }
            float now = Time.unscaledTime;
            if (!Active)
            {
                if (!initBusy && now >= retryAt) StartCoroutine(Init());
                return;
            }
            if (opBusy || pollBusy) return;
            if (queue.Count > 0) { if (now >= retryAt) StartCoroutine(Process()); return; }
            if (now >= nextPoll) StartCoroutine(Poll());
        }

        static Bal ParseBal(ApiResult r)
        {
            if (r == null || !r.ok) return null;
            try { return JsonUtility.FromJson<Bal>(r.body); }
            catch (Exception) { return null; }
        }

        // Показываем на экране и сохраняем баланс, который назвал сервер
        static void Apply(Bal b)
        {
            if (b == null || Game.S == null) return;
            int s = (int)Math.Min(Math.Max(b.silver, 0L), 2000000000L);
            int g = (int)Math.Min(Math.Max(b.gold, 0L), 2000000000L);
            if (Game.S.money == s && Game.S.gold == g) return;
            Game.S.money = s; Game.S.gold = g;
            Game.Save(); Game.Notify();
        }

        IEnumerator Token(Action<string> done)
        {
            string tok = null; bool got = false;
            AuthManager.I.GetToken(t => { tok = t; got = true; });
            while (!got) yield return null;
            done(tok);
        }

        IEnumerator Call(string fn, string json, string tok, Action<ApiResult> done)
        {
            ApiResult res = null;
            Http.Send("POST", "/rest/v1/rpc/" + fn, json, tok, x => { res = x; });
            while (res == null) yield return null;
            done(res);
        }

        IEnumerator Init()
        {
            initBusy = true;
            string tok = null;
            yield return Token(t => { tok = t; });
            if (tok == null) { retryAt = Time.unscaledTime + 10f; initBusy = false; yield break; }

            ApiResult r = null;
            yield return Call("wallet_get", "{}", tok, x => { r = x; });
            Bal b = ParseBal(r);
            if (b != null && !b.seeded && Game.S != null)
            {
                // Первый вход этого аккаунта после появления серверной валюты: переносим локальный баланс один раз
                string body = "{\"p_silver\":" + Game.S.money + ",\"p_gold\":" + Game.S.gold + "}";
                yield return Call("wallet_seed", body, tok, x => { r = x; });
                b = ParseBal(r);
            }
            if (b != null)
            {
                Active = true;
                Apply(b);
                nextPoll = Time.unscaledTime + PollSec;
            }
            else retryAt = Time.unscaledTime + 15f;
            initBusy = false;
        }

        IEnumerator Poll()
        {
            pollBusy = true;
            string tok = null;
            yield return Token(t => { tok = t; });
            if (tok != null)
            {
                ApiResult r = null;
                yield return Call("wallet_get", "{}", tok, x => { r = x; });
                var b = ParseBal(r);
                // если за время запроса появились новые операции, их результат важнее
                if (b != null && queue.Count == 0)
                {
                    if (!b.seeded) Active = false; // кошелёк пропал: пройдём инициализацию заново
                    else Apply(b);
                }
            }
            nextPoll = Time.unscaledTime + PollSec;
            pollBusy = false;
        }

        IEnumerator Process()
        {
            opBusy = true;
            var op = queue.Peek();
            string tok = null;
            yield return Token(t => { tok = t; });
            if (tok == null) { retryAt = Time.unscaledTime + 5f; opBusy = false; yield break; }

            string fn, body;
            string reason = string.IsNullOrEmpty(op.reason) ? "game" : op.reason;
            if (op.spend)
            {
                fn = "wallet_spend";
                body = "{\"p_silver\":" + op.silver + ",\"p_gold\":" + op.gold + ",\"p_reason\":\"" + reason + "\"}";
            }
            else
            {
                fn = "wallet_earn";
                body = "{\"p_silver\":" + op.silver + ",\"p_reason\":\"" + reason + "\"}";
            }

            ApiResult r = null;
            yield return Call(fn, body, tok, x => { r = x; });

            if (r.ok)
            {
                queue.Dequeue();
                if (queue.Count == 0) Apply(ParseBal(r));
            }
            else if (r.network || r.code >= 500)
            {
                retryAt = Time.unscaledTime + 5f; // связи нет: попробуем ту же операцию позже
            }
            else
            {
                // Сервер отклонил операцию (не хватает средств, бан и т.п.): показываем настоящий баланс
                queue.Dequeue();
                if (r.body != null && r.body.Contains("wallet_not_initialized")) { Active = false; queue.Clear(); }
                nextPoll = 0f;
            }
            opBusy = false;
        }
    }
}
