using UnityEditor;

// サービスエリアの建物（Resources/AreaKenney）は模型の面を材ごとに 1 つへまとめる。CombineMeshes は読み取りを許していない面をビルドの中でまとめられないので、取り込みで許す
sealed class AreaKenneyImport : AssetPostprocessor
{
    // 決まりを変えたら上げる（取り込み済みの素材を取り込み直させる）
    public override uint GetVersion() => 2;

    void OnPreprocessModel()
    {
        if (!assetPath.Contains("/Resources/AreaKenney/")) return;
        ((ModelImporter)assetImporter).isReadable = true;
    }

    // 色の地図は組むときにくすませた写しを作る（AreaTerrainBuilder.Muted）ので読み取りを許す
    void OnPreprocessTexture()
    {
        if (!assetPath.Contains("/Resources/AreaKenney/")) return;
        ((TextureImporter)assetImporter).isReadable = true;
    }
}
