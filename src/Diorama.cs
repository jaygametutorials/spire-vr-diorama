using System;
using System.Collections.Generic;
using Godot;

namespace StsVr;

/// <summary>A curved panel (a slice of a cylinder centred on the player) showing one captured layer.</summary>
public sealed class Panel
{
    public readonly MeshInstance3D Mesh;
    public readonly ShaderMaterial Material;
    private float _radius = -1, _arc = -1, _aspect = -1, _tanElev = 99;
    private bool _wrap;

    public Panel(Node3D parent, string name, Shader shader, int priority)
    {
        Material = new ShaderMaterial { Shader = shader, RenderPriority = priority };
        Mesh = new MeshInstance3D { Name = name, MaterialOverride = Material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        parent.AddChild(Mesh);
    }

    public bool Visible
    {
        get => Mesh.Visible;
        set => Mesh.Visible = value;
    }

    public void SetTexture(Texture2D tex) => Material.SetShaderParameter("tex", tex);

    /// <summary>Rebuild the cylinder geometry if any parameter changed.</summary>
    public void Shape(float radius, float arcW, float aspect, float tanElev0, bool wrap, float edgeX, float edgeY)
    {
        Material.SetShaderParameter("mirror", wrap);
        Material.SetShaderParameter("edge_fade_x", wrap ? 0f : edgeX);
        Material.SetShaderParameter("edge_fade_y", edgeY);
        if (Mathf.IsEqualApprox(radius, _radius) && Mathf.IsEqualApprox(arcW, _arc) && Mathf.IsEqualApprox(aspect, _aspect)
            && Mathf.IsEqualApprox(tanElev0, _tanElev) && wrap == _wrap)
        {
            return;
        }
        _radius = radius; _arc = arcW; _aspect = aspect; _tanElev = tanElev0; _wrap = wrap;
        Mesh.Mesh = BuildCylinder(radius, arcW, aspect, tanElev0, wrap);
    }

    /// <summary>
    /// Inner surface of a cylinder. u follows azimuth (u=0.5 straight ahead); v follows height
    /// so that y/r maps linearly to v, the same mapping the sky shader uses.
    /// </summary>
    public static ArrayMesh BuildCylinder(float r, float arcW, float aspect, float tanElev0, bool wrap)
    {
        float span = wrap ? Mathf.Tau : arcW;
        int segs = Math.Max(8, (int)Mathf.Ceil(Mathf.RadToDeg(span) / 1.5f));
        float h = r * arcW * aspect;          // height of the picture at this radius
        float yc = r * tanElev0;              // height of the picture centre
        float yTop = yc + h * 0.5f, yBot = yc - h * 0.5f;

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var norms = new List<Vector3>();
        var idx = new List<int>();
        for (int i = 0; i <= segs; i++)
        {
            float t = (float)i / segs;
            float az = -span * 0.5f + span * t;
            float x = r * Mathf.Sin(az), z = -r * Mathf.Cos(az);
            float u = az / arcW + 0.5f;
            Vector3 n = new Vector3(-Mathf.Sin(az), 0, Mathf.Cos(az));
            verts.Add(new Vector3(x, yTop, z)); uvs.Add(new Vector2(u, 0)); norms.Add(n);
            verts.Add(new Vector3(x, yBot, z)); uvs.Add(new Vector2(u, 1)); norms.Add(n);
            if (i < segs)
            {
                int a = i * 2;
                idx.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Normal] = norms.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        mesh.CustomAabb = new Aabb(new Vector3(-r - 1, yBot - 1, -r - 1), new Vector3(2 * r + 2, (yTop - yBot) + 2, 2 * r + 2));
        return mesh;
    }

    /// <summary>
    /// Intersect a ray with the cylinder of this radius and convert the hit to picture UV.
    /// Returns false if the ray misses or the hit lies outside the picture.
    /// </summary>
    public static bool RayToUv(Vector3 o, Vector3 d, float r, float arcW, float aspect, float tanElev0, out Vector2 uv, out Vector3 hit)
    {
        uv = default; hit = default;
        float a = d.X * d.X + d.Z * d.Z;
        if (a < 1e-6f) return false;
        float b = 2f * (o.X * d.X + o.Z * d.Z);
        float c = o.X * o.X + o.Z * o.Z - r * r;
        float disc = b * b - 4 * a * c;
        if (disc < 0) return false;
        float t = (-b + Mathf.Sqrt(disc)) / (2 * a); // far root: we are inside the cylinder
        if (t <= 0) return false;
        hit = o + d * t;
        float az = Mathf.Atan2(hit.X, -hit.Z);
        float u = az / arcW + 0.5f;
        float v = 0.5f - (hit.Y / r - tanElev0) / (arcW * aspect);
        uv = new Vector2(u, v);
        return u >= 0 && u <= 1 && v >= 0 && v <= 1;
    }
}

/// <summary>Builds and updates the whole 3D world shown in the headset.</summary>
public sealed class Diorama
{
    private readonly VrConfig _cfg;
    private readonly LayerManager _layers;
    private readonly Node3D _root;
    private readonly Shader _panelShader;
    private readonly ShaderMaterial _skyMat;
    private readonly Panel _ui, _stage, _fg, _uiAdd, _stageAdd, _fgAdd;
    private readonly List<Panel> _bg = new();
    private readonly List<Panel> _bgAdd = new();
    private readonly Shader _addShader;
    private readonly QuadPanel _hand, _handAdd, _hud, _hudAdd;
    private Vector3 _hudPos;
    private Quaternion _hudRot = Quaternion.Identity;
    private bool _hudPlaced;
    private float _hudYaw, _hudTargetYaw;
    private Ambience? _ambience;
    public void SetAmbience(Ambience a)
    {
        _ambience = a;
        a.OnHaze = tex => _skyMat.SetShaderParameter("haze_tex", tex);
    }
    private int _builtGen = -1;

    public float ArcW => Mathf.DegToRad(_cfg.ViewAngleDeg);
    public float TanElev0 => Mathf.Tan(Mathf.DegToRad(_cfg.CenterElevationDeg));
    public float Aspect => _layers.VisibleSize.X > 0 ? _layers.VisibleSize.Y / _layers.VisibleSize.X : 0.5625f;
    /// <summary>Radius of the panel the pointer interacts with.</summary>
    public float InteractRadius => _layers.HasScene ? _cfg.UiDistance : _cfg.MenuDistance;

    public Diorama(Node3D root, VrConfig cfg, LayerManager layers, bool linear)
    {
        _root = root;
        _cfg = cfg;
        _layers = layers;

        // Sky: the far background (or a blurred copy of the menu screen) wrapped 360 degrees.
        _skyMat = new ShaderMaterial { Shader = new Shader { Code = Shaders.Sky(linear) } };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _skyMat, RadianceSize = Sky.RadianceSizeEnum.Size32, ProcessMode = Sky.ProcessModeEnum.Quality },
            TonemapMode = Godot.Environment.ToneMapper.Linear,
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.6f, 0.6f, 0.65f),
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
        };
        root.AddChild(new WorldEnvironment { Name = "StsVrEnvironment", Environment = env });

