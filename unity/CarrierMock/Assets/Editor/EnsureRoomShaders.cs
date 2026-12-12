using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 根拠: 実行ビルドは Shader.Find が返すシェーダーを含めない限り null になる（HqRoomBuilder の Sh が例外にする）。Always Included Shaders に入れて含める
public static class EnsureRoomShaders
{
    // HqRoomBuilder の Sh("...") に渡す名前と同じ（grep で照合する）
    static readonly string[] Names = { "Standard", "Unlit/Color", "Unlit/Texture", "Unlit/Transparent" };

    [InitializeOnLoadMethod]
    static void Ensure()
    {
        var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
        if (assets == null || assets.Length == 0)
        {
            Debug.LogError("[rt3d] ProjectSettings/GraphicsSettings.asset を読めない");
            return;
        }
        var serialized = new SerializedObject(assets[0]);
        var list = serialized.FindProperty("m_AlwaysIncludedShaders");
        if (list == null || !list.isArray)
        {
            Debug.LogError("[rt3d] m_AlwaysIncludedShaders が無い");
            return;
        }
        var added = new List<string>();
        foreach (var name in Names)
        {
            var shader = Shader.Find(name);
            if (shader == null)
            {
                Debug.LogError("[rt3d] Shader.Find が null: " + name);
                continue;
            }
            var present = false;
            for (var i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                {
                    present = true;
                    break;
                }
            }
            if (present) continue;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            added.Add(name);
        }
        if (added.Count == 0) return;
        serialized.ApplyModifiedProperties();
        AssetDatabase.SaveAssets();
        Debug.Log("[rt3d] Always Included Shaders に足した: " + string.Join(", ", added));
    }
}
