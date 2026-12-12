using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.TextCore.Text;
using UnityEngine.TextCore.LowLevel;

public static class MockBuilder
{
    private const string Root = "Assets/UI/Meeting/";
    private const string PanelPath = "Assets/UI/Meeting/MeetingPanelSettings.asset";
    private const string ScenePath = "Assets/Scenes/Meeting.unity";
    private const string FontPath = "Assets/Fonts/NotoSansJP-Regular.otf";
    private const string FontAssetPath = "Assets/Fonts/NotoSansJP-Regular.asset";
    private const string BoldFontPath = "Assets/Fonts/NotoSansJP-Bold.otf";
    private const string BoldFontAssetPath = "Assets/Fonts/NotoSansJP-Bold.asset";
    private const string SerifFontPath = "Assets/Fonts/NotoSerifJP-Regular.otf";
    private const string SerifFontAssetPath = "Assets/Fonts/NotoSerifJP-Regular.asset";
    private const string SerifBoldFontPath = "Assets/Fonts/NotoSerifJP-Bold.otf";
    private const string SerifBoldFontAssetPath = "Assets/Fonts/NotoSerifJP-Bold.asset";
    private const string TextSettingsPath = "Assets/Fonts/MeetingTextSettings.asset";

    [Serializable] private sealed class ArtSheet { public ArtPart[] parts; }
    [Serializable] private sealed class ArtPart { public string name; public int[] border; }

