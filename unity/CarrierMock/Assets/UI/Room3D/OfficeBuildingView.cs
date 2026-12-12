using System;
using System.Collections.Generic;
using UnityEngine;

// 社内の風景の建物（OfficeBuildingBuilder）を 1 回だけ描く（RoughSnapshot・拠点・人が変わったら作り直す）。
// 出力は断面（628×364）の Scale 倍の RenderTexture
public sealed class OfficeBuildingView : IDisposable
{
    // 断面の 1 画素を何画素で描くか。拡大した階の帯（OfficeView の office__zoom）は断面の 2 倍で、画面は 2 倍の解像度で出ることがあるので 3
    // （2 だと帯で線のギザつきと二重線が目立った・Sol の検収 20261203）
    public const int Scale = 3;

    OfficeBuilding _building;
    RoughSnapshot _snapshot;

    public OfficeBuildingView(IList<OfficeFloorSpec> floors)
    {
        try
        {
            _building = OfficeBuildingBuilder.Build(floors);
            _snapshot = new RoughSnapshot("office building", _building.Root, _building.Camera, _building.Plates, RoomRoughStyle.Office, _building.Share.Owned,
                (int)OfficeBuildingBuilder.SectionWidth * Scale, (int)OfficeBuildingBuilder.SectionHeight * Scale,
                new RoughSnapshot.Ambient(OfficeColors.AmbientSky, OfficeColors.AmbientEquator, OfficeColors.AmbientGround));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public RenderTexture Target => _snapshot.Target;
    // 声の話し手の頭の上（断面の画素）
    public IReadOnlyDictionary<string, Vector2> Heads => _building.Heads;

    public void Dispose()
    {
        _snapshot?.Dispose();
        _snapshot = null;
        OfficeBuildingBuilder.Release(_building);
        _building = null;
    }
}
