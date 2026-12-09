using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;

namespace StsVr;

/// <summary>
/// Harmony patches. Each one is applied separately so a failure in one (for example after a game
/// update) only disables that feature.
/// </summary>
internal static class Patches
{
    public static void Apply(Harmony h)
    {
        TryPatch(h, AccessTools.Method(typeof(Viewport), nameof(Viewport.GetMousePosition)),
            postfix: nameof(ViewportMousePostfix));
        TryPatch(h, AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.GetGlobalMousePosition)),
            postfix: nameof(GlobalMousePostfix));
        TryPatch(h, AccessTools.Method(typeof(CanvasItem), nameof(CanvasItem.GetLocalMousePosition)),
            postfix: nameof(LocalMousePostfix));
        TryPatch(h, AccessTools.Method(typeof(NScreenShake), nameof(NScreenShake.Shake)),
            prefix: nameof(ShakePrefix));
        TryPatch(h, AccessTools.Method(typeof(NScreenShake), nameof(NScreenShake.Rumble)),
            prefix: nameof(RumblePrefix));
        TryPatch(h, AccessTools.Method(typeof(NScreenShake), nameof(NScreenShake.AddTrauma)),
            prefix: nameof(TraumaPrefix));
        TryPatch(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Helpers.HandPosHelper), "GetPosition"), postfix: nameof(HandSpreadPostfix));
    }

    private static void TryPatch(Harmony h, MethodBase? target, string? prefix = null, string? postfix = null)
    {
        if (target == null)
        {
            VrLog.Warn($"Patch target not found (prefix={prefix}, postfix={postfix})");
            return;
        }
        try
        {
            h.Patch(target,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(Patches), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(Patches), postfix));
            VrLog.Info($"Patched {target.DeclaringType?.Name}.{target.Name}");
        }
        catch (Exception e)
        {
            VrLog.Warn($"Failed to patch {target.DeclaringType?.Name}.{target.Name}: {e.Message}");
        }
    }

    // ---- Held cards: spread the hand wider so each card is easier to point at in VR ----

    /// <summary>Set when VR holds the cards in a hand (1 = the game's normal spacing).</summary>
    public static float CardSpread = 1f;

    private static void HandSpreadPostfix(ref Vector2 __result)
    {
        if (CardSpread != 1f) __result.X *= CardSpread;
    }

    // ---- Mouse: report the VR pointer position to game code that asks where the mouse is ----

    private static void ViewportMousePostfix(Viewport __instance, ref Vector2 __result)
    {
        if (VrPointer.HasPosition && __instance is Window w && w == VrPointer.RootWindow)
        {
            __result = VrPointer.ViewportPosition;
        }
    }

    private static void GlobalMousePostfix(CanvasItem __instance, ref Vector2 __result)
    {
        if (VrPointer.HasPosition && __instance.GetViewport() == VrPointer.RootWindow)
        {
            __result = __instance.GetCanvasTransform().AffineInverse() * VrPointer.ViewportPosition;
        }
    }

    private static void LocalMousePostfix(CanvasItem __instance, ref Vector2 __result)
    {
        if (VrPointer.HasPosition && __instance.GetViewport() == VrPointer.RootWindow)
        {
            Vector2 global = __instance.GetCanvasTransform().AffineInverse() * VrPointer.ViewportPosition;
            __result = __instance.GetGlobalTransform().AffineInverse() * global;
        }
    }

    // ---- Screen shake: turn into controller rumble, optionally suppress the visual shake ----

    private static bool ShakePrefix(ShakeStrength strength, ShakeDuration duration)
    {
        VrManager.Instance?.OnShake(strength, duration);
        return ModEntry.Config.AllowScreenShake;
    }

    private static bool RumblePrefix(ShakeStrength strength, ShakeDuration duration)
    {
        VrManager.Instance?.OnShake(strength, duration);
        return ModEntry.Config.AllowScreenShake;
    }

    private static bool TraumaPrefix(ShakeStrength strength)
    {
        VrManager.Instance?.OnShake(strength, ShakeDuration.Short);
        return ModEntry.Config.AllowScreenShake;
    }
}