        _panelShader = new Shader { Code = Shaders.Panel(linear, cfg.PremultipliedAlpha) };
        _ui = new Panel(root, "UiPanel", _panelShader, 60);
        _stage = new Panel(root, "StagePanel", _panelShader, 40);
        _fg = new Panel(root, "ForegroundPanel", _panelShader, 50);
        _ui.SetTexture(layers.Rest.Texture);
        _stage.SetTexture(layers.Stage.Texture);
        _fg.SetTexture(layers.Foreground.Texture);

        var addShader = new Shader { Code = Shaders.Additive(linear) };
        _addShader = addShader;
        _uiAdd = new Panel(root, "UiAddPanel", addShader, 61);
        _stageAdd = new Panel(root, "StageAddPanel", addShader, 41);
        _fgAdd = new Panel(root, "ForegroundAddPanel", addShader, 51);
        _uiAdd.SetTexture(layers.RestAdd.Texture);
        _stageAdd.SetTexture(layers.StageAdd.Texture);
        _fgAdd.SetTexture(layers.FgAdd.Texture);

        // Cards held above the right controller, and the top bar that follows your view.
        _hand = new QuadPanel(root, "HandPanel", _panelShader, 100);
        _handAdd = new QuadPanel(root, "HandAddPanel", addShader, 99); // card glows sit behind the cards
        _hud = new QuadPanel(root, "HudPanel", _panelShader, 90);
        _hudAdd = new QuadPanel(root, "HudAddPanel", addShader, 91);
        _hand.SetTexture(layers.Hand.Texture);
        _handAdd.SetTexture(layers.HandAdd.Texture);
        _hud.SetTexture(layers.Hud.Texture);
        _hudAdd.SetTexture(layers.HudAdd.Texture);
        layers.HudDetached = !string.Equals(cfg.HudFollow, "off", StringComparison.OrdinalIgnoreCase);
    }

    public void Update()
    {
        float arc = ArcW, aspect = Aspect, te = TanElev0;
        bool scene = _layers.HasScene;

        if (_builtGen != _layers.Generation)
        {
            _builtGen = _layers.Generation;
            Rebuild(scene);
        }

        float uiR = scene ? _cfg.UiDistance : _cfg.MenuDistance;
        float uiFadeX = scene ? 0f : 0.035f, uiFadeY = scene ? 0f : 0.05f;
        _ui.Shape(uiR, arc, aspect, te, wrap: false, uiFadeX, uiFadeY);
        _uiAdd.Shape(uiR - 0.01f, arc, aspect, te, wrap: false, uiFadeX, uiFadeY);

        if (scene)
        {
            _stage.Shape(_cfg.StageDistance, arc, aspect, te, wrap: false, 0.04f, 0.02f);
            _stageAdd.Shape(_cfg.StageDistance - 0.01f, arc, aspect, te, wrap: false, 0.04f, 0.02f);
            _fg.Shape(_cfg.ForegroundDistance, arc, aspect, te, wrap: false, 0.06f, 0f);
            _fgAdd.Shape(_cfg.ForegroundDistance - 0.01f, arc, aspect, te, wrap: false, 0.06f, 0f);
            // The background is drawn larger than the stage, scaled about the floor line so the
            // ground stays under the characters: same height there, bigger everywhere else.
            float arcB = arc * Mathf.Max(0.5f, _cfg.BackgroundScale);
            float teB = BgTanElev(arc, arcB, aspect, te);
            int walls = _bg.Count;
            for (int i = 0; i < walls; i++)
            {
                // First wall is furthest, the last one nearest.
                float t = walls == 1 ? 0f : (float)i / (walls - 1);
                float r = Mathf.Lerp(_cfg.FarLayerDistance, _cfg.NearLayerDistance, t);
                // Walls fade out inside their own edges: nothing is stretched or repeated.
                _bg[i].Shape(r, arcB, aspect, teB, wrap: false, 0.12f, 0.12f);
                _bgAdd[i].Shape(r - 0.02f, arcB, aspect, teB, wrap: false, 0.12f, 0.12f);
            }
        }

        bool bigSky = scene && _layers.BgLayerCount > 0;
        float skyArc = bigSky ? arc * Mathf.Max(0.5f, _cfg.BackgroundScale) : arc;
        _skyMat.SetShaderParameter("arc_w", skyArc);
        _skyMat.SetShaderParameter("aspect", aspect);
        _skyMat.SetShaderParameter("tan_elev0", bigSky ? BgTanElev(arc, skyArc, aspect, te) : te);
    }

    /// <summary>
    /// Place the held cards and the following HUD. head = eyes; hand = right controller (or a
    /// fixed spot below and right of the eyes in the desktop preview).
    /// </summary>
    public void UpdateAttached(Transform3D head, Transform3D? hand, double dt, bool smoothHud)
    {
        // Held cards: a fan just above the right hand, always turned to face you.
        _layers.HandDetached = _cfg.CardsInHand && hand.HasValue;
        bool showHand = _layers.HandOnController && hand.HasValue;
        _hand.Mesh.Visible = _handAdd.Mesh.Visible = showHand;
        if (showHand)
        {
            Rect2 r = _layers.HandRect;
            float w = _cfg.HandPanelWidth, h = w * r.Size.Y / Mathf.Max(1f, r.Size.X);
            Transform3D a = hand!.Value;
            Vector3 fwd = -a.Basis.Z; fwd.Y = 0;
            fwd = fwd.LengthSquared() > 1e-4f ? fwd.Normalized() : Vector3.Forward;
            Vector3 pos = a.Origin + Vector3.Up * (0.05f + h * 0.5f) + fwd * 0.04f;
            Vector3 away = pos - head.Origin;
            if (away.LengthSquared() < 1e-4f) away = fwd;
            var t = new Transform3D(Basis.LookingAt(away.Normalized(), Vector3.Up), pos);
            _hand.SetSize(new Vector2(w, h));
            _handAdd.SetSize(new Vector2(w, h));
            _hand.Mesh.GlobalTransform = t;
            _handAdd.Mesh.GlobalTransform = t.TranslatedLocal(new Vector3(0, 0, -0.003f));
        }

        // HUD: a little above the horizon where you face. In smooth mode it stays at a fixed
        // height (tilt your head slightly to read it) and only turns with you once you look
        // well away from it, so it never chases your eyes. "locked" follows every head motion.
        bool showHud = _layers.HudOnPanel;
        _hud.Mesh.Visible = _hudAdd.Mesh.Visible = showHud;
        if (showHud)
        {
            Vector3 f = -head.Basis.Z;
            Vector3 dir;
            if (!smoothHud)
            {
                f.Y = Mathf.Clamp(f.Y, -0.85f, 0.85f);
                f = f.Normalized();
                Vector3 right = f.Cross(Vector3.Up).Normalized();
                dir = f.Rotated(right, Mathf.DegToRad(_cfg.HudElevationDeg)).Normalized();
                _hudYaw = Mathf.Atan2(dir.X, -dir.Z);
            }
            else
            {
                float yawNow = (f.X * f.X + f.Z * f.Z) > 1e-4f ? Mathf.Atan2(f.X, -f.Z) : _hudYaw;
                if (!_hudPlaced) { _hudYaw = _hudTargetYaw = yawNow; }
                float diff = Mathf.Wrap(yawNow - _hudTargetYaw, -Mathf.Pi, Mathf.Pi);
                if (Mathf.Abs(diff) > Mathf.DegToRad(_cfg.HudDeadzoneDeg)) _hudTargetYaw = yawNow;
                float k = 1f - Mathf.Exp(-4f * (float)dt);
                _hudYaw += Mathf.Wrap(_hudTargetYaw - _hudYaw, -Mathf.Pi, Mathf.Pi) * k;
                float el = Mathf.DegToRad(_cfg.HudElevationDeg);
                dir = new Vector3(Mathf.Sin(_hudYaw) * Mathf.Cos(el), Mathf.Sin(el), -Mathf.Cos(_hudYaw) * Mathf.Cos(el));
            }
            Vector3 pos = head.Origin + dir * _cfg.HudDistance;
            Quaternion rot = Basis.LookingAt(dir, Vector3.Up).GetRotationQuaternion();
            _hudPos = pos;
            _hudRot = rot;
            _hudPlaced = true;
            Rect2 r = _layers.HudRect;
            float w = _cfg.HudWidth, h = w * r.Size.Y / Mathf.Max(1f, r.Size.X);
            _hud.SetSize(new Vector2(w, h));
            _hudAdd.SetSize(new Vector2(w, h));
            var t = new Transform3D(new Basis(_hudRot), _hudPos);
            _hud.Mesh.GlobalTransform = t;
            _hudAdd.Mesh.GlobalTransform = t.TranslatedLocal(new Vector3(0, 0, 0.002f));
        }
        else _hudPlaced = false;
    }

    /// <summary>
    /// What the pointer ray hits first: held cards, the HUD, or the main curved panel.
    /// Returns the matching position in game (viewport) pixels.
    /// </summary>
    public bool Pick(Vector3 o, Vector3 d, out Vector2 viewport, out Vector3 hit)
    {
        viewport = default; hit = default;
        float best = float.MaxValue;
        bool found = false;
        if (_hand.RayToUv(o, d, out Vector2 uv, out Vector3 h, out float t) && t < best)
        {
            best = t; hit = h; found = true;
            viewport = _layers.HandRect.Position + uv * _layers.HandRect.Size;
        }
        if (_hud.RayToUv(o, d, out uv, out h, out t) && t < best)
        {
            best = t; hit = h; found = true;
            viewport = _layers.HudRect.Position + uv * _layers.HudRect.Size;
        }
        if (!found && Panel.RayToUv(o, d, InteractRadius, ArcW, Aspect, TanElev0, out uv, out h))
        {
            hit = h; found = true;
            viewport = uv * _layers.VisibleSize;
        }
        return found;
    }

    /// <summary>Centre elevation for a picture of width arcB so its floor line lines up with the stage.</summary>
    private float BgTanElev(float arc, float arcB, float aspect, float te)
    {
        float pv = Mathf.Clamp(_cfg.FloorLine, 0f, 1f);
        return te + (0.5f - pv) * aspect * (arc - arcB);
    }

    private void Rebuild(bool scene)
    {
        foreach (Panel p in _bg) p.Mesh.QueueFree();
        foreach (Panel p in _bgAdd) p.Mesh.QueueFree();
        _bg.Clear();
        _bgAdd.Clear();

        _stage.Visible = _stageAdd.Visible = scene && _layers.HasStage;
        _fg.Visible = _fgAdd.Visible = scene && _layers.HasForeground;
        _ui.Visible = _uiAdd.Visible = true;

        if (scene && _layers.BgLayerCount > 0)
        {
            // The far backdrop is shown once, and the haze around it is made from its colours.
            _skyMat.SetShaderParameter("tex", _layers.GetBg(0).Texture);
            _skyMat.SetShaderParameter("blur", 0f);
            _skyMat.SetShaderParameter("brightness", 1f);
            _skyMat.SetShaderParameter("fade_x", 0.12f);
            _skyMat.SetShaderParameter("fade_y", 0.10f);
            for (int i = 1; i < _layers.BgLayerCount; i++)
            {
                var p = new Panel(_root, $"BgWall{i:D2}", _panelShader, i * 2);
                p.SetTexture(_layers.GetBg(i).Texture);
                _bg.Add(p);
                var a = new Panel(_root, $"BgWall{i:D2}Add", _addShader, i * 2 + 1);
                a.SetTexture(_layers.GetBgAdd(i).Texture);
                _bgAdd.Add(a);
            }
        }
        else
        {
            // Flat screens (and scenes with no backdrop): the surround is a soft haze in the screen's colours.
            _skyMat.SetShaderParameter("tex", _layers.Rest.Texture);
            _skyMat.SetShaderParameter("blur", 0.05f);
            _skyMat.SetShaderParameter("brightness", 0.6f);
            _skyMat.SetShaderParameter("fade_x", 0.0f);
            _skyMat.SetShaderParameter("fade_y", 0.0f);
        }
        _ambience?.SetSource(scene && _layers.BgLayerCount > 0 ? _layers.GetBg(0) : _layers.Rest);
        VrLog.Info($"Diorama rebuilt: {_layers.SceneKind}, walls={_bg.Count}, stage={_stage.Visible}, fg={_fg.Visible}");
    }
}

