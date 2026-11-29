using UnityEngine;

/// <summary>
/// Анимация пойманной рыбы: тело изгибается волной, рыба барахтается,
/// иногда выпрыгивает из воды и плещется. Работает с моделями из fish_models
/// (нос смотрит в +Z), скелет не нужен — вершины мешей деформируются в коде.
///
/// Как использовать:
///  1. Повесьте скрипт на корень префаба рыбы; модель (с MeshFilter) должна быть дочерним объектом -
///     тогда корнем можно свободно двигать (леска тянет рыбу), а тряска и прыжок идут на модели.
///  2. Задайте waterLevel (мировая высота воды) или вызывайте SetWaterLevel().
///  3. При поклёвке:  fish.SetHooked(true);   когда рыба поймана/сорвалась: fish.SetHooked(false);
///  4. Силу борьбы можно менять на лету: fish.fightStrength = 0..2 (например, от усталости рыбы).
/// </summary>
public class FishFight : MonoBehaviour
{
    public enum State { Idle, Calm, Struggle, Jump }

    [Header("Вода")]
    public float waterLevel = 0f;                 // мировая высота поверхности воды
    public ParticleSystem splashPrefab;           // свой эффект брызг (необязательно)
    public AudioClip splashSfx;                   // звук плеска (необязательно)
    [Range(0, 1)] public float sfxVolume = 0.8f;

    [Header("Поведение")]
    public bool hooked = false;
    [Range(0f, 2f)] public float fightStrength = 1f;   // 0 - вялая, 1 - обычная, 2 - бешеная
    public Vector2 calmTime = new Vector2(0.5f, 1.3f);
    public Vector2 struggleTime = new Vector2(0.9f, 2.4f);
    [Range(0f, 1f)] public float jumpChance = 0.35f;   // шанс выпрыгнуть после барахтанья
    public float splashAtSurfaceInterval = 0.45f;      // как часто плещет у поверхности при борьбе

    [Header("Тело")]
    public float calmAmplitude = 0.035f;     // доли длины рыбы
    public float struggleAmplitude = 0.13f;
    public float calmFrequency = 2.2f;       // колебаний в секунду
    public float struggleFrequency = 6.5f;
    public float waveLengths = 1.0f;         // сколько волн укладывается вдоль тела
    public bool recalcNormals = true;        // пересчитывать нормали, чтобы свет не «врал» на изгибе
    [Range(1, 6)] public int normalsEveryNFrames = 3;

    // ---------- внутреннее ----------
    MeshFilter[] filters;
    Mesh[] meshes;
    Vector3[][] orig;
    Vector3[][] work;
    Vector3[][] origNormals;
    int frameCount;
    float zMin, zMax, length;
    float worldLength;   // длина рыбы в метрах (с учётом масштаба модели)
    [Header("Модель")]
    public Transform visualRoot;                  // дочерний объект с мешем рыбы; если пусто - первый ребёнок (или сам объект)
    Transform visual;
    Vector3 baseLocalPos;
    Quaternion baseLocalRot;

    State state = State.Idle;
    float stateTimer;
    float phase, amp, freq, bend, bendTarget, arch, archTarget;
    float bendTimer, splashTimer;
    float yawShake, rollShake;

    // прыжок
    float jumpVel, jumpY;
    bool wasAboveWater;
    const float G = 9.81f;

    ParticleSystem builtinSplash;

