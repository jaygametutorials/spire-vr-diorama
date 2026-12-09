using Godot;

namespace StsVr;

/// <summary>
/// Shows the VR scene in the game's desktop window, for streaming or for people watching.
/// A separate camera follows the player's head smoothly, without roll, so it is calm to watch.
/// The picture sits on top of the normal game in the desktop window only: it is never captured
/// into the VR layers, and the game underneath keeps working as usual.
/// </summary>
public sealed class Spectator
{
    /// <summary>Marks nodes the layer manager must leave alone (desktop-only overlay).</summary>
    public const string DesktopMeta = "stsvr_desktop";

    private readonly VrConfig _cfg;
    private readonly SubViewport _view;
    private readonly Camera3D _cam;
    private readonly CanvasLayer _layer;
    private bool _placed;
    private Vector3 _pos;
    private float _yaw, _pitch;

    public bool Enabled { get; private set; }

    public Spectator(Node root, World3D world, VrConfig cfg)
    {
        _cfg = cfg;
        _view = new SubViewport
        {
            Name = "StsVrSpectator",
            World3D = world,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            GuiDisableInput = true,
            HandleInputLocally = false,
            Msaa3D = Viewport.Msaa.Msaa4X,
            Size = new Vector2I(1600, 900),
        };
        root.AddChild(_view);
        _cam = new Camera3D
        {
            Name = "SpectatorCamera",
            KeepAspect = Camera3D.KeepAspectEnum.Height,
            Fov = Mathf.Clamp(cfg.SpectatorFov, 40f, 120f),
            Near = 0.05f,
            Far = 200f,
            Current = true,
        };
        _view.AddChild(_cam);

        _layer = new CanvasLayer { Name = "StsVrSpectatorOverlay", Layer = 127, Visible = false };
        _layer.SetMeta(DesktopMeta, true);
        var black = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
        black.SetMeta(DesktopMeta, true);
        black.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var pic = new TextureRect
        {
            Texture = _view.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        pic.SetMeta(DesktopMeta, true);
        pic.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _layer.AddChild(black);
        _layer.AddChild(pic);
        root.AddChild(_layer);
        // Desktop only: never part of any VR layer capture.
        black.VisibilityLayer = LayerManager.DesktopOnlyBit;
        pic.VisibilityLayer = LayerManager.DesktopOnlyBit;
    }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        _layer.Visible = on;
        _view.RenderTargetUpdateMode = on ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        _placed = false;
        VrLog.Info(on ? "Spectator view on (F7 = normal game)" : "Spectator view off (F7 = spectator view)");
    }

    public void Toggle() => SetEnabled(!Enabled);

    public void Update(Transform3D head, double dt)
    {
        if (!Enabled) return;

        // Match the desktop window's shape and resolution (capped to keep it cheap).
        Vector2I win = DisplayServer.WindowGetSize();
        if (win.X > 0 && win.Y > 0)
        {
            float s = Mathf.Min(1f, 1920f / win.X);
            var size = new Vector2I(Mathf.Max(64, (int)(win.X * s)), Mathf.Max(64, (int)(win.Y * s)));
            if (_view.Size != size) _view.Size = size;
        }

        Vector3 f = -head.Basis.Z;
        float yaw = Mathf.Atan2(f.X, -f.Z);
        float pitch = Mathf.Asin(Mathf.Clamp(f.Y, -1f, 1f));
        if (!_placed)
        {
            _pos = head.Origin; _yaw = yaw; _pitch = pitch; _placed = true;
        }
        else
        {
            float k = 1f - Mathf.Exp(-Mathf.Max(0.5f, _cfg.SpectatorSmoothing) * (float)dt);
            _pos = _pos.Lerp(head.Origin, k);
            _yaw += Mathf.Wrap(yaw - _yaw, -Mathf.Pi, Mathf.Pi) * k;
            _pitch += (pitch - _pitch) * k;
        }
        float p = Mathf.Clamp(_pitch, -1.2f, 1.2f);
        Vector3 dir = new Vector3(Mathf.Sin(_yaw) * Mathf.Cos(p), Mathf.Sin(p), -Mathf.Cos(_yaw) * Mathf.Cos(p));
        _cam.GlobalTransform = new Transform3D(Basis.LookingAt(dir, Vector3.Up), _pos);
    }
}
