using UnityEngine;

/// <summary>
/// Changes the world between summer and winter (follows WorldStateManager.IsWinter, so it's synced):
/// - Terrain ground: each paint layer can be swapped for a winter one (grass -> snow, etc.)
/// - Flowers/grass on the terrain are hidden in winter
/// - Objects that only belong to one season are shown/hidden (snowmen, campfire, summer props...)
/// Works on a copy of the terrain data while playing, so your real terrain is never changed.
///
/// Setup: put this on the Terrain (or any object) and fill in the fields.
/// </summary>
public class WinterLook : MonoBehaviour
{
    [SerializeField] Terrain terrain;
    [Tooltip("Same order as the terrain's paint layers (Grass, Sand, Rock, ...). " +
             "Put the winter version in each slot; leave a slot empty to keep that layer in winter.")]
    [SerializeField] TerrainLayer[] winterLayers;
    [SerializeField] bool hideFlowersInWinter = true;
    [Tooltip("Shown only in summer (e.g. picnic blanket, summer decorations).")]
    [SerializeField] GameObject[] summerOnly;
    [Tooltip("Shown only in winter (e.g. snowmen, campfire, winter decorations).")]
    [SerializeField] GameObject[] winterOnly;

    TerrainLayer[] summerLayers;
    TerrainLayer[] mixedWinterLayers;
    float summerDetailDensity;
    bool? shownWinter;

    void Start()
    {
        if (terrain == null) terrain = GetComponent<Terrain>();
        if (terrain == null) terrain = Terrain.activeTerrain;
        if (terrain == null) { enabled = false; return; }

        // Work on a copy so changing layers while playing never touches the real terrain asset.
        var copy = Instantiate(terrain.terrainData);
        terrain.terrainData = copy;
        var col = terrain.GetComponent<TerrainCollider>();
        if (col != null) col.terrainData = copy;

        summerLayers = copy.terrainLayers;
        mixedWinterLayers = new TerrainLayer[summerLayers.Length];
        for (int i = 0; i < summerLayers.Length; i++)
            mixedWinterLayers[i] = winterLayers != null && i < winterLayers.Length && winterLayers[i] != null
                ? winterLayers[i] : summerLayers[i];

        summerDetailDensity = terrain.detailObjectDensity;
        Apply(false);
    }

    void Update()
    {
        var world = WorldStateManager.Instance;
        bool w = world != null && world.IsWinter;
        if (shownWinter != w) Apply(w);
    }

    void Apply(bool w)
    {
        shownWinter = w;
        if (terrain != null && summerLayers != null)
        {
            terrain.terrainData.terrainLayers = w ? mixedWinterLayers : summerLayers;
            if (hideFlowersInWinter) terrain.detailObjectDensity = w ? 0f : summerDetailDensity;
        }
        if (summerOnly != null) foreach (var g in summerOnly) if (g != null) g.SetActive(!w);
        if (winterOnly != null) foreach (var g in winterOnly) if (g != null) g.SetActive(w);
    }
}