    void Awake()
    {
        visual = visualRoot != null ? visualRoot : (transform.childCount > 0 ? transform.GetChild(0) : transform);
        baseLocalPos = visual.localPosition;
        baseLocalRot = visual.localRotation;

        filters = visual.GetComponentsInChildren<MeshFilter>();
        foreach (var f in filters)
        {
            if (f.sharedMesh != null && !f.sharedMesh.isReadable)
            {
                Debug.LogError("FishFight: у меша '" + f.sharedMesh.name + "' выключен Read/Write. " +
                               "Включите галочку Read/Write в настройках импорта модели (Inspector -> Model), иначе рыба не будет изгибаться.", f);
                enabled = false;
                return;
            }
        }
        meshes = new Mesh[filters.Length];
        orig = new Vector3[filters.Length][];
        work = new Vector3[filters.Length][];
        origNormals = new Vector3[filters.Length][];

        zMin = float.MaxValue; zMax = float.MinValue;
        for (int i = 0; i < filters.Length; i++)
        {
            meshes[i] = filters[i].mesh;      // копия меша, оригинал не портим
            meshes[i].MarkDynamic();
            orig[i] = meshes[i].vertices;
            origNormals[i] = meshes[i].normals;
            work[i] = new Vector3[orig[i].Length];
            foreach (var v in orig[i])
            {
                // переводим в локальное пространство корня, чтобы длина считалась правильно
                Vector3 p = filters[i].transform == visual ? v : visual.InverseTransformPoint(filters[i].transform.TransformPoint(v));
                zMin = Mathf.Min(zMin, p.z); zMax = Mathf.Max(zMax, p.z);
            }
        }
        length = Mathf.Max(0.01f, zMax - zMin);
        worldLength = length * Mathf.Abs(visual.localScale.z);
        CreateBuiltinSplash();
        SetHooked(hooked);
    }

    public void SetWaterLevel(float y) { waterLevel = y; }

    public void SetHooked(bool value)
    {
        hooked = value;
        if (hooked) EnterState(State.Struggle);
        else EnterState(State.Idle);
    }

    void EnterState(State s)
    {
        state = s;
        switch (s)
        {
            case State.Idle:
                stateTimer = 0; break;
            case State.Calm:
                stateTimer = Random.Range(calmTime.x, calmTime.y); break;
            case State.Struggle:
                stateTimer = Random.Range(struggleTime.x, struggleTime.y);
                splashTimer = 0.1f; break;
            case State.Jump:
                float h = Mathf.Clamp(worldLength * 0.7f, 0.12f, 0.9f) * Mathf.Lerp(0.8f, 1.2f, Random.value);
                // если рыба глубже воды, добавляем глубину: она должна подняться до воды и ещё на высоту h
                float depth = Mathf.Max(0f, waterLevel - transform.position.y);
                jumpVel = Mathf.Sqrt(2f * G * (h + depth));
                jumpY = 0f;
                wasAboveWater = transform.position.y >= waterLevel;
                if (wasAboveWater) Splash(SurfacePoint(), 1.2f);
                break;
        }
    }

    Vector3 SurfacePoint()
    {
        Vector3 p = transform.position;
        p.y = waterLevel;
        return p;
    }