/// <summary>A flat rectangle showing part of a captured layer (held cards, following HUD).</summary>
public sealed class QuadPanel
{
    public readonly MeshInstance3D Mesh;
    public readonly ShaderMaterial Material;
    private readonly QuadMesh _quad = new();

    public QuadPanel(Node3D parent, string name, Shader shader, int priority)
    {
        Material = new ShaderMaterial { Shader = shader, RenderPriority = priority };
        Material.SetShaderParameter("mirror", false);
        Material.SetShaderParameter("edge_fade_x", 0f);
        Material.SetShaderParameter("edge_fade_y", 0f);
        Mesh = new MeshInstance3D { Name = name, Mesh = _quad, MaterialOverride = Material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        parent.AddChild(Mesh);
    }

    public Vector2 Size => _quad.Size;
    public void SetSize(Vector2 size) { if (!_quad.Size.IsEqualApprox(size)) _quad.Size = size; }
    public void SetTexture(Texture2D tex) => Material.SetShaderParameter("tex", tex);

    /// <summary>Ray against the rectangle; uv (0,0) = top-left of the captured area.</summary>
    public bool RayToUv(Vector3 o, Vector3 d, out Vector2 uv, out Vector3 hit, out float dist)
    {
        uv = default; hit = default; dist = float.MaxValue;
        if (!Mesh.Visible) return false;
        Transform3D t = Mesh.GlobalTransform;
        Vector3 n = t.Basis.Z.Normalized();
        float den = n.Dot(d);
        if (Mathf.Abs(den) < 1e-5f) return false;
        float s = n.Dot(t.Origin - o) / den;
        if (s <= 0) return false;
        hit = o + d * s;
        Vector3 local = t.AffineInverse() * hit;
        Vector2 sz = _quad.Size;
        uv = new Vector2(local.X / sz.X + 0.5f, 0.5f - local.Y / sz.Y);
        dist = s;
        return uv.X >= 0 && uv.X <= 1 && uv.Y >= 0 && uv.Y <= 1;
    }
}
