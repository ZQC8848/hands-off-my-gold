using UnityEditor;
using UnityEngine;

/// <summary>把小人总管挂到带铁轨的场景里（RoomTrackLab 和 MR 场景的搭建脚本都调用它）。</summary>
public static class MinionSetup
{
    public static MinionDirector AddDirector(GameObject host, RoomTrackGenerator track, Material palette)
    {
        var d = host.GetComponent<MinionDirector>();
        if (d == null)
            d = host.AddComponent<MinionDirector>();
        d.track = track;
        d.coinMaterial = palette;
        d.maxScavengers = 8;
        d.scavengerDelay = 0.8f;
        d.thiefPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Thief.prefab");
        d.brutePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Brute.prefab");
        d.sprinterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Sprinter.prefab");
        d.bomberPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Bomber.prefab");
        d.goosePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(GooseSetup.PrefabPath);
        d.scavengerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Scavenger.prefab");
        return d;
    }
}