    void Update()
    {
        float dt = Time.deltaTime;

        // ----- конечный автомат -----
        float targetAmp = 0, targetFreq = calmFrequency, yawAmp = 0, rollAmp = 0, jitter = 0;
        archTarget = 0;

        switch (state)
        {
            case State.Idle:
                targetAmp = 0; break;

            case State.Calm:
                targetAmp = calmAmplitude * Mathf.Max(0.3f, fightStrength);
                targetFreq = calmFrequency;
                yawAmp = 4f;
                stateTimer -= dt;
                if (stateTimer <= 0) EnterState(State.Struggle);
                break;

            case State.Struggle:
                targetAmp = struggleAmplitude * fightStrength;
                targetFreq = struggleFrequency * Mathf.Lerp(0.7f, 1.2f, Mathf.Clamp01(fightStrength / 2f));
                yawAmp = 22f * fightStrength;
                rollAmp = 25f * fightStrength;
                jitter = 0.02f * fightStrength * worldLength;

                // резкая смена изгиба вбок (рыба «дёргается»)
                bendTimer -= dt;
                if (bendTimer <= 0)
                {
                    bendTimer = Random.Range(0.12f, 0.35f);
                    bendTarget = Random.Range(-0.18f, 0.18f) * fightStrength;
                }

                // плеск у поверхности
                splashTimer -= dt;
                if (splashTimer <= 0 && fightStrength > 0.2f)
                {
                    splashTimer = splashAtSurfaceInterval * Random.Range(0.6f, 1.4f);
                    if (Mathf.Abs(transform.position.y - waterLevel) < worldLength * 0.6f)
                        Splash(SurfacePoint() + Random.insideUnitSphere * worldLength * 0.2f, 0.5f);
                }

                stateTimer -= dt;
                if (stateTimer <= 0)
                {
                    if (hooked && Random.value < jumpChance * Mathf.Clamp01(fightStrength)) EnterState(State.Jump);
                    else EnterState(Random.value < 0.5f ? State.Calm : State.Struggle);
                }
                break;

            case State.Jump:
                targetAmp = struggleAmplitude * 1.2f * fightStrength;
                targetFreq = struggleFrequency * 1.3f;
                yawAmp = 10f; rollAmp = 40f;
                archTarget = 0.12f;                       // выгибается дугой в воздухе
                bendTarget = 0;

                jumpVel -= G * dt;
                jumpY += jumpVel * dt;
                bool above = transform.position.y + jumpY >= waterLevel;
                if (above != wasAboveWater)               // пересекли поверхность: выход или падение
                {
                    wasAboveWater = above;
                    Splash(SurfacePoint(), above ? 1.2f : 2f);
                }
                if (jumpY <= 0f && jumpVel < 0f)          // вернулась на исходную высоту
                {
                    jumpY = 0f;
                    EnterState(State.Struggle);
                }
                break;
        }

        // ----- плавное изменение параметров -----
        amp = Mathf.Lerp(amp, targetAmp, 1f - Mathf.Exp(-8f * dt));
        freq = Mathf.Lerp(freq, targetFreq, 1f - Mathf.Exp(-6f * dt));
        if (state != State.Struggle) bendTarget = Mathf.Lerp(bendTarget, 0, 1f - Mathf.Exp(-4f * dt));
        bend = Mathf.Lerp(bend, bendTarget, 1f - Mathf.Exp(-14f * dt));
        arch = Mathf.Lerp(arch, archTarget, 1f - Mathf.Exp(-10f * dt));
        phase += dt * freq * Mathf.PI * 2f;

        // ----- движение всей рыбы (тряска, прыжок) -----
        float n = Time.time;
        yawShake = (Mathf.PerlinNoise(n * 9f, 1.3f) - 0.5f) * 2f * yawAmp;
        rollShake = (Mathf.PerlinNoise(n * 7f, 5.7f) - 0.5f) * 2f * rollAmp;
        Vector3 off = new Vector3(
            (Mathf.PerlinNoise(n * 11f, 2.1f) - 0.5f) * 2f * jitter, 0,
            (Mathf.PerlinNoise(n * 10f, 8.4f) - 0.5f) * 2f * jitter);
        float jumpPitch = 0f;
        if (state == State.Jump) jumpPitch = Mathf.Clamp(-jumpVel * 12f, -50f, 50f); // нос вверх при взлёте, вниз при падении
        // применяем к локальной позе: базовая поза + тряска
        visual.localPosition = baseLocalPos + off + Vector3.up * (state == State.Jump ? jumpY : 0f);
        visual.localRotation = baseLocalRot * Quaternion.Euler(-jumpPitch, yawShake, rollShake);

        frameCount++;
        if (amp > 0.0005f || Mathf.Abs(bend) > 0.0005f || Mathf.Abs(arch) > 0.0005f) Deform();
        else if (meshes != null) ResetMesh();
    }

