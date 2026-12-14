using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class BuildBundles
{
    public static void Build()
    {
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Vulkan });

        var shaders = new[] { "Assets/QuestShade/QSFinalBlit.shader", "Assets/QuestShade/QSLightmap.shader", "Assets/QuestShade/QSScreen.shader", "Assets/QuestShade/QSYUV.shader", "Assets/QuestShade/QSPost.shader", "Assets/QuestShade/QSBody.shader", "Assets/QuestShade/QSOutline.shader", "Assets/QuestShade/QSBeam.shader", "Assets/QuestShade/QSShadow.shader", "Assets/QuestShade/QSShadowCaster.shader", "Assets/QuestShade/QSGlow.shader", "Assets/QuestShade/QSBlood.shader", "Assets/QuestShade/QSBloodPaint.shader" };
        foreach (var shader in shaders)
        {
            AssetDatabase.ImportAsset(shader, ImportAssetOptions.ForceUpdate);
            var sh = AssetDatabase.LoadAssetAtPath<Shader>(shader);
            if (sh == null || ShaderUtil.ShaderHasError(sh)) { Debug.LogError("[QS] shader has errors: " + shader); EditorApplication.Exit(2); return; }
        }
        var names = new System.Collections.Generic.List<string>(shaders);
        foreach (var t in new[] { "QSOvFrost", "QSOvBlood", "QSOvLens", "QSOvTile" })
        {
            var p = "Assets/QuestShade/Overlays/" + t + ".png"; bool tile = t == "QSOvTile";
            AssetDatabase.ImportAsset(p);
            var ti = (TextureImporter)AssetImporter.GetAtPath(p);
            ti.sRGBTexture = false; ti.alphaSource = TextureImporterAlphaSource.FromInput; ti.alphaIsTransparency = false; ti.mipmapEnabled = tile; ti.isReadable = false;
            ti.wrapMode = tile ? TextureWrapMode.Repeat : TextureWrapMode.Clamp; ti.filterMode = tile ? FilterMode.Trilinear : FilterMode.Bilinear; ti.maxTextureSize = 2048;
            ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = 2048, format = TextureImporterFormat.ASTC_6x6, compressionQuality = 100 });
            ti.SaveAndReimport();
            names.Add(p);
        }
        const string handheld = "Assets/QuestShade/HandheldCam/QSHandheld.prefab";
        if (File.Exists(handheld)) names.Add(handheld);
        var build = new[] { new AssetBundleBuild { assetBundleName = "questshade", assetNames = names.ToArray() } };
        foreach (var (target, dir) in new[] { (BuildTarget.Android, "android") })
        {
            var outDir = Path.Combine("C:/QSBuild/bundles", dir);
            Directory.CreateDirectory(outDir);
            var m = BuildPipeline.BuildAssetBundles(outDir, build, BuildAssetBundleOptions.StrictMode, target);
            Debug.Log($"[QS] {target}: {(m != null ? "OK" : "FAILED")}");
            if (m == null) EditorApplication.Exit(1);
        }
        EditorApplication.Exit(0);
    }
}
