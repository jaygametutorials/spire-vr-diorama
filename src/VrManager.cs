using System;
using System.IO;
using System.Text;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;

namespace StsVr;

/// <summary>Where the VR pointer is, for the mouse-position patches.</summary>
public static class VrPointer
{
    public static bool HasPosition;
    public static Vector2 ViewportPosition;
    public static Window? RootWindow;
}

/// <summary>
/// Owns everything: XR startup, the 3D rig, the diorama, controller input and debug tools.
/// Driven from SceneTree.ProcessFrame because mod assemblies cannot register Godot script classes.
/// </summary>
public sealed class VrManager
{
    public static VrManager? Instance { get; private set; }

    private readonly SceneTree _tree;
    private readonly VrConfig _cfg;
    private Window _root = null!;
    private XRInterface? _xr;
    private bool _xrOn;

    private SubViewport _view3d = null!;
    private Node3D _world = null!;
    private XROrigin3D? _origin;
    private XRController3D? _left, _right;
    private Camera3D? _previewCam;
    private Node3D? _head;
    private Spectator? _spectator;
    private bool _f7;
    private LayerManager _layers = null!;
    private Diorama _diorama = null!;
    private Ambience _ambience = null!;

    // Pointer visuals
    private MeshInstance3D _laser = null!, _cursor = null!;
    private XRController3D? _activeHand;

    // Input state
    private Vector2 _lastWinPos = new(-1, -1);
    private MouseButtonMask _buttons;
    private readonly HandState _lState = new(), _rState = new();
    private double _scrollCooldown;
    private double _time;
    private double _recenterAt = 1.5;
    private bool _started;
    private int _lastGen = -1;
    private double _snapAt = -1;
    private bool _f8, _f9, _f10;

    private sealed class HandState
    {
        public bool Trigger, Grip, Ax, By, Stick, Menu;
        public double AxHeld, StickHeld;
        public bool AxFired, StickFired;
    }

    public VrManager(SceneTree tree, VrConfig cfg)
    {
        _tree = tree;
        _cfg = cfg;
        Instance = this;
    }

    public void OnFirstFrame()
    {
        if (_started) return;
        _started = true;
        _tree.ProcessFrame -= OnFirstFrame;
        try
        {
            Start();
            _tree.ProcessFrame += OnFrame;
        }
        catch (Exception e)
        {
            VrLog.Error("Start failed: " + e);
        }
    }

    private void Start()
    {
        _root = _tree.Root;
        VrPointer.RootWindow = _root;

        _xr = XRServer.FindInterface("OpenXR");
        if (_xr != null && !_xr.IsInitialized())
        {
            VrLog.Info("OpenXR not initialised at startup (is override.cfg installed?). Trying now...");
            try { _xr.Initialize(); } catch (Exception e) { VrLog.Warn("Late OpenXR init failed: " + e.Message); }
        }
        _xrOn = _xr != null && _xr.IsInitialized() && !Tour.Requested(_cfg.ModDir); // tours render previews on the desktop
        VrLog.Info(_xrOn ? "OpenXR is running - VR mode" : "No OpenXR session - desktop preview mode");

        _layers = new LayerManager(_root, _cfg);
        if (_cfg.CardsInHand && (_xrOn || Tour.Requested(_cfg.ModDir))) Patches.CardSpread = Mathf.Clamp(_cfg.CardSpread, 0.8f, 1.6f);

        _view3d = new SubViewport
        {
            Name = "StsVrWorld",
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            GuiDisableInput = true,
            HandleInputLocally = false,
            Msaa3D = Viewport.Msaa.Msaa4X,
            Size = new Vector2I(1600, 900),
        };
        _root.AddChild(_view3d);
        _world = new Node3D { Name = "StsVrRoot" };
        _view3d.AddChild(_world);

        _diorama = new Diorama(_world, _cfg, _layers, _root.UseHdr2D);
        _ambience = new Ambience(_world, _cfg);
        _diorama.SetAmbience(_ambience);
        BuildPointer();

        if (_xrOn)
        {
            _origin = new XROrigin3D { Name = "XROrigin" };
            _world.AddChild(_origin);
            var cam = new XRCamera3D { Name = "XRCamera", Near = 0.05f, Far = 200f };
            _origin.AddChild(cam);
            _head = cam;
            _left = MakeController("left_hand");
            _right = MakeController("right_hand");
            _activeHand = _right;
            _view3d.UseXR = true;
            cam.Current = true;
            _origin.Current = true;
            try { _xr!.Connect("pose_recentered", Callable.From(Recenter)); } catch { /* not all runtimes */ }
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        }
        else
        {
            _previewCam = new Camera3D
            {
                Name = "PreviewCamera",
                KeepAspect = Camera3D.KeepAspectEnum.Width,
                Fov = 110f,
                Near = 0.05f,
                Far = 200f,
                Current = true,
            };
            _world.AddChild(_previewCam);
            _head = _previewCam;
        }
        _spectator = new Spectator(_root, _view3d.FindWorld3D(), _cfg);
        if (_xrOn && _cfg.SpectatorView) _spectator.SetEnabled(true);
        Directory.CreateDirectory(Path.Combine(_cfg.ModDir, "preview"));
        VrLog.Info("Started. F8 = dump scene tree, F9 = save preview images, F10 = recenter, F7 = spectator view.");
        if (!_xrOn && Tour.Requested(_cfg.ModDir))
        {
            VrLog.Info("Tour requested: visiting every screen automatically.");
            _tour = new Tour(this, _tree, _cfg.ModDir);
            _tour.Start();
        }
    }

