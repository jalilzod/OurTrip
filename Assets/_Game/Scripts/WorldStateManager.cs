using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Shared world mood: time of day (Day / Sunset / Night) and rain.
/// Either player can change it; the host stores it and both phones see the same thing.
/// Changes blend smoothly (sun, colors, fog). The sky picture swaps instantly.
///
/// Setup: put this on an empty GameObject "WorldState" in the scene together with a NetworkObject.
/// Assign the Directional Light, the 3 presets (sky materials etc.) and the Rain particle system.
/// </summary>
public class WorldStateManager : NetworkBehaviour
{
    public enum TimeOfDay { Day = 0, Sunset = 1, Night = 2 }

    [Serializable]
    public class TimePreset
    {
        public string name = "Day";
        public Material skybox;
        [Tooltip("Rotation of the Directional Light (the sun or moon).")]
        public Vector3 sunRotation = new Vector3(50f, -30f, 0f);
        public Color sunColor = new Color(1f, 0.96f, 0.88f);
        public float sunIntensity = 1.2f;
        public Color fogColor = new Color(0.70f, 0.82f, 0.95f);
        [Tooltip("How bright the light from the sky is on everything (shadows side).")]
        public float ambientIntensity = 1f;
    }

    public static WorldStateManager Instance { get; private set; }

    /// <summary>Raised on every device when time or rain changes (used by music/sounds later).</summary>
    public event Action Changed;

    [SerializeField] Light sun;
    [SerializeField]
    TimePreset[] presets =
    {
        new TimePreset { name = "Day" },
        new TimePreset { name = "Sunset", sunRotation = new Vector3(8f, -60f, 0f),
            sunColor = new Color(1f, 0.55f, 0.30f), sunIntensity = 0.9f,
            fogColor = new Color(0.95f, 0.60f, 0.45f), ambientIntensity = 0.8f },
        new TimePreset { name = "Night", sunRotation = new Vector3(40f, 150f, 0f),
            sunColor = new Color(0.55f, 0.65f, 1f), sunIntensity = 0.25f,
            fogColor = new Color(0.08f, 0.10f, 0.18f), ambientIntensity = 0.4f },
    };

    [Header("Rain")]
    [SerializeField] ParticleSystem rain;
    [Tooltip("Rain clouds make the sun this much weaker (0.5 = half).")]
    [SerializeField] float rainLightMultiplier = 0.5f;
    [SerializeField] Color rainFogColor = new Color(0.50f, 0.55f, 0.60f);
    [Range(0f, 1f)][SerializeField] float rainFogBlend = 0.6f;
    [Tooltip("Rain spawns this high above the camera.")]
    [SerializeField] float rainHeight = 15f;

    [Header("Snow + winter")]
    [Tooltip("Snow particle system (like Rain, but slow soft flakes).")]
    [SerializeField] ParticleSystem snow;
    [SerializeField] float snowHeight = 12f;
    [SerializeField] Color snowFogColor = new Color(0.84f, 0.88f, 0.95f);
    [Range(0f, 1f)][SerializeField] float snowFogBlend = 0.5f;
    [Tooltip("In winter the sunlight is a bit cooler and bluer.")]
    [SerializeField] Color winterSunTint = new Color(0.86f, 0.93f, 1f);
    [SerializeField] Color winterFogColor = new Color(0.80f, 0.85f, 0.93f);
    [Range(0f, 1f)][SerializeField] float winterFogBlend = 0.3f;

    [Header("Blending")]
    [SerializeField] float transitionSeconds = 2f;

    readonly NetworkVariable<int> timeOfDay = new NetworkVariable<int>(0);
    readonly NetworkVariable<bool> raining = new NetworkVariable<bool>(false);
    readonly NetworkVariable<bool> snowing = new NetworkVariable<bool>(false);
    readonly NetworkVariable<bool> winter = new NetworkVariable<bool>(false);

    public TimeOfDay CurrentTime => (TimeOfDay)timeOfDay.Value;
    public bool IsRaining => raining.Value;
    public bool IsSnowing => snowing.Value;
    public bool IsWinter => winter.Value;

