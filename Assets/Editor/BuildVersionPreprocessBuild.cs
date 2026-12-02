using System.IO;
using PCRCaculator;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public sealed class BuildVersionPreprocessBuild : IPreprocessBuildWithReport
{
    public int callbackOrder => -100;

    public void OnPreprocessBuild(BuildReport report)
    {
        EnsureBuildVersionResource();
    }

    public static string EnsureBuildVersionResource()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string baseVersion = string.IsNullOrWhiteSpace(PlayerSettings.bundleVersion)
            ? null
            : PlayerSettings.bundleVersion;
        string content = BuildVersionCollector.WriteBuildVersionResource(projectRoot, baseVersion);
        AssetDatabase.ImportAsset(
            BuildVersion.ResourceAssetRelativePath,
            ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        return content;
    }
}
