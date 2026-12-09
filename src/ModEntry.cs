using System;
using System.IO;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace StsVr;

internal static class VrLog
{
    public static void Info(string s) => MegaCrit.Sts2.Core.Logging.Log.Info("[StsVr] " + s);
    public static void Warn(string s) => MegaCrit.Sts2.Core.Logging.Log.Warn("[StsVr] " + s);
    public static void Error(string s) => MegaCrit.Sts2.Core.Logging.Log.Error("[StsVr] " + s);
}

[ModInitializer("Init")]
public static class ModEntry
{
    public static VrConfig Config { get; private set; } = new VrConfig();
    public static Harmony? Harmony { get; private set; }
    public static VrManager? Manager { get; private set; }

    public static void Init()
    {
        try
        {
            string modDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
            Config = VrConfig.Load(modDir);
            VrLog.Info($"Loading from {modDir}");

            Harmony = new Harmony("StsVr");
            Patches.Apply(Harmony);

            // The scene tree may not be running yet; start once the first frame is processed.
            SceneTree tree = (SceneTree)Engine.GetMainLoop();
            Manager = new VrManager(tree, Config);
            tree.ProcessFrame += Manager.OnFirstFrame;
        }
        catch (Exception e)
        {
            VrLog.Error("Init failed: " + e);
        }
    }
}
