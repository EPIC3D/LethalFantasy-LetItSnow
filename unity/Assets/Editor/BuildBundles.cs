using System.IO;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Batch: Unity.exe -batchmode -quit -projectPath <unity> -executeMethod BuildBundles.Build -logFile <log>
public static class BuildBundles
{
    [MenuItem("LetItSnow/Build bundle")]
    public static void Build()
    {
        // Without an active URP asset, URP's shader stripping removes every variant of our shaders.
        if (GraphicsSettings.defaultRenderPipeline == null)
        {
            const string rendererPath = "Assets/URP-Renderer.asset", urpPath = "Assets/URP.asset";
            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (data == null)
            {
                data = UnityEngine.ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(data, rendererPath);
            }
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(urpPath);
            if (urp == null)
            {
                urp = UniversalRenderPipelineAsset.Create(data);
                AssetDatabase.CreateAsset(urp, urpPath);
            }
            GraphicsSettings.defaultRenderPipeline = urp;
            AssetDatabase.SaveAssets();
        }

        const string outDir = "../bundles";
        Directory.CreateDirectory(outDir);
        var build = new AssetBundleBuild
        {
            assetBundleName = "letitsnow.bundle",
            assetNames = new[] { "Assets/Shaders/ScreenSnow.shader", "Assets/Shaders/SnowMask.shader", "Assets/Shaders/SnowLayer.shader", "Assets/Shaders/SnowShell.shader", "Assets/Shaders/HeightWrite.shader" },
        };
        BuildPipeline.BuildAssetBundles(outDir, new[] { build },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
    }
}