    [MenuItem("Carrier Mock/Setup")]
    public static void Setup()
    {
        ConfigureArt();
        var font = CreateDynamicFont(FontPath, FontAssetPath);
        var bold = CreateDynamicFont(BoldFontPath, BoldFontAssetPath);
        var serif = CreateDynamicFont(SerifFontPath, SerifFontAssetPath);
        var serifBold = CreateDynamicFont(SerifBoldFontPath, SerifBoldFontAssetPath);
        // 日本語の書体に無い字（ラテン拡張・キリル・ベトナム・ハングル・繁体字）は代わりの書体の列から引く。USS は日本語の書体を直に指すので、列は日本語の書体の側に持たせる（20261201-d623f9db）
        var regularFallbacks = new[] { "NotoSans-Regular.ttf", "NotoSansKR-Regular.otf", "NotoSansTC-Regular.otf" }.Select(Fallback).ToList();
        var boldFallbacks = new[] { "NotoSans-Bold.ttf", "NotoSansKR-Bold.otf", "NotoSansTC-Bold.otf" }.Select(Fallback).ToList();
        foreach (var (asset, list) in new[] { (font, regularFallbacks), (serif, regularFallbacks), (bold, boldFallbacks), (serifBold, boldFallbacks) })
        {
            if (asset == null) continue;
            asset.fallbackFontAssetTable = list.Where(f => f != null).ToList();
            EditorUtility.SetDirty(asset);
        }
        // USS は書体アセットより先に取り込まれると font-definition が無効のまま残る（新聞の明朝が消えた実測）
        foreach (var guid in AssetDatabase.FindAssets("t:StyleSheet", new[] { "Assets/UI" }))
            AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(guid), ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset(Root + "Meeting.uxml", ImportAssetOptions.ForceUpdate);
        var panel = GetPanelSettings(font);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var documentObject = new GameObject("Meeting UI");
        var document = documentObject.AddComponent<UIDocument>();
        document.panelSettings = panel;
        document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "Meeting.uxml");
        documentObject.AddComponent<MeetingController>();
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("MockBuilder.Setup: Meeting scene and 960x540 PanelSettings created.");
    }

    [MenuItem("Carrier Mock/Build WebGL")]
    public static void BuildWebGL()
    {
        var carrierTarget = Environment.GetEnvironmentVariable("CARRIER_TARGET");
        if (string.IsNullOrEmpty(carrierTarget)) carrierTarget = "showcase";
        if (carrierTarget != "showcase" && carrierTarget != "unityroom" && carrierTarget != "itch" && carrierTarget != "normal")
            throw new BuildFailedException("CARRIER_TARGET は showcase・unityroom・itch・normal（値: " + carrierTarget + "）");
        var fast = Environment.GetEnvironmentVariable("CARRIER_FAST") == "1";
        var development = Environment.GetEnvironmentVariable("CARRIER_DEV") == "1";
        // itch はアーリーアクセス版（20261201-d623f9db）、normal は同じ itch の通常版（docs/showcase/normal-edition.md）。出荷物なので unityroom と同じく圧縮あり・Development なし
        if (carrierTarget != "showcase" && fast)
            throw new BuildFailedException("CARRIER_TARGET=" + carrierTarget + " と CARRIER_FAST=1 は同時に使えない（出荷物は圧縮が必須）");
        if (carrierTarget != "showcase" && development)
            throw new BuildFailedException("CARRIER_TARGET=" + carrierTarget + " と CARRIER_DEV=1 は同時に使えない（出荷物は Development 無効）");
        PlayerSettings.SplashScreen.show = false;
        PlayerSettings.SplashScreen.showUnityLogo = false;
        PlayerSettings.defaultWebScreenWidth = 960;
        PlayerSettings.defaultWebScreenHeight = 540;
        // デバッグ表示の札に出すビルドの番号（build-and-shoot.sh が CARRIER_BUILD に撮影の札を渡す。無ければ変えない）
        var buildTag = Environment.GetEnvironmentVariable("CARRIER_BUILD");
        if (!string.IsNullOrEmpty(buildTag)) PlayerSettings.bundleVersion = buildTag;
        PlayerSettings.WebGL.template = "PROJECT:Minimal960";
        // 確認用（CARRIER_FAST=1・127.0.0.1 で撮るだけ）は Brotli（ビルド 108 で 171 秒）を省く。
        // 見せる用だけはリンク時間より初回転送量を優先して DiskSizeLTO を使う。
        // 見せる用は gzip より wasm が小さい Brotli。配信先が Content-Encoding を付けなくても decompressionFallback で読める
        // unityroom は Gzip・Fallback 無効が必須（公式ヘルプの中継の要約・scratch/dec097/unityroom/requirements.md M7・M8）。Artifact と tailnet は Content-Encoding を付けない置き場なので Fallback が要る
        if (carrierTarget == "unityroom")
        {
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = false;
        }
        else if (carrierTarget == "itch" || carrierTarget == "normal")
        {
            // itch.io は Brotli で読めない報告が続き、Gzip が勧められている（itch.io/t/1909856・itch.io/post/7701199）。ヘッダは選べないので Fallback を付ける
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
        }
        else
        {
            PlayerSettings.WebGL.compressionFormat = fast ? WebGLCompressionFormat.Disabled : WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = true;
        }
        PlayerSettings.WebGL.dataCaching = !fast;
        PlayerSettings.stripEngineCode = !fast;
        SetWebGLCodeOptimization(fast ? "BuildTimes" : "DiskSizeLTO");
        // CARRIER_SYMBOLS=1: 本番と同じ設定のまま wasm に関数名を残す（例外なしの版で落ちた所を名前で読む・20261204-11e5a30e）
        var previousSymbols = PlayerSettings.WebGL.debugSymbolMode;
        if (Environment.GetEnvironmentVariable("CARRIER_SYMBOLS") == "1") PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Embedded;
        var previousCodeGeneration = PlayerSettings.GetIl2CppCodeGeneration(NamedBuildTarget.WebGL);
        var previousExceptionSupport = PlayerSettings.WebGL.exceptionSupport;
        if (!fast)
        {
            PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.None;
            // 転送量を減らす試し（20261025-72553e58）: 管理コードの削り込み High は設定の紙と言葉の置き換えを壊し（ビルド 289）、
            // WebAssembly 2023 と使わないエンジンの部品の削除は大きさが減らなかった（ビルド 290・wasm は 22KB 増）ので、どちらも使わない
        }
        BuildReport report;
        var hmacWritten = carrierTarget == "unityroom" && WriteUnityroomHmac();
        try
        {
            ConfigureArt();
            AssetDatabase.SaveAssets();
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Path.GetFullPath(Path.Combine(Application.dataPath, "../Build/WebGL")),
                target = BuildTarget.WebGL,
                options = development ? BuildOptions.Development : BuildOptions.None,
                // 根拠: 20261104-e7f3ebda（unityroom の版だけ「続きから」「ロード」を出さない。保存が無く押しても固定の見本の本社に行くため）。
                // CARRIER_UNITYROOM_DEFINE=1 は unityroom 向けの圧縮にせず、同じ定義だけを入れる（別の Artifact・Terra の実プレイ用）
                // itch（アーリーアクセス版）は出荷物の札・デバッグ・続きからを外す UNITYROOM に EARLYACCESS を重ね、言語の切り替え・既定の色・本社の部屋の解像度だけを通常版に戻す
                // 通常版（itch・docs/showcase/normal-edition.md）は EA の出荷物の外し方に NORMAL を重ね、始め方と終わり方だけを通常版にする。
                // UNITYROOM は「出荷物の定義」（札・デバッグの口を外す多数の #if が読む）で、unityroom 版の導線（短縮モード・ランキング）の道とは別。
                // 短縮モードの始め方は NORMAL で分ける（GameRun.Start.ForTitle）。ランキングは鍵（WriteUnityroomHmac は unityroom の版だけ）が無く送らない（k95・20261209-8a5e11ed の逆起こし B8・C6）
                extraScriptingDefines = carrierTarget == "normal" ? new[] { "UNITYROOM", "EARLYACCESS", "NORMAL" }
                    : carrierTarget == "itch" ? new[] { "UNITYROOM", "EARLYACCESS" }
                    : carrierTarget == "unityroom" || Environment.GetEnvironmentVariable("CARRIER_UNITYROOM_DEFINE") == "1" ? new[] { "UNITYROOM" } : new string[0]
            });
        }
        finally
        {
            PlayerSettings.WebGL.debugSymbolMode = previousSymbols;
            if (hmacWritten) AssetDatabase.DeleteAsset(UnityroomHmacPath);
            if (!fast)
            {
                PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, previousCodeGeneration);
                PlayerSettings.WebGL.exceptionSupport = previousExceptionSupport;
                AssetDatabase.SaveAssets();
            }
        }
        Debug.Log("MockBuilder.BuildWebGL: SplashScreen.show=" + PlayerSettings.SplashScreen.show);
        if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException(report.summary.result.ToString());
    }

    // unityroom のスコアランキングの HMAC 認証用キー（20261201-b4028d37）。git に載せないため、ビルドのときだけ CARRIER_UNITYROOM_HMAC_FILE の中身を
    // Resources に書き、ビルドが終わったら消す（UnityroomRanking が読む）。キーが無い unityroom 版は出さない（ランキングが黙って止まるため）
    private const string UnityroomHmacPath = "Assets/Resources/UnityroomHmac.txt";

    private static bool WriteUnityroomHmac()
    {
        var file = Environment.GetEnvironmentVariable("CARRIER_UNITYROOM_HMAC_FILE");
        if (string.IsNullOrEmpty(file) || !File.Exists(file))
            throw new BuildFailedException("CARRIER_TARGET=unityroom には CARRIER_UNITYROOM_HMAC_FILE（HMAC 認証用キーの入ったファイル）が要る");
        var key = File.ReadAllText(file).Trim();
        if (key.Length == 0) throw new BuildFailedException("CARRIER_UNITYROOM_HMAC_FILE が空");
        File.WriteAllText(Path.GetFullPath(Path.Combine(Application.dataPath, "..", UnityroomHmacPath)), key);
        AssetDatabase.ImportAsset(UnityroomHmacPath);
        return true;
    }

    private static PanelSettings GetPanelSettings(FontAsset font)
    {
        var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
        if (panel == null)
        {
            panel = ScriptableObject.CreateInstance<PanelSettings>();
            AssetDatabase.CreateAsset(panel, PanelPath);
        }
        panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        panel.referenceResolution = new Vector2Int(960, 540);
        panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        panel.match = 0.5f;
        if (font != null)
        {
            var textSettings = AssetDatabase.LoadAssetAtPath<PanelTextSettings>(TextSettingsPath);
            if (textSettings == null)
            {
                textSettings = ScriptableObject.CreateInstance<PanelTextSettings>();
                AssetDatabase.CreateAsset(textSettings, TextSettingsPath);
            }
            textSettings.defaultFontAsset = font;
            panel.textSettings = textSettings;
            EditorUtility.SetDirty(textSettings);
        }
        EditorUtility.SetDirty(panel);
        return panel;
    }

    private static FontAsset Fallback(string fileName) =>
        CreateDynamicFont("Assets/Fonts/" + fileName, "Assets/Fonts/" + System.IO.Path.GetFileNameWithoutExtension(fileName) + ".asset");

    private static FontAsset CreateDynamicFont(string sourcePath, string assetPath)
    {
        var existing = AssetDatabase.LoadAssetAtPath<FontAsset>(assetPath);
        if (existing != null) return existing;
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
        var source = AssetDatabase.LoadAssetAtPath<Font>(sourcePath);
        if (source == null) { Debug.LogWarning("MockBuilder: font was not imported yet: " + sourcePath); return null; }
        var font = FontAsset.CreateFontAsset(source, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
        AssetDatabase.CreateAsset(font, assetPath);
        // 文字画像と描画設定をアセットの中に保存しないと、WebGL で m_AtlasTextures が空のまま落ちる（2026-10-11 実測）
        foreach (var atlas in font.atlasTextures)
        {
            if (atlas == null) continue;
            atlas.name = font.name + " Atlas";
            AssetDatabase.AddObjectToAsset(atlas, font);
        }
        if (font.material != null)
        {
            font.material.name = font.name + " Material";
            AssetDatabase.AddObjectToAsset(font.material, font);
        }
        EditorUtility.SetDirty(font);
        return font;
    }

    private static void ConfigureArt()
    {
        const string artRoot = "Assets/Art/Textures/";
        var configured = new HashSet<string>(StringComparer.Ordinal);
        var slices = ReadSlices();
        foreach (var pair in slices)
        {
            var name = pair.Key;
            var path = artRoot + name + ".png";
            if (!File.Exists(Path.Combine(Application.dataPath, "Art/Textures", name + ".png")))
            {
                Debug.LogWarning("MockBuilder: missing exported texture " + path + "; USS colour fallback will be used.");
                continue;
            }
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;
            var changed = false;
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                changed = true;
            }
            if (importer.spriteImportMode != SpriteImportMode.Single)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                changed = true;
            }
            var border = SliceFor(pair.Value);
            if (importer.spriteBorder != border)
            {
                importer.spriteBorder = border;
                changed = true;
            }
            if (importer.mipmapEnabled)
            {
                importer.mipmapEnabled = false;
                changed = true;
            }
            if (importer.npotScale != TextureImporterNPOTScale.None)
            {
                importer.npotScale = TextureImporterNPOTScale.None;
                changed = true;
            }
            if (ConfigureWebGLTexture(importer, name)) changed = true;
            if (changed) importer.SaveAndReimport();
            configured.Add(path);
        }
        var textureDirectory = Path.Combine(Application.dataPath, "Art/Textures");
        foreach (var file in Directory.GetFiles(textureDirectory, "*.png", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var path = artRoot + name + ".png";
            if (configured.Contains(path)) continue;
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;
            var changed = false;
            if (importer.mipmapEnabled)
            {
                importer.mipmapEnabled = false;
                changed = true;
            }
            // 一覧に無い絵も 2 の累乗へ縮めない（488×672 の議長の絵が 512×512 にされ、横に 1.38 倍伸びて写った）
            if (importer.npotScale != TextureImporterNPOTScale.None)
            {
                importer.npotScale = TextureImporterNPOTScale.None;
                changed = true;
            }
            // 繰り返しのままだと、上半分だけ見せる顔の上端に絵の下端が 1px の線で回り込んだ（人事情報の課長の顔）
            if (importer.wrapMode != TextureWrapMode.Clamp)
            {
                importer.wrapMode = TextureWrapMode.Clamp;
                changed = true;
            }
            if (ConfigureWebGLTexture(importer, name)) changed = true;
            if (changed) importer.SaveAndReimport();
        }
    }

    private static bool ConfigureWebGLTexture(TextureImporter importer, string name)
    {
        var required = new TextureImporterPlatformSettings
        {
            name = "WebGL",
            overridden = true,
            maxTextureSize = 2048,
            format = TextureImporterFormat.Automatic,
            textureCompression = RequiresLosslessWebTexture(name)
                ? TextureImporterCompression.Uncompressed
                : TextureImporterCompression.CompressedHQ,
            compressionQuality = 100,
            crunchedCompression = false
        };
        var current = importer.GetPlatformTextureSettings("WebGL");
        if (current.overridden == required.overridden
            && current.maxTextureSize == required.maxTextureSize
            && current.format == required.format
            && current.textureCompression == required.textureCompression
            && current.compressionQuality == required.compressionQuality
            && current.crunchedCompression == required.crunchedCompression)
            return false;
        importer.SetPlatformTextureSettings(required);
        return true;
    }

    private static bool RequiresLosslessWebTexture(string name)
    {
        return name.StartsWith("h5-layer-", StringComparison.Ordinal)
            || name.StartsWith("h2-map3-", StringComparison.Ordinal);
    }

    private static void SetWebGLCodeOptimization(string value)
    {
        var settingsType = Type.GetType("UnityEditor.WebGL.UserBuildSettings, UnityEditor.WebGL.Extensions");
        var property = settingsType?.GetProperty("codeOptimization");
        if (property == null)
            throw new BuildFailedException("WebGL code optimization setting is unavailable.");
        property.SetValue(null, Enum.Parse(property.PropertyType, value));
    }
    private static Dictionary<string, ArtPart> ReadSlices()
    {
        var artSource = Path.GetFullPath(Path.Combine(Application.dataPath, "../ArtSource"));
        var result = new Dictionary<string, ArtPart>(StringComparer.Ordinal);
        foreach (var path in Directory.GetFiles(artSource, "*-sheet.json"))
        {
            var sheet = JsonUtility.FromJson<ArtSheet>(File.ReadAllText(path));
            if (sheet?.parts == null) continue;
            foreach (var part in sheet.parts)
            {
                if (part == null || string.IsNullOrEmpty(part.name)) continue;
                if (result.ContainsKey(part.name))
                    Debug.LogError("MockBuilder: duplicate art part name '" + part.name + "' in " + path);
                else result.Add(part.name, part);
            }
        }
        return result;
    }

    private static Vector4 SliceFor(ArtPart part)
    {
        if (part.border != null && part.border.Length == 4)
            return new Vector4(part.border[0], part.border[3], part.border[2], part.border[1]);
        return Vector4.zero;
    }
}