    private XRController3D MakeController(string tracker)
    {
        var c = new XRController3D { Name = tracker, Tracker = tracker, Pose = "aim" };
        _origin!.AddChild(c);
        var body = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.022f, Height = 0.13f },
            MaterialOverride = new ShaderMaterial { Shader = new Shader { Code = Shaders.Controller } },
            RotationDegrees = new Vector3(-90, 0, 0),
            Position = new Vector3(0, -0.01f, 0.05f),
        };
        c.AddChild(body);
        return c;
    }

    private void BuildPointer()
    {
        var solid = new Shader { Code = Shaders.Solid };
        var laserMat = new ShaderMaterial { Shader = solid, RenderPriority = 120 };
        laserMat.SetShaderParameter("color", new Color(1f, 0.85f, 0.55f, 0.45f));
        _laser = new MeshInstance3D { Name = "Laser", Mesh = new BoxMesh { Size = new Vector3(0.004f, 0.004f, 1f) }, MaterialOverride = laserMat, Visible = false };
        _world.AddChild(_laser);
        var curMat = new ShaderMaterial { Shader = solid, RenderPriority = 121 };
        curMat.SetShaderParameter("color", new Color(1f, 0.95f, 0.8f, 0.95f));
        _cursor = new MeshInstance3D { Name = "Cursor", Mesh = new SphereMesh { Radius = 0.012f, Height = 0.024f }, MaterialOverride = curMat, Visible = false };
        _world.AddChild(_cursor);
    }

    // ------------------------------------------------------------------ frame loop

    private void OnFrame()
    {
        try
        {
            double dt = _tree.Root.GetProcessDeltaTime();
            _time += dt;
            _layers.Update();
            _diorama.Update();
            if (_head != null)
            {
                Transform3D head = _head.GlobalTransform;
                Transform3D? hand = null;
                if (_xrOn) { XRController3D? ch = CardsHandCtrl; if (ch != null && ch.GetHasTrackingData()) hand = ch.GlobalTransform; }
                else hand = head * new Transform3D(Basis.Identity, new Vector3(0.2f, -0.42f, -0.5f));
                _diorama.UpdateAttached(head, hand, dt, _xrOn && !string.Equals(_cfg.HudFollow, "locked", StringComparison.OrdinalIgnoreCase));
                _spectator?.Update(head, dt);
            }
            _ambience.Update();

            if (_xrOn)
            {
                if (_recenterAt > 0 && _time >= _recenterAt) { _recenterAt = -1; Recenter(); }
                UpdateControllers(dt);
                if ((int)_time % 5 == 0 && DisplayServer.WindowGetVsyncMode() != DisplayServer.VSyncMode.Disabled)
                    DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            }
            else if (_cfg.DesktopPreview)
            {
                if (_tour == null) AutoSnapshots();
                PumpPreview();
            }
            DebugKeys();
        }
        catch (Exception e)
        {
            VrLog.Error("Frame error: " + e);
        }
    }

    public void Recenter()
    {
        if (!_xrOn) return;
        XRServer.CenterOnHmd(XRServer.RotationMode.ResetButKeepTilt, false);
        VrLog.Info("Recentered");
        Pulse(_left, 0.3, 0.08);
        Pulse(_right, 0.3, 0.08);
    }

    // ------------------------------------------------------------------ controllers & pointer

    private void UpdateControllers(double dt)
    {
        // Fights with held cards: the right hand holds the cards, the left hand points.
        XRController3D? pointer = CardsHandCtrl == _left ? _right : _left;
        if (CardsMode && pointer != null && pointer.GetIsActive()) _activeHand = pointer;
        HandleHand(_right, _rState, dt);
        HandleHand(_left, _lState, dt);

        XRController3D? hand = _activeHand;
        if (hand == null || !hand.GetHasTrackingData())
        {
            _laser.Visible = _cursor.Visible = false;
            return;
        }

        Transform3D t = hand.GlobalTransform;
        Vector3 o = t.Origin, d = -t.Basis.Z.Normalized();
        bool onScreen = _diorama.Pick(o, d, out Vector2 vp, out Vector3 hit);

        float len = onScreen ? o.DistanceTo(hit) : 3f;
        _laser.Visible = true;
        _laser.GlobalTransform = new Transform3D(t.Basis.Orthonormalized() * Basis.FromScale(new Vector3(1, 1, len)),o + d * (len * 0.5f));
        _cursor.Visible = onScreen;

        if (onScreen)
        {
            _cursor.GlobalPosition = hit - d * 0.01f;
            VrPointer.ViewportPosition = vp;
            VrPointer.HasPosition = true;
            SendMotion(vp);
        }
    }

    private void HandleHand(XRController3D? c, HandState s, double dt)
    {
        if (c == null || !c.GetIsActive()) return;

        bool trig = c.IsButtonPressed("trigger_click") || c.GetFloat("trigger") > 0.6f;
        bool grip = c.IsButtonPressed("grip_click") || c.GetFloat("grip") > 0.7f;
        bool ax = c.IsButtonPressed("ax_button");
        bool by = c.IsButtonPressed("by_button");
        bool stick = c.IsButtonPressed("primary_click");
        bool menu = c.IsButtonPressed("menu_button");
        Vector2 stickV = c.GetVector2("primary");

        if (CardsMode && c == CardsHandCtrl)
        {
            // Trigger on the hand holding the cards: right click (cancels a selected card).
            if (trig != s.Trigger) SendButton(MouseButton.Right, trig);
        }
        else         if (trig && !s.Trigger)
        {
            if (_activeHand != c)
            {
                _activeHand = c; // switch pointer hand; this press only selects the hand
                Pulse(c, 0.2, 0.04);
            }
            else
            {
                SendButton(MouseButton.Left, true);
                Pulse(c, 0.15, 0.03);
            }
        }
        else if (!trig && s.Trigger && _activeHand == c)
        {
            SendButton(MouseButton.Left, false);
        }

        if (grip != s.Grip && _activeHand == c) SendButton(MouseButton.Right, grip);
        if (by && !s.By) SendAction("ui_cancel");

        // A/X: hold to end turn (avoids accidental presses)
        if (ax) { s.AxHeld += dt; if (!s.AxFired && s.AxHeld > 0.45) { s.AxFired = true; SendAction("ui_end_turn"); Pulse(c, 0.6, 0.12); } }
        else { s.AxHeld = 0; s.AxFired = false; }

        // Thumbstick click held / left menu button: recenter
        if (stick) { s.StickHeld += dt; if (!s.StickFired && s.StickHeld > 0.6) { s.StickFired = true; Recenter(); } }
        else { s.StickHeld = 0; s.StickFired = false; }
        if (menu && !s.Menu) Recenter();

        // Thumbstick up/down: scroll
        if (_activeHand == c)
        {
            _scrollCooldown -= dt;
            if (Mathf.Abs(stickV.Y) > 0.5f && _scrollCooldown <= 0)
            {
                SendScroll(stickV.Y > 0 ? MouseButton.WheelUp : MouseButton.WheelDown);
                _scrollCooldown = 0.14 - 0.08 * (Mathf.Abs(stickV.Y) - 0.5f) * 2f;
            }
        }

        s.Trigger = trig; s.Grip = grip; s.Ax = ax; s.By = by; s.Stick = stick; s.Menu = menu;
    }

    private bool CardsMode => _cfg.CardsInHand && _layers.HasHand;
    private XRController3D? CardsHandCtrl => string.Equals(_cfg.CardsHand, "right", StringComparison.OrdinalIgnoreCase) ? _right : _left;

    private Vector2 ToWindow(Vector2 vp) => _root.GetFinalTransform() * vp;

    private void SendMotion(Vector2 vp)
    {
        Vector2 win = ToWindow(vp);
        if (_lastWinPos.DistanceSquaredTo(win) < 0.25f) return;
        var ev = new InputEventMouseMotion
        {
            Position = win,
            GlobalPosition = win,
            Relative = _lastWinPos.X < 0 ? Vector2.Zero : win - _lastWinPos,
            ButtonMask = _buttons,
        };
        _lastWinPos = win;
        Input.ParseInputEvent(ev);
        if (_cfg.WarpOsCursor && DisplayServer.WindowIsFocused()) Input.WarpMouse(win);
    }

    private void SendButton(MouseButton b, bool pressed)
    {
        MouseButtonMask m = b == MouseButton.Left ? MouseButtonMask.Left : b == MouseButton.Right ? MouseButtonMask.Right : 0;
        _buttons = pressed ? _buttons | m : _buttons & ~m;
        Vector2 win = _lastWinPos.X < 0 ? ToWindow(VrPointer.ViewportPosition) : _lastWinPos;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = pressed, Position = win, GlobalPosition = win, ButtonMask = _buttons });
    }

    private void SendScroll(MouseButton wheel)
    {
        Vector2 win = _lastWinPos.X < 0 ? ToWindow(VrPointer.ViewportPosition) : _lastWinPos;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = wheel, Pressed = true, Factor = 1f, Position = win, GlobalPosition = win, ButtonMask = _buttons });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = wheel, Pressed = false, Factor = 1f, Position = win, GlobalPosition = win, ButtonMask = _buttons });
    }

    private static void SendAction(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true, Strength = 1f });
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
    }

    // ------------------------------------------------------------------ haptics

    private void Pulse(XRController3D? c, double amp, double dur)
    {
        if (!_cfg.Haptics || c == null || !_xrOn) return;
        try { c.TriggerHapticPulse("haptic", 0, amp, dur, 0); } catch { /* ignore */ }
    }

    public void OnShake(ShakeStrength strength, ShakeDuration duration)
    {
        double amp = strength switch
        {
            ShakeStrength.VeryWeak => 0.15, ShakeStrength.Weak => 0.3, ShakeStrength.Medium => 0.5,
            ShakeStrength.Strong => 0.8, ShakeStrength.TooMuch => 1.0, _ => 0,
        };
        double dur = duration switch { ShakeDuration.Short => 0.12, ShakeDuration.Normal => 0.25, ShakeDuration.Long => 0.45, ShakeDuration.Forever => 0.6, _ => 0.1 };
        if (amp <= 0) return;
        Pulse(_left, amp, dur);
        Pulse(_right, amp, dur);
    }

    // ------------------------------------------------------------------ debug & preview

    private void AutoSnapshots()
    {
        // Snapshot a couple of seconds after each layer change, and on an interval if configured.
        if (_layers.Generation != _lastGen) { _lastGen = _layers.Generation; _snapAt = _time + 2.5; }
        if (_snapAt > 0 && _time >= _snapAt) { _snapAt = -1; SavePreview(_layers.SceneKind); SaveLayers(_layers.SceneKind); }
        if (_cfg.PreviewInterval > 0 && (int)(_time / _cfg.PreviewInterval) != (int)((_time - _tree.Root.GetProcessDeltaTime()) / _cfg.PreviewInterval))
            SavePreview("interval");
    }

    private void DebugKeys()
    {
        bool f8 = Input.IsKeyPressed(Key.F8), f9 = Input.IsKeyPressed(Key.F9), f10 = Input.IsKeyPressed(Key.F10);
        if (f8 && !_f8) DumpTree();
        if (f9 && !_f9) { SavePreview("manual"); SaveLayers("manual"); }
        if (f10 && !_f10) Recenter();
        bool f7 = Input.IsKeyPressed(Key.F7);
        if (f7 && !_f7) _spectator?.Toggle();
        _f7 = f7;
        _f8 = f8; _f9 = f9; _f10 = f10;
    }

    /// <summary>Render the diorama from a few viewpoints to PNG (desktop preview mode only).</summary>
    private readonly System.Collections.Generic.Queue<(string file, Vector3 pos, Vector3 rot)> _shots = new();
    private (string file, Vector3 pos, Vector3 rot)? _curShot;
    private int _shotWait;

    /// <summary>Queue renders of the diorama from a few viewpoints; one per few frames.</summary>
    public LayerManager Layers => _layers;
    public bool PreviewBusy => _shots.Count > 0 || _curShot != null;
    private Tour? _tour;

    private void SavePreview(string tag) => SavePreview(tag, Path.Combine(_cfg.ModDir, "preview"));

    public void SavePreview(string tag, string dir)
    {
        if (_previewCam == null) return;
        _shots.Enqueue((Path.Combine(dir, $"{tag}_center.png"), Vector3.Zero, Vector3.Zero));
        _shots.Enqueue((Path.Combine(dir, $"{tag}_lean.png"), new Vector3(0.45f, 0.1f, 0.15f), new Vector3(0, -12, 0)));
        _shots.Enqueue((Path.Combine(dir, $"{tag}_left.png"), Vector3.Zero, new Vector3(0, 80, 0)));
        _shots.Enqueue((Path.Combine(dir, $"{tag}_behind.png"), Vector3.Zero, new Vector3(0, 180, 0)));
        _shots.Enqueue((Path.Combine(dir, $"{tag}_up.png"), Vector3.Zero, new Vector3(40, 0, 0)));
        _shots.Enqueue((Path.Combine(dir, $"{tag}_down.png"), Vector3.Zero, new Vector3(-45, 0, 0)));
    }

    private void PumpPreview()
    {
        if (_previewCam == null) return;
        if (_curShot == null)
        {
            if (_shots.Count == 0) return;
            _curShot = _shots.Dequeue();
            _previewCam.Position = _curShot.Value.pos;
            _previewCam.RotationDegrees = _curShot.Value.rot;
            _shotWait = 3;
            return;
        }
        if (--_shotWait > 0) return;
        try { _view3d.GetTexture().GetImage().SavePng(_curShot.Value.file); }
        catch (Exception e) { VrLog.Warn("Preview save failed: " + e.Message); }
        _curShot = null;
        if (_shots.Count == 0)
        {
            _previewCam.Position = Vector3.Zero;
            _previewCam.RotationDegrees = Vector3.Zero;
            if (_tour == null)             VrLog.Info("Saved preview images to " + Path.Combine(_cfg.ModDir, "preview"));
        }
    }

    private void SaveLayers(string tag)
    {
        string dir = Path.Combine(_cfg.ModDir, "preview");
        foreach (CaptureView c in _layers.All())
        {
            try { c.View.GetTexture().GetImage().SavePng(Path.Combine(dir, $"{tag}_layer_{c.Name}.png")); }
            catch (Exception e) { VrLog.Warn($"Could not save layer {c.Name}: {e.Message}"); }
        }
    }

    public static string DescribeTree(Node top, int maxDepth)
    {
        var sb = new StringBuilder();
        void Walk(Node n, int depth)
        {
            if (depth > maxDepth) return;
            sb.Append(' ', depth * 2).Append(n.Name).Append(" [").Append(n.GetClass());
            if (n.GetScript().Obj is Script s) sb.Append(" ").Append(System.IO.Path.GetFileNameWithoutExtension(s.ResourcePath));
            sb.Append(']');
            if (n is CanvasItem ci) sb.Append(" vis=").Append(ci.Visible ? 1 : 0).Append(" layer=0x").Append(ci.VisibilityLayer.ToString("X"));
            if (n is Control ctl) sb.Append(" rect=").Append(ctl.GetGlobalRect());
            sb.AppendLine();
            foreach (Node ch in n.GetChildren()) Walk(ch, depth + 1);
        }
        Walk(top, 0);
        return sb.ToString();
    }

    private void DumpTree()
    {
        string text = DescribeTree(_root, 14);
        string path = Path.Combine(_cfg.ModDir, "scene_dump.txt");
        File.WriteAllText(path, text);
        VrLog.Info("Scene tree written to " + path);
    }
}
