using UnityEngine;

/// <summary>
/// 一段直轨（原点在铁轨底面中心，沿 +Z 延伸）。用来检查轮轨贴合、做测试场景；
/// 房间里的整条轨道以后由样条生成，几何部分同样走 <see cref="TrackBuilder"/>。
/// </summary>
public class TrackSegmentGenerator : ProceduralMesh, ITrackPath
{
    public RailSpec rail;
    [Min(0.1f)] public float length = 1.2f;

    RailSpec ITrackPath.Rail => rail;
    public float Length => length;
    public Pose PoseAt(float s) => new(new Vector3(0f, 0f, Mathf.Clamp(s, 0f, length) - length * 0.5f), Quaternion.identity);

    protected override void Build(MeshBuilder b)
    {
        if (rail == null)
            return;
        var frames = new[]
        {
            new Pose(new Vector3(0f, 0f, -length * 0.5f), Quaternion.identity),
            new Pose(new Vector3(0f, 0f, length * 0.5f), Quaternion.identity),
        };
        TrackBuilder.BuildRails(b, rail, frames);
        TrackBuilder.BuildSleepers(b, rail, frames);
    }
}