    // Current (blended) and target lighting values
    Quaternion curRot, tgtRot;
    Color curSunColor, tgtSunColor, curFog, tgtFog;
    float curIntensity, tgtIntensity, curAmbient, tgtAmbient;
    bool initialized;

    void Awake()
    {
        Instance = this;
    }

    void Start()
    {
        // Show the Day look already in the menu, before anyone connects.
        if (!IsSpawned) ApplyTargets(instant: true);
    }

    public override void OnNetworkSpawn()
    {
        timeOfDay.OnValueChanged += OnTimeChanged;
        raining.OnValueChanged += OnBoolChanged;
        snowing.OnValueChanged += OnBoolChanged;
        winter.OnValueChanged += OnBoolChanged;
        ApplyTargets(instant: true);
    }

    public override void OnNetworkDespawn()
    {
        timeOfDay.OnValueChanged -= OnTimeChanged;
        raining.OnValueChanged -= OnBoolChanged;
        snowing.OnValueChanged -= OnBoolChanged;
        winter.OnValueChanged -= OnBoolChanged;
    }

    void OnTimeChanged(int oldValue, int newValue) => ApplyTargets(instant: false);
    void OnBoolChanged(bool oldValue, bool newValue) => ApplyTargets(instant: false);

    // ---------- Requests from either player (sent to the host) ----------
    public void RequestTime(TimeOfDay t) { if (IsSpawned) SetTimeRpc((int)t); }
    public void RequestRain(bool on) { if (IsSpawned) SetRainRpc(on); }
    public void RequestSnow(bool on) { if (IsSpawned) SetSnowRpc(on); }
    public void RequestWinter(bool on) { if (IsSpawned) SetWinterRpc(on); }

    [Rpc(SendTo.Server)]
    void SetTimeRpc(int t) => timeOfDay.Value = Mathf.Clamp(t, 0, presets.Length - 1);

    [Rpc(SendTo.Server)]
    void SetRainRpc(bool on)
    {
        raining.Value = on;
        if (on) snowing.Value = false; // one kind of weather at a time
    }

    [Rpc(SendTo.Server)]
    void SetSnowRpc(bool on)
    {
        snowing.Value = on;
        if (on) { raining.Value = false; winter.Value = true; } // snow brings winter
    }

    [Rpc(SendTo.Server)]
    void SetWinterRpc(bool on)
    {
        winter.Value = on;
        if (!on) snowing.Value = false;
    }

