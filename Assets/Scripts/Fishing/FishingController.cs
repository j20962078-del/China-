using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ChinaFishing
{
    public enum BiteKind { Лёгкая, Средняя, Тяжёлая }

    public enum FState { Нет, Готов, Замах, Заброс, Ожидание, Поклёвка, Вываживание, Итог }

    public class CatchResult
    {
        public FishDef fish; public float weight, length; public bool record, firstTime; public int value, xp; public bool levelUp;
    }

    // Цикл: Готов → Замах → Заброс → Ожидание → Поклёвка → (подсечка) → Вываживание → Итог → Готов
    // Заброс, переданный подставке (или взятый с неё)
    public class StandCast { public float x, z, weight, length, waitLeft; public string fishId = ""; }

    public class FishingController : MonoBehaviour
    {
        public static FishingController I;
        public FState state = FState.Нет;
        public PlayerController player;
        public CameraRig cam;

        public System.Action<string> OnMessage;
        public System.Action<CatchResult> OnCatch;
        public System.Action OnStateChanged;

        public float power;
        public Vector3 target;
        public float castDistance;

        Transform bobber;
        public Transform BobberTransform { get { return bobber; } }   // для живого вида поплавка в окошке поклёвки
        LineRenderer line;
        Vector3 bobberPos, castStart;
        float castT, castDur = 0.9f;
        Coroutine castCo;

        float waitTimer, biteTimer, nibbleTimer;
        bool noFishHere, groundbaitActive, hookRisk;
        MapZoneSync.Zone zone;   // место клёва под поплавком (с сервера); null — зоны нет
        FishDef hooked; float hookedWeight, hookedLength;

        public float tension, stamina, dist, startDist;
        public int pullDir = 1;
        public bool reeling;
        public float pullBurst;
        public float biteWindowLeft;
        public BiteKind biteKind = BiteKind.Средняя;   // тип поклёвки: по весу рыбы (лёгкая / средняя / тяжёлая)
        public float landingDistance = 3.5f;           // с этого расстояния нужно поднять удилище
        public bool liftReady, lifting;                // финальная фаза: ждём подъём удилища / рыба выходит из воды
        float liftT, liftH, liftWait;
        float dirTimer, burstTimer, overTension, idleTimer, fishAngle, fishForce, strength;
        GameObject heldFish;
        FishOnHook fishVis;                 // 3D-рыба под водой во время вываживания
        float slipRisk, lastTension; bool slipWarned;
        public CatchResult lastResult;
        bool resolved = true;

        public bool HasPendingCatch { get { return lastResult != null && !resolved; } }

        void Awake()
        {
            if (I != null && I != this) { Destroy(gameObject); return; }
            I = this;
            var b = new GameObject("Поплавок").transform;
            WorldBuilder.Prim(PrimitiveType.Sphere, b, Vector3.zero, new Vector3(0.09f, 0.12f, 0.09f), Mats.Lit(245, 245, 245, 0.5f));
            WorldBuilder.Prim(PrimitiveType.Sphere, b, new Vector3(0, 0.07f, 0), new Vector3(0.085f, 0.09f, 0.085f), Mats.Lit(230, 50, 40, 0.5f));
            WorldBuilder.Prim(PrimitiveType.Cylinder, b, new Vector3(0, 0.18f, 0), new Vector3(0.01f, 0.07f, 0.01f), Mats.Lit(250, 220, 50, 0.4f));
            bobber = b; b.gameObject.SetActive(false);
            line = new GameObject("Леска").AddComponent<LineRenderer>();
            line.positionCount = 12; line.startWidth = 0.014f; line.endWidth = 0.01f; line.numCapVertices = 2;
            line.material = Mats.Lit(240, 240, 240, 0.2f);
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.enabled = false;
        }

        void OnDestroy()
        {
            if (I == this) I = null;
            if (bobber != null) Destroy(bobber.gameObject);
            if (line != null) Destroy(line.gameObject);
            if (heldFish != null) Destroy(heldFish);
            DestroyFishVis();
        }

        void DestroyFishVis() { if (fishVis != null) Destroy(fishVis.gameObject); fishVis = null; }

        // ---------------- СНАСТИ ----------------
        public ItemDef Rod { get { return GameData.GetItem(Game.S.rod); } }
        public ItemDef Reel { get { return GameData.GetItem(Game.S.reel); } }
        public ItemDef Line_ { get { return GameData.GetItem(Game.S.line); } }
        public ItemDef Hook { get { return GameData.GetItem(Game.S.hook); } }
        public ItemDef Float_ { get { return GameData.GetItem(Game.S.floatId); } }
        public ItemDef Sinker { get { return GameData.GetItem(Game.S.sinker); } }
        public ItemDef Rig { get { return GameData.GetItem(Game.S.rig); } }
        public ItemDef Bait { get { return GameData.GetItem(Game.S.bait); } }

        // насколько глубоко опускается наживка (грузило 5 г → 3 м, 15 г → 7,7 м, 40 г → 19 м)
        float SinkReach { get { return 1f + Sinker.power * 0.45f; } }
        // самая тяжёлая рыба, которую уверенно держит крючок
        float HookMax { get { return Hook.power < 0.9f ? 3f : Hook.power < 1.1f ? 15f : 9999f; } }

        void Msg(string s) { if (OnMessage != null) OnMessage(s); }
        FishBite bite;

        // ---- стиль ловли и серия лёгких клевков ----
        public FishingStyle Style = FishingStyle.None;
        int seriesLeft; float seriesT; bool seriesDone;

        // Определяет стиль по категории удилища и настраивает пружину поклёвки под него
        public void DetectStyle()
        {
            Style = FishingStyles.Detect(Rod, Rig);
            Bite().Configure(Style);
        }

        // Клевок: гнёт вершинку и качает поплавок/кончик в окошке поклёвки
        void DoNibble(float k)
        {
            Bite().Nibble(k);
            if (BiteWindowUI.I != null) BiteWindowUI.I.Pulse(k);
        }
        // Поклёвка гнёт вершинку удилища; компонент создаётся при первом обращении, удилище подставляется заново (оно меняется в рюкзаке)
        FishBite Bite()
        {
            if (bite == null) bite = gameObject.AddComponent<FishBite>();
            var rb = player != null && player.model != null ? player.model.rodBend : null;
            if (bite.rod != rb) bite.rod = rb;
            if (rb != null) rb.pullTarget = bobber;
            return bite;
        }

        void SetState(FState s)
        {
            if (s != FState.Вываживание) Bite().Release();   // рыба сошла, поймана или ловля закончена
            state = s;
            // Ходить можно всегда, кроме выбора направления, замаха и самого заброса. Во время вываживания
            // отклонение джойстика влево/вправо по-прежнему считается противодействием рыбе.
            if (player != null && s != FState.Нет)
                player.frozen = s == FState.Готов || s == FState.Замах || s == FState.Заброс;
            if (OnStateChanged != null) OnStateChanged();
        }

        public bool CanFishHere()
        {
            var p = player.transform.position;
            for (int a = 0; a < 360; a += 30)
                for (float r = 3f; r <= 9f; r += 3f)
                {
                    var q = p + Quaternion.Euler(0, a, 0) * Vector3.forward * r;
                    if (WorldBuilder.H(q.x, q.z) < -0.3f) return true;
                }
            return false;
        }

        public void ToggleFishing()
        {
            if (state == FState.Нет)
            {
                if (!CanFishHere()) { Msg("Подойдите ближе к воде, чтобы ловить рыбу."); return; }
                if (!EnsureBait()) return;
                player.frozen = true; player.fishingPose = true; cam.fishingView = true;
                SetState(FState.Готов);
                Msg("Выберите направление свайпом и удерживайте «Заброс».");
            }
            else if (state == FState.Готов || state == FState.Ожидание || state == FState.Поклёвка)
            {
                StopFishing();
            }
        }

        // Проверяет наживку; если закончилась — выбирает другую из имеющихся
        bool EnsureBait()
        {
            var b = Bait;
            if (b != null && Game.Owns(b.id)) return true;
            foreach (var it in GameData.Items)
                if ((it.cat == ItemCategory.Наживки || it.cat == ItemCategory.Приманки) && Game.Owns(it.id))
                {
                    Game.Equip(it);
                    Msg("Наживка закончилась. Выбрано: " + it.name);
                    return true;
                }
            Msg("Нет наживки. Купите её в магазине.");
            return false;
        }

        public void StopFishing()
        {
            StopAllCoroutines(); castCo = null;
            if (HasPendingCatch) ResolveCatch(true); // улов нельзя потерять
            ClearHeldFish();
            HideTackle();
            reeling = false; hooked = null; lastResult = null;
            if (player != null) { player.frozen = false; player.fishingPose = false; player.castAnim = -1f; player.fightShake = 0f; }
            if (cam != null) cam.fishingView = false;
            AudioManager.I?.Reel(false);
            SetState(FState.Нет);
        }

        void HideTackle()
        {
            DestroyFishVis();
            if (bobber != null) bobber.gameObject.SetActive(false);
            if (line != null) line.enabled = false;
        }

        // ---------------- ЗАБРОС ----------------
        public void BeginCharge()
        {
            if (state != FState.Готов) return;
            if (!EnsureBait()) return;
            power = 0f; SetState(FState.Замах);
        }

        public void ReleaseCast()
        {
            if (state != FState.Замах) return;
            float maxD = Rod.stat2 * (0.6f + 0.4f * Sinker.power / 40f);
            castDistance = Mathf.Lerp(3.5f, Mathf.Max(5f, maxD), Mathf.Clamp01(power));
            var fwd = Quaternion.Euler(0, cam.yaw, 0) * Vector3.forward;
            player.FaceYaw(cam.yaw);
            target = player.transform.position + fwd * castDistance;
            target.y = WorldBuilder.WaterLevel;
            bool inside = WorldBuilder.Inside(target.x, target.z);
            if (!inside || WorldBuilder.H(target.x, target.z) > -0.35f)
            {
                Msg("Сюда не достать воды. Бросьте дальше или выберите другое направление.");
                SetState(FState.Готов); return;
            }
            bool lure = Bait.cat == ItemCategory.Приманки;
            if (lure && Rig.id != "rig_spin") Msg("Приманки лучше работают со спиннинговой проводкой.");
            else if (!lure && Rig.id == "rig_spin") Msg("Для спиннинговой проводки лучше брать приманку.");
            DetectStyle(); player.sideCast = Style == FishingStyle.Spinning;   // у спиннинга свой, боковой заброс
            player.castAnim = 0f;
            castCo = StartCoroutine(CastRoutine());
        }

        IEnumerator CastRoutine()
        {
            SetState(FState.Заброс);
            // длинные поплавочные/фидерные удилища забрасываются медленнее: удилище поднимается вертикально и хлёстко идёт вперёд, как на видео
            float total = Style == FishingStyle.Spinning ? 0.75f : 1.0f;
            float t = 0f; bool launched = false; castT = 0f;
            while (t < total)
            {
                t += Time.deltaTime; player.castAnim = Mathf.Clamp01(t / total);
                if (!launched && t >= total * 0.4f)
                {
                    launched = true;
                    Bite().Nibble(3.4f);   // хлёст удилища в момент заброса
                    AudioManager.I?.Cast();
                    castStart = player.model.rodTip.position; castT = 0f;
                    bobber.gameObject.SetActive(true); line.enabled = true;
                    bobber.position = castStart;
                }
                if (launched) FlyBobber();
                yield return null;
            }
            player.castAnim = -1f;
            while (castT < 1f) { FlyBobber(); yield return null; }

            // приводнение: наживка списывается РОВНО один раз за заброс
            AudioManager.I?.Splash();
            bobberPos = target;
            var bait = Bait;
            if (bait != null && bait.consumable) Game.UseItem(bait.id, 1);
            Game.S.casts++;
            groundbaitActive = false;
            if (Game.S.groundbaitLeft <= 0)
            {
                var gb = Game.SelectedGroundbait();
                if (gb != null && Game.UseItem(gb.id, 1))
                {
                    Game.S.groundbaitId = gb.id; Game.S.groundbaitLeft = 5;
                    Msg("Прикормка высыпана: " + gb.name + " — поклёвки чаще на 5 забросов.");
                }
            }
            if (Game.S.groundbaitLeft > 0) { groundbaitActive = true; Game.S.groundbaitLeft--; }
            Game.Save(); Game.Notify();
            castCo = null;
            BeginWaiting();
        }

        void FlyBobber()
        {
            castT += Time.deltaTime / castDur;
            float t = Mathf.Clamp01(castT);
            var p = Vector3.Lerp(castStart, target, t);
            p.y += Mathf.Sin(t * Mathf.PI) * (2f + castDistance * 0.12f);
            bobber.position = p;
        }


        // ---------------- ПОДСТАВКИ ----------------
        public bool PrepareBait() { return EnsureBait(); }

        // Новый «бросок кубика» для подставки: какая рыба придёт к точке (x, z) и через сколько секунд (по текущим снастям)
        public StandCast RollForStand(float x, float z)
        {
            var oldT = target; var oldG = groundbaitActive; var oldR = hookRisk;
            target = new Vector3(x, WorldBuilder.WaterLevel, z); groundbaitActive = false;
            float w, l; var f = PickFish(out w, out l);
            var c = new StandCast { x = x, z = z };
            if (f != null)
            {
                c.fishId = f.id; c.weight = w; c.length = l;
                c.waitLeft = Random.Range(10f, 30f) / Efficiency() * (GameData.Likes(f, Bait) ? 0.7f : 1.4f);
            }
            else c.waitLeft = 30f;
            target = oldT; groundbaitActive = oldG; hookRisk = oldR;
            return c;
        }

        // Удочка с наживкой в воде (ожидание) переходит на подставку; руки свободны
        public bool DetachToStand(out StandCast c)
        {
            c = null;
            if (state != FState.Ожидание) return false;
            c = new StandCast
            {
                x = bobberPos.x, z = bobberPos.z,
                fishId = (!noFishHere && hooked != null) ? hooked.id : "",
                weight = hookedWeight, length = hookedLength, waitLeft = Mathf.Max(1f, waitTimer)
            };
            StopFishing();
            return true;
        }

        // Игрок берёт удочку с подставки: если рыба клюёт — сразу окно подсечки, иначе ожидание дальше
        public void TakeFromStand(StandCast c, bool biting)
        {
            if (state != FState.Нет || player == null || cam == null) return;
            var f = string.IsNullOrEmpty(c.fishId) ? null : GameData.GetFish(c.fishId);
            DetectStyle(); seriesLeft = 0; seriesDone = false;
            hooked = f; hookedWeight = c.weight; hookedLength = c.length; noFishHere = f == null;
            hookRisk = f != null && c.weight > HookMax;
            target = new Vector3(c.x, WorldBuilder.WaterLevel, c.z); bobberPos = target;
            player.fishingPose = true; cam.fishingView = true;
            bobber.gameObject.SetActive(true); line.enabled = true;
            bobber.position = new Vector3(c.x, WorldBuilder.WaterLevel + 0.03f, c.z);
            if (biting && f != null)
            {
                biteTimer = 3.5f; biteWindowLeft = biteTimer;
                AudioManager.I?.Bite();
                SetState(FState.Поклёвка);
                DoNibble(1.4f);
                Msg("Клюёт! Быстро нажмите «Подсечка»!");
            }
            else
            {
                waitTimer = Mathf.Max(1f, c.waitLeft); nibbleTimer = 2f;
                SetState(FState.Ожидание);
                Msg("Удочка в руках. Ожидайте поклёвку…");
            }
        }

        // ---------------- ОЖИДАНИЕ И ПОКЛЁВКА ----------------
        float Efficiency()
        {
            float eff = Bait.power * Float_.power * 0.6f + 0.4f;
            eff *= 0.6f + 0.4f * Line_.stat2;          // тонкая леска менее заметна
            eff *= 1f + Game.SkillPct(Game.SkillIndexFor(Game.S.rig, Game.S.bait)) / 100f;   // навык текущего вида ловли
            if (groundbaitActive) { var gbd = GameData.GetItem(Game.S.groundbaitId); float gp = gbd != null && gbd.power > 1f ? gbd.power : 1.35f; eff *= 1f + (gp - 1f) * (1f + Game.CookPct() / 100f); }  // прикормка
            return Mathf.Max(0.2f, eff);
        }

        void BeginWaiting()
        {
            DetectStyle(); seriesLeft = 0; seriesDone = false;
            hooked = PickFish(out hookedWeight, out hookedLength);
            noFishHere = hooked == null || (zone != null && zone.bite_mult <= 0f);
            if (noFishHere) { waitTimer = 18f; Msg("Пока тихо. Рыба не клюёт — подождите или смените место и наживку."); }
            else
            {
                bool pref = GameData.Likes(hooked, Bait);
                waitTimer = Random.Range(5f, 13f) / Efficiency() * (pref ? 0.7f : 1.4f);
                if (zone != null) { waitTimer /= Mathf.Max(0.2f, zone.bite_mult); if (MapZoneSync.LikesBait(zone, Game.S.bait)) waitTimer *= 0.8f; }
                Msg("Ожидайте поклёвку…");
            }
            nibbleTimer = Random.Range(2f, 4f);
            SetState(FState.Ожидание);
        }

        FishDef PickFish(out float w, out float len)
        {
            w = 0; len = 0;
            float depth = -WorldBuilder.H(target.x, target.z);
            float depthEff = Mathf.Min(depth, SinkReach);   // грузило определяет, докуда дойдёт наживка
            float hookMax = HookMax;
            zone = MapZoneSync.Find(target.x, target.z, depth);
            bool lure = Bait.cat == ItemCategory.Приманки;
            var cands = new List<FishDef>(); var wts = new List<float>(); float sum = 0f;
            foreach (var f in GameData.Fish)
            {
                float k = f.spawnWeight;
                if (depthEff < f.depthMin - 1.2f || depthEff > f.depthMax + 1.5f) k *= 0.08f;
                if (depth < f.depthMin - 1.2f) k *= 0.5f;            // слишком мелко для этого вида
                bool likes = GameData.Likes(f, Bait);
                k *= likes ? 3.2f : 0.35f;
                if (groundbaitActive) { var gbd = GameData.GetItem(Game.S.groundbaitId); if (gbd != null && gbd.targets != null && System.Array.IndexOf(gbd.targets, f.id) >= 0) k *= 1.6f; }
                if (lure && Rig.id != "rig_spin") k *= 0.15f;
                if (!lure && Rig.id == "rig_spin") k *= 0.3f;
                if (Rig.id == "rig_bottom") k *= f.depthMin >= 2.5f ? 1.5f : 0.5f;
                if (Rig.id == "rig_float") k *= f.depthMax <= 5.5f ? 1.3f : 0.4f;
                if (f.minW > hookMax * 1.5f) k *= 0.05f;             // крючок слишком мелкий для такой рыбы
                if (f.maxW < 1f && Hook.power > 1.1f) k *= 0.5f;     // крупный крючок для мелочи
                if (f.rarity == Rarity.Легендарная && Game.S.level < 3) k *= 0.3f;
                if (f.rarity != Rarity.Обычная) k *= 1f + Mathf.Min(0.6f, Game.S.level * 0.04f);
                if (zone != null)
                {
                    k *= MapZoneSync.FishWeight(zone, f);
                    if (f.rarity != Rarity.Обычная) k *= zone.rare_mult;
                }
                if (k <= 0.0001f) continue;
                cands.Add(f); wts.Add(k); sum += k;
            }
            if (cands.Count == 0 || sum < (groundbaitActive ? 0.05f : 0.2f)) return null;
            float r = Random.value * sum, acc = 0f;
            FishDef pick = cands[cands.Count - 1];
            for (int i = 0; i < cands.Count; i++) { acc += wts[i]; if (r <= acc) { pick = cands[i]; break; } }
            float u = Mathf.Pow(Random.value, 2.6f);
            float wt = Mathf.Lerp(pick.minW, pick.maxW, u);
            wt = Mathf.Min(wt, Mathf.Max(pick.minW, hookMax));       // мелкий крючок не вытащит гиганта
            float uu = pick.maxW > pick.minW ? Mathf.Clamp01((wt - pick.minW) / (pick.maxW - pick.minW)) : 0f;
            w = wt;
            len = Mathf.Lerp(pick.minL, pick.maxL, Mathf.Pow(uu, 0.4f));
            hookRisk = wt > hookMax;
            return pick;
        }

        public void SetHook()
        {
            if (state != FState.Поклёвка) return;
            StartFight();
        }

        // ---------------- ВЫВАЖИВАНИЕ ----------------
        void StartFight()
        {
            var f = hooked;
            if (f == null) { SetState(FState.Ожидание); return; }
            float rodPow = Rod.power, linePow = Line_.power;
            fishForce = Mathf.Clamp(hookedWeight * (0.35f + 0.4f * f.resistance), 0.2f, 400f);
            strength = Mathf.Min(linePow, rodPow * 1.15f);
            startDist = Mathf.Max(4f, Vector3.Distance(player.transform.position, bobberPos));
            dist = startDist;
            tension = 0.35f; stamina = 1f; overTension = 0f; idleTimer = 0f;
            pullDir = Random.value < 0.5f ? -1 : 1; dirTimer = Random.Range(1.5f, 3f); burstTimer = Random.Range(0.8f, 2f);
            pullBurst = 0f; reeling = false; fishAngle = 0f;
            liftReady = false; lifting = false; liftT = 0f; liftH = 0f; liftWait = 0f;
            DestroyFishVis();
            fishVis = FishOnHook.Spawn(f, hookedLength / 100f);
            slipRisk = 0f; lastTension = tension; slipWarned = false;
            Bite().Hook(hookedWeight);   // резкий загиб при подсечке, дальше рывки по весу рыбы
            SetState(FState.Вываживание);
            Msg("Рыба на крючке! Удерживайте палец внизу экрана, чтобы подматывать.");
            AudioManager.I?.Splash();
        }

        public void SetReeling(bool on) { reeling = on && state == FState.Вываживание; }

        void UpdateFight()
        {
            var f = hooked;
            if (f == null) { SetState(FState.Готов); return; }
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (lifting) { UpdateLift(dt); return; }

            var bh = FishBehaviour.For(f.id);
            dirTimer -= dt;
            if (dirTimer <= 0f)
            {
                pullDir = Random.value < 0.5f ? -1 : 1;
                dirTimer = Random.Range(1.2f, 3.5f) / (0.6f + f.aggression);
                if (Random.value < 0.5f * f.aggression) burstTimer = 0.2f;
            }
            burstTimer -= dt;
            if (burstTimer <= 0f)
            {
                pullBurst = Mathf.Min(1.5f, Random.Range(0.55f, 1f) * (0.5f + 0.5f * stamina) * Mathf.Min(1.2f, 0.6f + f.resistance * 0.4f) * bh.burstPower);
                burstTimer = Random.Range(1.4f, 3.6f) / ((0.5f + f.aggression) * bh.burstFreq);
                if (Random.value < 0.25f) pullDir = -pullDir;
            }
            pullBurst = Mathf.MoveTowards(pullBurst, 0.12f + 0.2f * stamina, dt * 0.7f);

            float ratio = Mathf.Clamp(fishForce / Mathf.Max(0.5f, strength), 0.15f, 2.4f);
            float counter = Mathf.Clamp(Inp.Move.x * -pullDir, -1f, 1f);
            float brake = Reel.stat2;
            float spike = pullBurst * (0.35f + 0.5f * Mathf.Min(1.5f, ratio)) * (1f - 0.35f * counter) * (1f - 0.4f * brake);
            float baseT = reeling ? 0.5f : 0.1f;
            float targetT = Mathf.Clamp(baseT + spike, 0f, 1.5f);
            tension = Mathf.Lerp(tension, targetT, 1f - Mathf.Exp(-5f * dt));

            if (reeling)
            {
                float speed = 1.3f * Reel.power * (1f - 0.65f * pullBurst) * (0.35f + 0.65f * (1f - stamina * 0.7f));
                speed *= 1f + 0.25f * counter;
                dist -= Mathf.Max(0f, speed) * dt;
                idleTimer = Mathf.Max(0f, idleTimer - dt * 2f);
            }
            else { dist += pullBurst * 1.6f * dt * (0.5f + f.resistance * 0.3f); idleTimer += dt; }

            bool good = tension > 0.25f && tension < 0.8f;
            float drain = (reeling && good ? 0.11f : 0.015f) / (0.6f + f.resistance * 0.6f) + pullBurst * 0.03f;
            stamina = Mathf.Clamp01(stamina - drain * dt);

            // срыв с крючка: пока рыба сильна, резкое или слишком сильное натяжение вырывает крючок из губы
            float jerkRate = Mathf.Max(0f, (tension - lastTension) / dt); lastTension = tension;
            if (stamina > 0.45f && tension > 0.8f)
                slipRisk += dt * bh.slip * (0.25f + 0.5f * Mathf.Clamp01(jerkRate / 3f)) * (0.4f + stamina) / Mathf.Max(0.7f, Hook.power);
            else slipRisk = Mathf.Max(0f, slipRisk - dt * 0.5f);
            if (slipRisk > 0.55f && !slipWarned) { slipWarned = true; Msg("Крючок вот-вот выскочит — ослабьте натяжение!"); }
            if (slipRisk < 0.2f) slipWarned = false;
            if (slipRisk >= 1f) { LoseFish("Рыба сорвалась с крючка: вы тянули слишком резко, пока она ещё сильна."); return; }

            if (tension > 1.0f) overTension += dt; else overTension = Mathf.Max(0f, overTension - dt * 0.6f);
            float breakLimit = 0.7f + 0.4f / Mathf.Max(0.6f, ratio);
            if (overTension > breakLimit) { LoseFish("Леска оборвалась! Ослабляйте натяжение, когда рыба рвёт."); return; }
            if (idleTimer > 7f) { LoseFish("Вы долго не тянули — рыба сошла."); return; }
            if (dist > startDist + 25f) { LoseFish("Рыба ушла слишком далеко."); return; }

            fishAngle = Mathf.MoveTowards(fishAngle, pullDir * 40f * Mathf.Clamp01(pullBurst + 0.3f), dt * 60f);
            var fwd = Quaternion.Euler(0, cam.yaw + fishAngle, 0) * Vector3.forward;
            bobberPos = player.transform.position + fwd * Mathf.Max(dist, 0.5f);
            bobberPos.y = WorldBuilder.WaterLevel;
            player.fightShake = Mathf.Clamp01(tension);
            if (fishVis != null) fishVis.Tick(bobberPos, player.transform.position, stamina, pullBurst);
            AudioManager.I?.Reel(reeling, 0.8f + tension * 0.7f);

            if (!lifting && dist < landingDistance) dist = landingDistance;   // ближе не подматываем: дальше рыбу поднимают из воды
            if (!liftReady && dist <= landingDistance + 0.01f) { liftReady = true; liftWait = 0f; Vibrate(1); }
            if (liftReady)
            {
                liftWait += dt; idleTimer = 0f;
                Bite().extraBend = 0.8f;
                if (LiftGesture() || liftWait > 6f)   // свайп вверх; через 6 с поднимется само, чтобы не зависнуть
                {
                    lifting = true; liftT = 0f; reeling = false;
                    AudioManager.I?.Splash(); Vibrate(1);
                }
            }
        }

        // Финальная фаза: удилище вверх, поплавок и рыба выходят из воды, рыба подтягивается к берегу
        void UpdateLift(float dt)
        {
            liftT = Mathf.Clamp01(liftT + dt / 1.2f);
            liftH = Mathf.Sin(liftT * Mathf.PI * 0.5f) * 1.3f;
            dist = Mathf.Lerp(landingDistance, 2.2f, liftT);
            Bite().extraBend = 1f;
            var fwd = Quaternion.Euler(0, cam.yaw, 0) * Vector3.forward;
            bobberPos = player.transform.position + fwd * Mathf.Max(dist, 0.5f);
            bobberPos.y = WorldBuilder.WaterLevel;
            if (fishVis != null) { fishVis.Tick(bobberPos, player.transform.position, 0.2f, 0.4f); fishVis.transform.position += Vector3.up * liftH; }
            if (liftT >= 1f) TryLand();
        }

        void TryLand()
        {
                if (hookRisk && Random.value < 0.5f) { LoseFish("Крючок слишком мелкий — он разогнулся, рыба ушла."); return; }
                float landChance = 1f;
                if (stamina > 0.55f) landChance = 0.55f + (Game.Owns("misc_net") ? 0.25f : 0f);
                if (Random.value > landChance) { LoseFish("Рыба сорвалась у самого берега!"); return; }
                Landed();
        }

        static bool swipeStarted; static float swipeY;
        bool LiftGesture()
        {
            if (Input.GetMouseButtonDown(0)) { swipeStarted = true; swipeY = Input.mousePosition.y; }
            if (!Input.GetMouseButton(0)) swipeStarted = false;
            if (swipeStarted && Input.mousePosition.y - swipeY > Screen.height * 0.12f) { swipeStarted = false; return true; }
            return false;
        }

        void Vibrate(int times)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Haptics.Vibrate(times > 1 ? 130 : 60);
            if (times > 1) Invoke(nameof(VibOnce), 0.3f);
#endif
        }
        void VibOnce() { Haptics.Vibrate(130); }

        void LoseFish(string why)
        {
            reeling = false; liftReady = false; lifting = false; liftH = 0f;
            AudioManager.I?.Reel(false); AudioManager.I?.Fail();
            HideTackle();
            if (player != null) player.fightShake = 0f;
            hooked = null;
            SetState(FState.Готов);
            Msg(why);
        }

        void Landed()
        {
            if (state != FState.Вываживание || hooked == null) return;
            reeling = false; liftReady = false; lifting = false; liftH = 0f;
            var f = hooked; hooked = null;
            SetState(FState.Итог);                  // сразу уходим из состояния боя — повторных наград не будет
            AudioManager.I?.Reel(false); AudioManager.I?.Catch();
            var r = new CatchResult { fish = f, weight = hookedWeight, length = hookedLength };
            bool newRec;
            r.firstTime = Game.RecordCatch(f, hookedWeight, hookedLength, out newRec);
            r.record = newRec;
            r.value = Game.SellValue(f.id, hookedWeight);
            r.xp = Mathf.RoundToInt(f.xp * (0.6f + 0.4f * hookedWeight / Mathf.Max(0.1f, f.maxW)) * (r.firstTime ? 2f : 1f)) + 3;
            r.levelUp = Game.AddXp(r.xp);
            if (r.levelUp) AudioManager.I?.LevelUp();
            Game.Save(); Game.Notify();
            lastResult = r; resolved = false;
            HideTackle();
            if (player != null) player.fightShake = 0f;
            ShowHeldFish(f, hookedLength / 100f);
            if (OnCatch != null) OnCatch(r);
        }

        void ShowHeldFish(FishDef f, float lenM)
        {
            ClearHeldFish();
            heldFish = FishModel.Build(f, Mathf.Clamp(lenM, 0.15f, 2.4f));
            heldFish.transform.SetParent(player.transform, false);
            heldFish.transform.localPosition = new Vector3(0.15f, 1.2f, 0.7f);
            heldFish.transform.localRotation = Quaternion.Euler(75f, 90f, 0f);
        }

        void ClearHeldFish() { if (heldFish != null) Destroy(heldFish); heldFish = null; }

        // Один улов — одно решение: после него lastResult помечен обработанным
        void ResolveCatch(bool sell)
        {
            if (lastResult == null || resolved) return;
            resolved = true;
            if (sell)
            {
                Game.AddMoney(lastResult.value); Game.Save(); Game.Notify();
                Msg("Рыба продана: +" + lastResult.value + " серебра");
            }
            else Msg("Вы отпустили рыбу. Она уплыла.");
            lastResult = null;
        }

        public void SellCatch()
        {
            if (state != FState.Итог) return;
            ResolveCatch(true); ClearHeldFish(); SetState(FState.Готов);
        }

        // Оставить рыбу в садке: потом её можно продать на рынке или сдать в кафе
        public void KeepCatch()
        {
            if (state != FState.Итог) return;
            if (lastResult != null && !resolved)
            {
                resolved = true;
                if (Game.AddToBag(lastResult.fish.id, lastResult.weight)) Msg("Рыба в садке: " + lastResult.fish.name + ". Продайте её на рынке.");
                else { Game.AddMoney(lastResult.value); Msg("Садок полон. Рыба продана: +" + lastResult.value + " серебра"); }
                Game.Save(); Game.Notify();
                lastResult = null;
            }
            ClearHeldFish(); SetState(FState.Готов);
        }

        public void ReleaseCatch()
        {
            if (state != FState.Итог) return;
            ResolveCatch(false); ClearHeldFish(); SetState(FState.Готов);
        }

        // ---------------- ОБНОВЛЕНИЕ ----------------
        void Update()
        {
            if (state == FState.Нет || player == null || cam == null) return;
            if (state == FState.Замах) power = Mathf.PingPong(Time.time * 0.9f, 1f);
            if (state == FState.Готов || state == FState.Замах) player.FaceYaw(cam.yaw);
            if ((state == FState.Ожидание || state == FState.Поклёвка) && bobber != null &&
                Vector3.Distance(player.transform.position, bobberPos) > 45f)
            {
                Msg("Вы ушли слишком далеко от снасти — леска смотана.");
                StopFishing();
                return;
            }
            if (state == FState.Ожидание) UpdateWaiting();
            else if (state == FState.Поклёвка) UpdateBite();
            else if (state == FState.Вываживание) UpdateFight();

            if (bobber != null && bobber.gameObject.activeSelf)
            {
                if (state == FState.Ожидание || state == FState.Поклёвка || state == FState.Вываживание)
                {
                    float bob = Mathf.Sin(Time.time * 1.7f) * 0.012f;
                    float dip = 0f;
                    if (state == FState.Поклёвка) { float k = biteKind == BiteKind.Лёгкая ? 0.6f : (biteKind == BiteKind.Средняя ? 1f : 1.8f); dip = (-0.09f - Mathf.Abs(Mathf.Sin(Time.time * 11f)) * 0.04f) * k; }
                    if (state == FState.Вываживание) { dip = -0.03f; bob += Mathf.Sin(Time.time * 14f) * 0.02f * pullBurst; }
                    bobber.position = new Vector3(bobberPos.x, WorldBuilder.WaterLevel + 0.03f + bob + dip + liftH, bobberPos.z);
                }
                DrawLine();
            }
        }

        void UpdateWaiting()
        {
            waitTimer -= Time.deltaTime;
            nibbleTimer -= Time.deltaTime;
            if (nibbleTimer <= 0f && waitTimer > 1.5f && !noFishHere)
            {
                nibbleTimer = Random.Range(2.5f, 6f);
                bobberPos += new Vector3(Random.Range(-0.06f, 0.06f), 0, Random.Range(-0.06f, 0.06f));
                DoNibble(0.5f);   // лёгкий клевок виден на вершинке
            }
            // серия лёгких клевков за несколько секунд до настоящей поклёвки: 2–4 штуки, каждый чуть сильнее
            if (!noFishHere && Style != FishingStyle.Spinning && !seriesDone && waitTimer < 6f && waitTimer > 2.5f)
            {
                seriesDone = true; seriesLeft = Random.Range(2, 5); seriesT = 0.2f;
            }
            if (seriesLeft > 0)
            {
                seriesT -= Time.deltaTime;
                if (seriesT <= 0f)
                {
                    DoNibble(0.45f + 0.2f * (4 - seriesLeft));
                    seriesLeft--; seriesT = Random.Range(0.5f, 1.3f);
                }
            }
            if (waitTimer > 0f) return;
            if (noFishHere)
            {
                // рыба не нашлась — через время пробуем снова (рыба могла подойти)
                hooked = PickFish(out hookedWeight, out hookedLength);
                noFishHere = hooked == null || (zone != null && zone.bite_mult <= 0f);
                waitTimer = noFishHere ? 18f : Random.Range(3f, 8f) / Efficiency() / (zone != null ? Mathf.Max(0.2f, zone.bite_mult) : 1f);
                return;
            }
            biteTimer = 1.3f + 0.45f * Float_.power;
            biteWindowLeft = biteTimer;
            float wr = hooked != null ? hookedWeight / Mathf.Max(0.1f, hooked.maxW) : 0.3f;
            biteKind = wr < 0.25f ? BiteKind.Лёгкая : (wr < 0.6f ? BiteKind.Средняя : BiteKind.Тяжёлая);
            AudioManager.I?.Bite();
            if (biteKind == BiteKind.Тяжёлая) Vibrate(2); else Haptics.Vibrate(biteKind == BiteKind.Лёгкая ? 35 : 70);   // сила вибрации зависит от типа поклёвки
            SetState(FState.Поклёвка);
            DoNibble(biteKind == BiteKind.Лёгкая ? 0.9f : (biteKind == BiteKind.Средняя ? 1.6f : 2.6f));
            Msg("Клюёт! Быстро нажмите «Подсечка»!");
        }

        void UpdateBite()
        {
            biteTimer -= Time.deltaTime; biteWindowLeft = biteTimer;
            if (Random.value < 2.5f * Time.deltaTime) DoNibble(0.8f);   // пока можно подсекать, вершинка подрагивает
            if (biteTimer > 0f) return;
            // поклёвка пропущена: наживка НЕ списывается повторно, ловля продолжается
            AudioManager.I?.Fail();
            hooked = null;
            BeginWaiting();
            Msg("Вы упустили поклёвку. Рыба ушла, но снасть осталась в воде.");
        }

        // Вытащить снасть без добычи (наживка за этот заброс уже потрачена)
        public void Reclaim()
        {
            if (state != FState.Ожидание && state != FState.Поклёвка) return;
            HideTackle(); hooked = null;
            SetState(FState.Готов);
            Msg("Снасть вытащена.");
        }

        void DrawLine()
        {
            if (line == null || !line.enabled || player == null || player.model == null) return;
            var a = player.model.rodTip.position; var b = bobber.position + Vector3.up * 0.1f;
            float sag = state == FState.Вываживание ? 0.03f + (1f - Mathf.Clamp01(tension)) * 0.35f : 0.4f;
            if (state == FState.Заброс) sag = 0.1f;
            int n = line.positionCount;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                var p = Vector3.Lerp(a, b, t);
                p.y -= Mathf.Sin(t * Mathf.PI) * sag;
                line.SetPosition(i, p);
            }
        }

        public string HintForState()
        {
            switch (state)
            {
                case FState.Готов: return "Свайпом выберите направление, удерживайте «Заброс»";
                case FState.Замах: return "Отпустите кнопку для заброса";
                case FState.Ожидание: return "Ожидание поклёвки…";
                case FState.Поклёвка: return "КЛЮЁТ! Нажмите «Подсечка»";
                case FState.Вываживание: return liftReady && !lifting ? "Поднимите удилище — проведите пальцем вверх" : "";
                default: return "";
            }
        }
    }
}
