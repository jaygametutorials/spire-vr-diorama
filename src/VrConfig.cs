using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StsVr;

/// <summary>
/// User-tweakable settings, read from StsVr.config.json next to the mod DLL.
/// A file with the defaults is written on first run.
/// </summary>
public class VrConfig
{
    /// <summary>Horizontal angle (degrees) the game's 16:9 picture covers around you.</summary>
    [JsonPropertyName("view_angle_deg")] public float ViewAngleDeg { get; set; } = 100f;

    /// <summary>Elevation (degrees) of the picture's centre relative to your eyes. Negative = lower.</summary>
    [JsonPropertyName("center_elevation_deg")] public float CenterElevationDeg { get; set; } = -6f;

    /// <summary>Distance (m) of the furthest background wall (Layer_01). Layer_00 becomes the 360 sky.</summary>
    [JsonPropertyName("far_layer_distance")] public float FarLayerDistance { get; set; } = 22f;

    /// <summary>Distance (m) of the nearest background wall.</summary>
    [JsonPropertyName("near_layer_distance")] public float NearLayerDistance { get; set; } = 7f;

    /// <summary>Distance (m) of the creature stage.</summary>
    [JsonPropertyName("stage_distance")] public float StageDistance { get; set; } = 4.2f;

    /// <summary>Distance (m) of the background's foreground layer (rocks, grass in front of the stage).</summary>
    [JsonPropertyName("foreground_distance")] public float ForegroundDistance { get; set; } = 3.0f;

    /// <summary>Distance (m) of the UI / cards panel during combat.</summary>
    [JsonPropertyName("ui_distance")] public float UiDistance { get; set; } = 1.9f;

    /// <summary>Distance (m) of the screen outside combat (map, shops, events, menus).</summary>
    [JsonPropertyName("menu_distance")] public float MenuDistance { get; set; } = 3.2f;

    /// <summary>Render scale of the captured UI layer (1 = game resolution). Higher = sharper text.</summary>
    [JsonPropertyName("ui_render_scale")] public float UiRenderScale { get; set; } = 1.5f;

    /// <summary>Render scale of the scene layers.</summary>
    [JsonPropertyName("scene_render_scale")] public float SceneRenderScale { get; set; } = 1.0f;

    /// <summary>Glowing motes drifting around you, tinted from the scene.</summary>
    [JsonPropertyName("ambient_particles")] public bool AmbientParticles { get; set; } = true;

    [JsonPropertyName("ambient_particle_count")] public int AmbientParticleCount { get; set; } = 350;

    /// <summary>Let the game's screen shake move the stage. Off is more comfortable.</summary>
    [JsonPropertyName("allow_screen_shake")] public bool AllowScreenShake { get; set; } = false;

    /// <summary>Vibrate controllers on hits (screen shake events) and clicks.</summary>
    [JsonPropertyName("haptics")] public bool Haptics { get; set; } = true;

    /// <summary>Move the real Windows cursor to where you point (keeps the game's hover logic in sync).</summary>
    [JsonPropertyName("warp_os_cursor")] public bool WarpOsCursor { get; set; } = true;

    /// <summary>Texture alpha is premultiplied (fixes dark/bright fringes if they appear).</summary>
    [JsonPropertyName("premultiplied_alpha")] public bool PremultipliedAlpha { get; set; } = false;

    /// <summary>Without a headset: save preview PNGs of the 3D diorama to the preview folder.</summary>
    [JsonPropertyName("desktop_preview")] public bool DesktopPreview { get; set; } = true;

    /// <summary>Seconds between automatic preview snapshots (0 = only on F9).</summary>
    [JsonPropertyName("preview_interval")] public float PreviewInterval { get; set; } = 0f;

    /// <summary>Hold your hand of cards above the right controller during fights; point with the left hand to play them.</summary>
    [JsonPropertyName("cards_in_hand")] public bool CardsInHand { get; set; } = true;

    /// <summary>Which hand holds the cards: "left" (default) or "right". The other hand points.</summary>
    [JsonPropertyName("cards_hand")] public string CardsHand { get; set; } = "left";

    /// <summary>How much wider the game spreads the cards in your hand (1 = normal).</summary>
    [JsonPropertyName("card_spread")] public float CardSpread { get; set; } = 1.25f;

    /// <summary>Width (m) of the fan of cards held above the right controller.</summary>
    [JsonPropertyName("hand_panel_width")] public float HandPanelWidth { get; set; } = 0.5f;

