using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Shooting stars at night, shared by both players.
/// The host sends a star now and then; both phones see it at the same moment and get a "Make a wish" button.
/// If both of you tap it in time: hearts over you both + "Your wish came true together".
/// Wishes made together are counted (saved on each phone).
///
/// Setup: add to the WorldState object (has NetworkObject). Assign the Star prefab
/// (a small glowing ball with a Trail Renderer). Optional: hearts prefab and a "whoosh" sound.
/// </summary>
public class ShootingStars : NetworkBehaviour
{
    const string WishesKey = "wishesTogether";

    [SerializeField] GameObject starPrefab;
    [SerializeField] ParticleSystem heartsPrefab;
    [SerializeField] AudioClip whooshSound;
    [SerializeField] AudioClip wishSound;

    [Tooltip("Seconds between stars (random between these).")]
    [SerializeField] Vector2 everySeconds = new Vector2(25f, 70f);
    [Tooltip("The first star comes this many seconds after night starts.")]
    [SerializeField] float firstStarAfter = 8f;
    [Tooltip("How long the star takes to cross the sky.")]
    [SerializeField] float flightSeconds = 1.6f;
    [Tooltip("How long you have to tap 'Make a wish' after the star appears.")]
    [SerializeField] float wishWindow = 7f;
    [SerializeField] float skyDistance = 160f;

    // Host bookkeeping
    float nextStar = -1f;
    WorldStateManager.TimeOfDay lastTime = WorldStateManager.TimeOfDay.Day;
    int starId;
    float starTime;
    readonly HashSet<ulong> wishers = new HashSet<ulong>();

    // On each phone
    int shownStar = -1;
    float wishUntil;
    bool iWished;

    static bool IsNight =>
        WorldStateManager.Instance != null &&
        WorldStateManager.Instance.CurrentTime == WorldStateManager.TimeOfDay.Night;

    public static int WishesTogether => PlayerPrefs.GetInt(WishesKey, 0);

    void Update()
    {
        if (!IsSpawned || !IsServer) return;

        var world = WorldStateManager.Instance;
        if (world == null) return;
        var now = world.CurrentTime;

        if (now == WorldStateManager.TimeOfDay.Night && lastTime != WorldStateManager.TimeOfDay.Night)
            nextStar = Time.time + firstStarAfter;
        lastTime = now;

        if (now != WorldStateManager.TimeOfDay.Night || nextStar < 0f || Time.time < nextStar) return;

        nextStar = Time.time + Random.Range(everySeconds.x, everySeconds.y);
        starId++;
        starTime = Time.time;
        wishers.Clear();
        StarRpc(starId, Random.Range(1, int.MaxValue));
    }

    // ---------- The star (both phones) ----------
    [Rpc(SendTo.Everyone)]
    void StarRpc(int id, int seed)
    {
        shownStar = id;
        wishUntil = Time.time + wishWindow;
        iWished = false;
        StartCoroutine(Fly(seed));
    }

    IEnumerator Fly(int seed)
    {
        var cam = Camera.main;
        if (cam == null || starPrefab == null) yield break;

        // Somewhere in front of the camera, high in the sky, flying sideways and a bit down.
        var rng = new System.Random(seed);
        Vector3 fwd = cam.transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float side = rng.NextDouble() < 0.5 ? -1f : 1f;

        Vector3 center = cam.transform.position + fwd * skyDistance + Vector3.up * (skyDistance * (0.45f + (float)rng.NextDouble() * 0.25f));
        Vector3 from = center - right * side * skyDistance * 0.45f + Vector3.up * 12f;
        Vector3 to = center + right * side * skyDistance * 0.45f - Vector3.up * 18f;

        var star = Instantiate(starPrefab, from, Quaternion.identity);
        if (whooshSound != null) AudioSource.PlayClipAtPoint(whooshSound, cam.transform.position, 0.5f);

        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / flightSeconds;
            star.transform.position = Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t));
            yield return null;
        }
        Destroy(star, 1.5f); // let the trail fade out
    }

    // ---------- Wishing ----------
    void MakeWish()
    {
        if (iWished || Time.time > wishUntil) return;
        iWished = true;
        if (wishSound != null && Camera.main != null) AudioSource.PlayClipAtPoint(wishSound, Camera.main.transform.position, 0.6f);
        UiTheme.Toast(Loc.T("You made a wish..."), 2.5f);
        WishRpc(shownStar, NetworkManager.LocalClientId);
    }

    [Rpc(SendTo.Server)]
    void WishRpc(int id, ulong clientId)
    {
        if (id != starId || Time.time - starTime > wishWindow + 1f) return;
        if (!wishers.Add(clientId)) return;

        if (wishers.Count >= 2) TogetherRpc();
        else PartnerWishedRpc(clientId);
    }

    [Rpc(SendTo.Everyone)]
    void PartnerWishedRpc(ulong clientId)
    {
        if (clientId != NetworkManager.LocalClientId && !iWished)
            UiTheme.Toast(Loc.T("Your love made a wish... make one too!"), 3f);
    }

    [Rpc(SendTo.Everyone)]
    void TogetherRpc()
    {
        PlayerPrefs.SetInt(WishesKey, WishesTogether + 1);
        PlayerPrefs.Save();
        UiTheme.Toast(Loc.F("Your wish came true together  <3  ({0})", WishesTogether), 5f);

        if (heartsPrefab == null) return;
        foreach (var pc in FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
            Destroy(Instantiate(heartsPrefab, pc.transform.position + Vector3.up * 2f, Quaternion.identity).gameObject, 4f);
    }

    // ---------- Button ----------
    void OnGUI()
    {
        if (PhotoMode.HideUI || !IsSpawned || !IsNight) return;
        if (Time.time > wishUntil || iWished) return;

        UiTheme.Begin();
        float u = UiTheme.U;
        var r = new Rect(UiTheme.SW * 0.5f - 140f * u, UiTheme.SH * 0.62f, 280f * u, 60f * u);
        if (UiTheme.PillButton(r, Loc.T("Make a wish"), "star", UiTheme.Kind.Accent)) MakeWish();

        // Small countdown bar under the button
        float k = Mathf.Clamp01((wishUntil - Time.time) / wishWindow);
        UiTheme.Shadowed(new Rect(r.x, r.yMax + 4f * u, r.width, 20f * u), new string('•', Mathf.CeilToInt(k * 10f)), UiTheme.Small);
    }
}