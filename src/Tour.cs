using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using DevCon = MegaCrit.Sts2.Core.DevConsole.DevConsole;

namespace StsVr;

/// <summary>
/// Automatic screen tour for testing: started by a "tour.flag" file in the mod folder.
/// Continues the run, then uses the game's own developer console commands to visit every act's
/// fights, shops, rest sites and treasure rooms, every ancient and every event, saving preview
/// renders and node dumps of each. Quits the game when done. Only meant for development.
/// </summary>
public sealed class Tour
{
    private readonly VrManager _vr;
    private readonly SceneTree _tree;
    private readonly string _dir;
    private readonly List<string> _index = new();
    public bool Running { get; private set; }

    public Tour(VrManager vr, SceneTree tree, string modDir)
    {
        _vr = vr;
        _tree = tree;
        _dir = modDir;
    }

    public static bool Requested(string modDir) => File.Exists(Path.Combine(modDir, "tour.flag"));

    public async void Start()
    {
        Running = true;
        string flag = Path.Combine(_dir, "tour.flag");
        string only = File.ReadAllText(flag).Trim().ToLowerInvariant();
        File.Delete(flag);
        Directory.CreateDirectory(Path.Combine(_dir, "tour"));
        try
        {
            await Run(only);
        }
        catch (Exception e)
        {
            VrLog.Error("Tour failed: " + e);
        }
        File.WriteAllLines(Path.Combine(_dir, "tour", "index.txt"), _index);
        File.WriteAllText(Path.Combine(_dir, "tour", "done.txt"), DateTime.Now.ToString("s"));
        VrLog.Info("Tour finished, quitting.");
        await Wait(1);
        _tree.Quit();
    }

    private bool Want(string only, string section) => only.Length == 0 || only.Contains(section);

    private async Task Run(string only)
    {
        // Main menu.
        for (int i = 0; i < 240 && NGame.Instance?.RootSceneContainer?.CurrentScene is not NMainMenu; i++) await Wait(0.5);
        await Wait(5);
        await Capture("menu");

        if (NGame.Instance?.RootSceneContainer?.CurrentScene is NMainMenu menu)
        {
            MethodInfo? m = typeof(NMainMenu).GetMethod("OnContinueButtonPressed", BindingFlags.Instance | BindingFlags.NonPublic);
            m?.Invoke(menu, new object?[] { null });
        }
        for (int i = 0; i < 120 && !(RunManager.Instance?.IsInProgress ?? false); i++) await Wait(0.5);
        if (!(RunManager.Instance?.IsInProgress ?? false)) { VrLog.Error("Tour: no run to continue."); return; }
        await Wait(8);
        await Capture("run_start");

        var con = new DevCon(true);

        if (only == "quick")
        {
            // Short check of the fight layout: held cards, following HUD, the map.
            await Cmd(con, "room Monster", 8);
            await Capture("quick_combat");
            await OpenMap("quick_map");
            return;
        }

        if (Want(only, "act"))
        {
            bool firstAct = true;
            foreach (ActModel act in ModelDb.Acts.ToList())
            {
                string a = act.Id.Entry.ToLowerInvariant();
                await Cmd(con, $"act {act.Id.Entry}", 6);
                await OpenMap($"{a}_map");
                foreach (string rt in new[] { "Monster", "Elite", "Boss", "Shop", "RestSite", "Treasure" })
                {
                    // Only one unopened chest can exist at a time.
                    if (rt == "Treasure" && !firstAct) continue;
                    await Cmd(con, $"room {rt}", 8);
                    await Capture($"{a}_{rt.ToLowerInvariant()}");
                }
                firstAct = false;
            }
        }
        if (Want(only, "ancient"))
        {
            foreach (AncientEventModel anc in ModelDb.AllAncients.ToList())
            {
                await Cmd(con, $"ancient {anc.Id.Entry}", 8);
                await Capture($"ancient_{anc.Id.Entry.ToLowerInvariant()}");
            }
        }
        if (Want(only, "event"))
        {
            foreach (EventModel ev in ModelDb.AllEvents.ToList())
            {
                await Cmd(con, $"event {ev.Id.Entry}", 7);
                await Capture($"event_{ev.Id.Entry.ToLowerInvariant()}");
            }
        }
    }

    private async Task Cmd(DevCon con, string line, double settle)
    {
        try
        {
            var r = con.ProcessCommand(line);
            VrLog.Info($"Tour: {line} -> {r.success} {r.msg}");
            if (r.task != null)
            {
                for (int i = 0; i < 60 && !r.task.IsCompleted; i++) await Wait(0.25);
            }
        }
        catch (Exception e)
        {
            VrLog.Warn($"Tour command '{line}' failed: {e.Message}");
        }
        await Wait(settle);
    }

    private async Task OpenMap(string tag)
    {
        try
        {
            NMapScreen.Instance?.Open();
            await Wait(3);
            await Capture(tag);
            NMapScreen.Instance?.Close(false);
            await Wait(1);
        }
        catch (Exception e)
        {
            VrLog.Warn("Tour map failed: " + e.Message);
        }
    }

    private async Task Capture(string tag)
    {
        _index.Add($"{tag}\t{_vr.Layers.SceneKind}");
        _vr.Layers.DumpCurrent(Path.Combine(_dir, "tour", tag + ".txt"));
        _vr.SavePreview(tag, Path.Combine(_dir, "tour"));
        for (int i = 0; i < 200 && _vr.PreviewBusy; i++) await Frame();
    }

    private async Task Frame() => await _tree.ToSignal(_tree, SceneTree.SignalName.ProcessFrame);

    private async Task Wait(double s) => await _tree.ToSignal(_tree.CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
}