    // ---------- деформация тела ----------
    // t = 0 у носа, 1 у хвоста. Голова почти жёсткая, хвост качается сильнее всех.
    void Deform()
    {
        for (int m = 0; m < meshes.Length; m++)
        {
            var src = orig[m];
            var dst = work[m];
            Transform mt = filters[m].transform;
            bool same = mt == visual;
            for (int i = 0; i < src.Length; i++)
            {
                Vector3 v = src[i];
                // позиция вершины в пространстве корня (если меш лежит на ребёнке)
                Vector3 p = same ? v : visual.InverseTransformPoint(mt.TransformPoint(v));
                float t = Mathf.Clamp01((zMax - p.z) / length);

                float w = Mathf.Clamp01((t - 0.12f) / 0.88f);
                w = w * w;                                              // нарастание к хвосту
                float wave = Mathf.Sin(phase - t * Mathf.PI * 2f * waveLengths);
                float dx = amp * length * w * wave                      // бегущая волна
                         + bend * length * t * t;                       // общий изгиб-«С»
                float dy = arch * length * 4f * t * (1f - t) * 0.6f;    // дуга для прыжка

                p.x += dx;
                p.y += dy;
                dst[i] = same ? p : mt.InverseTransformPoint(visual.TransformPoint(p));
            }
            meshes[m].vertices = dst;
            meshes[m].RecalculateBounds();
            if (recalcNormals && frameCount % Mathf.Max(1, normalsEveryNFrames) == 0) meshes[m].RecalculateNormals();
        }
        needReset = true;
    }

    bool needReset;
    void ResetMesh()
    {
        if (!needReset) return;
        for (int m = 0; m < meshes.Length; m++)
        {
            meshes[m].vertices = orig[m];
            if (origNormals[m] != null && origNormals[m].Length == orig[m].Length) meshes[m].normals = origNormals[m];
            meshes[m].RecalculateBounds();
        }
        needReset = false;
    }

    // ---------- брызги ----------
    void CreateBuiltinSplash()
    {
        if (splashPrefab != null) return;
        var go = new GameObject("FishSplash_FX");
        go.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);   // конус вверх
        builtinSplash = go.AddComponent<ParticleSystem>();
        var main = builtinSplash.main;
        main.loop = false; main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3.0f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
        main.gravityModifier = 1.0f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = new Color(0.85f, 0.95f, 1f, 0.85f);
        var em = builtinSplash.emission; em.enabled = false;
        var sh = builtinSplash.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 38f; sh.radius = 0.12f;
        var col = builtinSplash.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                  new[] { new GradientAlphaKey(0.9f, 0), new GradientAlphaKey(0.0f, 1) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        // пробуем URP-шейдеры, затем старые; если ничего не нашли - используем стандартный материал частиц
        string[] shaderNames = {
            "Universal Render Pipeline/Particles/Unlit",
            "Universal Render Pipeline/Particles/Simple Lit",
            "Particles/Standard Unlit",
            "Legacy Shaders/Particles/Alpha Blended",
            "Sprites/Default"
        };
        Shader shader = null;
        foreach (var n in shaderNames) { shader = Shader.Find(n); if (shader != null) break; }
        if (shader != null) r.material = new Material(shader);
        else Debug.LogWarning("FishFight: не найден шейдер для брызг, задайте свой splashPrefab.");
    }

    void Splash(Vector3 pos, float power)
    {
        if (splashPrefab != null)
        {
            var fx = Instantiate(splashPrefab, pos, Quaternion.identity);
            fx.transform.localScale *= Mathf.Lerp(0.6f, 1.4f, power / 2f);
            fx.Play();
            Destroy(fx.gameObject, 3f);
        }
        else if (builtinSplash != null)
        {
            builtinSplash.transform.position = pos;
            builtinSplash.Emit(Mathf.RoundToInt(Mathf.Lerp(10, 40, power / 2f)));
        }
        if (splashSfx != null) AudioSource.PlayClipAtPoint(splashSfx, pos, sfxVolume * Mathf.Clamp01(0.4f + power / 2f));
    }

    void OnDestroy()
    {
        if (meshes == null) return;
        if (builtinSplash != null) Destroy(builtinSplash.gameObject);
        if (meshes != null) foreach (var m in meshes) if (m != null) Destroy(m);
    }
}