    // ---------- Applying the look ----------
    void ApplyTargets(bool instant)
    {
        if (presets == null || presets.Length == 0) return;
        int timeIndex = timeOfDay.Value;
        bool isRaining = raining.Value, isSnowing = snowing.Value, isWinter = winter.Value;
        var p = presets[Mathf.Clamp(timeIndex, 0, presets.Length - 1)];

        if (p.skybox != null)
        {
            RenderSettings.skybox = p.skybox;
            DynamicGI.UpdateEnvironment(); // refresh sky lighting for the new sky
        }

        tgtRot = Quaternion.Euler(p.sunRotation);
        tgtSunColor = isWinter ? p.sunColor * winterSunTint : p.sunColor;
        tgtIntensity = p.sunIntensity * (isRaining ? rainLightMultiplier : isSnowing ? 0.75f : 1f);
        Color fog = p.fogColor;
        if (isWinter) fog = Color.Lerp(fog, winterFogColor * Mathf.Max(0.25f, p.ambientIntensity), winterFogBlend);
        if (isRaining) fog = Color.Lerp(fog, rainFogColor, rainFogBlend);
        if (isSnowing) fog = Color.Lerp(fog, snowFogColor * Mathf.Max(0.3f, p.ambientIntensity), snowFogBlend);
        tgtFog = fog;
        tgtAmbient = p.ambientIntensity * (isRaining ? 0.8f : 1f) * (isWinter ? 1.1f : 1f); // snow reflects light

        if (instant || !initialized)
        {
            curRot = tgtRot; curSunColor = tgtSunColor; curIntensity = tgtIntensity;
            curFog = tgtFog; curAmbient = tgtAmbient;
            initialized = true;
            PushToScene();
        }

        if (rain != null)
        {
            if (isRaining && !rain.isPlaying) rain.Play();
            else if (!isRaining && rain.isPlaying) rain.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
        if (snow != null)
        {
            if (isSnowing && !snow.isPlaying) snow.Play();
            else if (!isSnowing && snow.isPlaying) snow.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        Changed?.Invoke();
    }

    void Update()
    {
        if (!initialized) return;

        float k = transitionSeconds <= 0f ? 1f : 1f - Mathf.Exp(-4f * Time.deltaTime / transitionSeconds);
        curRot = Quaternion.Slerp(curRot, tgtRot, k);
        curSunColor = Color.Lerp(curSunColor, tgtSunColor, k);
        curIntensity = Mathf.Lerp(curIntensity, tgtIntensity, k);
        curFog = Color.Lerp(curFog, tgtFog, k);
        curAmbient = Mathf.Lerp(curAmbient, tgtAmbient, k);
        PushToScene();
    }

    void LateUpdate()
    {
        // Rain follows the camera so it's always raining around you, wherever you walk.
        if (rain != null && Camera.main != null)
            rain.transform.position = Camera.main.transform.position + Vector3.up * rainHeight;
        if (snow != null && Camera.main != null)
            snow.transform.position = Camera.main.transform.position + Vector3.up * snowHeight;
    }

    void PushToScene()
    {
        if (sun != null)
        {
            sun.transform.rotation = curRot;
            sun.color = curSunColor;
            sun.intensity = curIntensity;
        }
        RenderSettings.fogColor = curFog;
        RenderSettings.ambientIntensity = curAmbient;
    }

    // ---------- Temporary buttons (top-left). Replaced by designed UI later. ----------
    static readonly string[] TimeIcons = { "day", "sunset", "night" };

    void OnGUI()
    {
        if (PhotoMode.HideUI) return;
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsConnectedClient && !nm.IsServer) return;
        if (!UiTheme.MenuOpen) return;
        UiTheme.Begin();
        float u = UiTheme.U;

        bool open = UiTheme.OpenPanel == "world";
        if (UiTheme.RoundButton(UiTheme.MenuSlot(0), "world", open)) UiTheme.OpenPanel = open ? null : "world";
        if (!open) return;

        var p = UiTheme.MenuPanel(0, 290f, 276f);
        UiTheme.PanelBox(p);
        float x = p.x + 18f * u, w = p.width - 36f * u;

        GUI.Label(new Rect(x, p.y + 14f * u, w, 18f * u), Loc.T("TIME OF DAY"), UiTheme.Caption);
        float size = 64f * u, gap = (w - size * 3f) / 2f;
        for (int i = 0; i < presets.Length && i < 3; i++)
        {
            var r = new Rect(x + i * (size + gap), p.y + 36f * u, size, size);
            if (UiTheme.RoundButton(r, TimeIcons[i], timeOfDay.Value == i)) RequestTime((TimeOfDay)i);
        }

        float half = (w - 10f * u) * 0.5f;

        GUI.Label(new Rect(x, p.y + 112f * u, w, 18f * u), Loc.T("WEATHER"), UiTheme.Caption);
        if (UiTheme.PillButton(new Rect(x, p.y + 134f * u, half, 46f * u), Loc.T("Rain"), "rain",
                               raining.Value ? UiTheme.Kind.Active : UiTheme.Kind.Normal))
            RequestRain(!raining.Value);
        if (UiTheme.PillButton(new Rect(x + half + 10f * u, p.y + 134f * u, half, 46f * u), Loc.T("Snow"), "snow",
                               snowing.Value ? UiTheme.Kind.Active : UiTheme.Kind.Normal))
            RequestSnow(!snowing.Value);

        GUI.Label(new Rect(x, p.y + 192f * u, w, 18f * u), Loc.T("SEASON"), UiTheme.Caption);
        if (UiTheme.PillButton(new Rect(x, p.y + 214f * u, half, 46f * u), Loc.T("Summer"), "leaf",
                               !winter.Value ? UiTheme.Kind.Active : UiTheme.Kind.Normal))
            RequestWinter(false);
        if (UiTheme.PillButton(new Rect(x + half + 10f * u, p.y + 214f * u, half, 46f * u), Loc.T("Winter"), "snow",
                               winter.Value ? UiTheme.Kind.Active : UiTheme.Kind.Normal))
            RequestWinter(true);
    }
}