    /// <summary>Render scale of the held cards (higher = sharper card text).</summary>
    [JsonPropertyName("hand_render_scale")] public float HandRenderScale { get; set; } = 2.0f;

    /// <summary>Top bar (HP, gold, potions, relics): "smooth" follows your view with a slight lag, "locked" is fixed to your view, "off" leaves it in the scene.</summary>
    [JsonPropertyName("hud_follow")] public string HudFollow { get; set; } = "smooth";

    /// <summary>Distance (m), width (m) and height above your gaze (degrees) of the following top bar.</summary>
    [JsonPropertyName("hud_distance")] public float HudDistance { get; set; } = 1.3f;
    [JsonPropertyName("hud_width")] public float HudWidth { get; set; } = 1.5f;
    [JsonPropertyName("hud_elevation_deg")] public float HudElevationDeg { get; set; } = 21f;

    /// <summary>The HUD only turns with you once you look this many degrees away from it (smooth mode).</summary>
    [JsonPropertyName("hud_deadzone_deg")] public float HudDeadzoneDeg { get; set; } = 15f;

    /// <summary>How much bigger than the stage the background appears (1 = same size). It grows around the floor line so characters stay on the ground.</summary>
    [JsonPropertyName("background_scale")] public float BackgroundScale { get; set; } = 1.35f;

    /// <summary>Height in the picture (0 = top, 1 = bottom) of the floor the characters stand on; the background grows around it.</summary>
    [JsonPropertyName("floor_line")] public float FloorLine { get; set; } = 0.66f;

    /// <summary>In VR, show a steady view of the VR scene in the desktop window (for streaming). F7 switches it with the normal game.</summary>
    [JsonPropertyName("spectator_view")] public bool SpectatorView { get; set; } = true;

    /// <summary>Field of view (degrees) and smoothing (higher = follows your head faster) of the spectator view.</summary>
    [JsonPropertyName("spectator_fov")] public float SpectatorFov { get; set; } = 80f;
    [JsonPropertyName("spectator_smoothing")] public float SpectatorSmoothing { get; set; } = 4f;

    /// <summary>Settings format version, used to move old installs to new defaults.</summary>
    [JsonPropertyName("config_version")] public int ConfigVersion { get; set; } = 0;

    [JsonIgnore] public string ModDir { get; private set; } = "";

    public static VrConfig Load(string modDir)
    {
        string path = Path.Combine(modDir, "StsVr.config.json");
        VrConfig cfg = new VrConfig();
        var opts = new JsonSerializerOptions { WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        try
        {
            if (File.Exists(path))
            {
                cfg = JsonSerializer.Deserialize<VrConfig>(File.ReadAllText(path), opts) ?? new VrConfig();
            }
            if (cfg.ConfigVersion < 2)
            {
                // v2: closer to the action (characters ~2.6 m instead of 4.2 m) and a wider scene.
                cfg.ViewAngleDeg = 115f;
                cfg.FarLayerDistance = 14f;
                cfg.NearLayerDistance = 4.5f;
                cfg.StageDistance = 2.6f;
                cfg.ForegroundDistance = 2.1f;
                cfg.UiDistance = 1.6f;
                cfg.MenuDistance = 2.6f;
                cfg.ConfigVersion = 2;
            }
            if (cfg.ConfigVersion < 3)
            {
                // v3: background further away and larger.
                cfg.FarLayerDistance = 30f;
                cfg.NearLayerDistance = 7f;
                cfg.BackgroundScale = 1.35f;
                cfg.ConfigVersion = 3;
            }
            if (cfg.ConfigVersion < 4)
            {
                // v4: cards in the left hand, bigger and spread out; a lower, calmer HUD; smaller background.
                cfg.CardsHand = "left";
                cfg.HandPanelWidth = 0.75f;
                cfg.CardSpread = 1.25f;
                cfg.HudElevationDeg = 14f;
                cfg.HudDistance = 1.15f;
                cfg.HudWidth = 1.25f;
                cfg.BackgroundScale = 1.15f;
                cfg.ConfigVersion = 4;
            }
            // Always rewrite so new settings appear with their defaults.
            File.WriteAllText(path, JsonSerializer.Serialize(cfg, opts));
        }
        catch (Exception e)
        {
            VrLog.Warn($"Could not read/write config {path}: {e.Message}. Using defaults.");
        }
        cfg.ModDir = modDir;
        return cfg;
    }
}
