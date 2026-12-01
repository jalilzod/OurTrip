using UnityEngine;

/// <summary>
/// Makes a campfire feel alive: the light flickers like real fire and is stronger at night,
/// the crackling sound is louder at night. Purely visual, runs on each phone by itself.
/// Put this on the campfire root and assign its Point Light (and optionally the crackle AudioSource).
/// </summary>
public class CampfireFlicker : MonoBehaviour
{
    [SerializeField] Light fireLight;
    [SerializeField] float dayIntensity = 1.2f;
    [SerializeField] float nightIntensity = 3.5f;
    [Tooltip("How much the light jumps around (0 = steady, 0.4 = lively).")]
    [Range(0f, 0.6f)][SerializeField] float flicker = 0.3f;
    [SerializeField] float flickerSpeed = 9f;
    [SerializeField] AudioSource crackle;
    [SerializeField] float dayVolume = 0.35f;
    [SerializeField] float nightVolume = 0.8f;

    float seed;
    float baseIntensity;

    void Start()
    {
        seed = Random.value * 100f;
        if (fireLight != null) baseIntensity = fireLight.intensity;
    }

    void Update()
    {
        var world = WorldStateManager.Instance;
        bool dark = world != null && world.CurrentTime != WorldStateManager.TimeOfDay.Day;

        float target = dark ? nightIntensity : dayIntensity;
        baseIntensity = Mathf.Lerp(baseIntensity, target, Time.deltaTime * 2f);

        if (fireLight != null)
        {
            // Two layers of noise: slow breathing + fast flicker
            float t = Time.time * flickerSpeed + seed;
            float n = Mathf.PerlinNoise(t, 0.37f) * 0.7f + Mathf.PerlinNoise(t * 2.3f, 1.7f) * 0.3f;
            fireLight.intensity = baseIntensity * (1f - flicker + n * flicker * 2f);
        }

        if (crackle != null)
            crackle.volume = Mathf.Lerp(crackle.volume, dark ? nightVolume : dayVolume, Time.deltaTime * 2f);
    }
}