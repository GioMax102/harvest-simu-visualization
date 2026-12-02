using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Compilación automatizada del ejecutable Windows (StandaloneWindows64).
/// Se mantiene en el espacio de nombres global para permitir su invocación directa desde CLI:
///   Unity -batchmode -quit -projectPath . -executeMethod HarvestBuild.BuildWindows
/// </summary>
public static class HarvestBuild
{
    const string OutputDir = "Builds/Windows";
    const string OutputPath = "Builds/Windows/HarvestSim.exe";

    [MenuItem("Harvest Sim/Construir ejecutable (Windows)")]
    public static void BuildWindows()
    {
        string[] scenes = EditorBuildSettings.scenes
            .Where(s => s.enabled && !string.IsNullOrEmpty(s.path))
            .Select(s => s.path)
            .ToArray();

        if (scenes.Length == 0)
        {
            Debug.LogError("[HarvestBuild] No hay escenas habilitadas en EditorBuildSettings. Agrega al menos una escena antes de compilar.");
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
            return;
        }

        // Configuración del ejecutable solicitada para la entrega.
        PlayerSettings.productName = "Harvest Sim";
        PlayerSettings.companyName = "Equipo Harvest";
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultIsNativeResolution = false;
        PlayerSettings.defaultScreenWidth = 1600;
        PlayerSettings.defaultScreenHeight = 900;
        PlayerSettings.resizableWindow = true;

        Directory.CreateDirectory(OutputDir);

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = OutputPath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        Debug.Log($"[HarvestBuild] Iniciando compilación Windows64 ({scenes.Length} escena(s)) -> {OutputPath}");
        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        if (summary.result == BuildResult.Succeeded)
        {
            double sizeMb = summary.totalSize / (1024.0 * 1024.0);
            Debug.Log(
                $"[HarvestBuild] Compilación exitosa: {summary.outputPath} | " +
                $"Tamaño: {sizeMb:F2} MB | Tiempo: {summary.totalTime.TotalSeconds:F1} s | " +
                $"Advertencias: {summary.totalWarnings}");
        }
        else
        {
            Debug.LogError(
                $"[HarvestBuild] Falló la compilación ({summary.result}): " +
                $"{summary.totalErrors} error(es), {summary.totalWarnings} advertencia(s).");
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
        }
    }
}
