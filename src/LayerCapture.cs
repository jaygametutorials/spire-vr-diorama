using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace StsVr;

/// <summary>
/// One hidden render of the game's 2D canvas, restricted to one set of visibility-layer bits.
/// It shares the root window's World2D, so it draws the very same nodes the game draws,
/// with no copies and no changes to game logic.
/// </summary>
public sealed class CaptureView
{
    public readonly string Name;
    public readonly uint Bits;
    public readonly SubViewport View;
    public readonly float Scale;
    /// <summary>Optional area of the screen (in game pixels) to render; null = whole screen.</summary>
    public Rect2? Crop;

    public CaptureView(string name, uint bits, float scale, Window root)
    {
        Name = name;
        Bits = bits;
        Scale = scale;
        View = new SubViewport
        {
            Name = "StsVrCapture_" + name,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            RenderTargetClearMode = SubViewport.ClearMode.Always,
            Disable3D = true,
            GuiDisableInput = true,
            HandleInputLocally = false,
            CanvasCullMask = bits,
            UseHdr2D = root.UseHdr2D,
            Size2DOverrideStretch = true,
        };
        View.World2D = root.World2D;
        root.AddChild(View);
    }

    public Texture2D Texture => View.GetTexture();

    /// <summary>Match the root window's visible area and camera every frame.</summary>
    public void Sync(Window root, Vector2 visibleSize)
    {
        Vector2 area = Crop?.Size ?? visibleSize;
        Vector2I px = new Vector2I(Math.Max(16, (int)(area.X * Scale)), Math.Max(16, (int)(area.Y * Scale)));
        if (View.Size != px) View.Size = px;
        Vector2I ov = new Vector2I(Math.Max(1, (int)area.X), Math.Max(1, (int)area.Y));
        if (View.Size2DOverride != ov) View.Size2DOverride = ov;
        View.CanvasTransform = root.CanvasTransform;
        // The global canvas transform applies to every canvas layer, so shifting it crops them all.
        View.GlobalCanvasTransform = Crop.HasValue ? new Transform2D(0f, -Crop.Value.Position) * root.GlobalCanvasTransform : root.GlobalCanvasTransform;
    }

    public void Free()
    {
        if (GodotObject.IsInstanceValid(View)) View.QueueFree();
    }
}

/// <summary>
/// Splits the combat scene into depth layers using CanvasItem.VisibilityLayer bits:
///   bit 0  everything else (UI, cards, menus)
///   bit 1  creature stage + combat VFX
///   bit 2  background foreground layer
///   bit 3+ background layers Layer_00, Layer_01, ...
/// The main window still renders every bit, so the desktop view is unchanged.
/// </summary>
public sealed class LayerManager
{
    public const uint RestBit = 1u << 0;
    public const uint StageBit = 1u << 1;
    public const uint FgBit = 1u << 2;
    public const int FirstBgBit = 3;
    public const int MaxBgLayers = 9;
    // Additive-blended items (glows, sparks) on transparent layers get their own capture,
    // drawn additively in 3D. Otherwise their black backgrounds show up as squares.
    public const uint RestAddBit = 1u << 20;
    public const uint StageAddBit = 1u << 21;
    public const uint FgAddBit = 1u << 22;
    // Background walls 1..8 get additive layers at bits 23..30 (Layer_00 is opaque and needs none).
    public const int FirstBgAddBit = 22;
    private const uint BgAddBits = 0xFFu << 23;
    // Cards held on the right controller and the top bar that follows your view.
    public const uint HandBit = 1u << 12;
    public const uint HandAddBit = 1u << 13;
    public const uint HudBit = 1u << 14;
    public const uint HudAddBit = 1u << 15;
    private const uint AddBits = RestAddBit | StageAddBit | FgAddBit | BgAddBits | HandAddBit | HudAddBit;

    private readonly Window _root;
    private readonly VrConfig _cfg;
    private readonly Dictionary<ulong, uint> _tagged = new();
    private readonly List<ulong> _pending = new();
    private readonly Dictionary<ulong, ShaderKind> _shaderKinds = new();
    private bool _initialScanDone;
    public int AdditiveCount { get; private set; }

    public CaptureView Rest { get; }
    public CaptureView Stage { get; }
    public CaptureView Foreground { get; }
    public CaptureView RestAdd { get; }
    public CaptureView StageAdd { get; }
    public CaptureView FgAdd { get; }
    public CaptureView Hand { get; }
    public CaptureView HandAdd { get; }
    public CaptureView Hud { get; }
    public CaptureView HudAdd { get; }
    public List<CaptureView> Bg { get; } = new();
    /// <summary>Additive companion of background wall i (index 0 unused).</summary>
    public Dictionary<int, CaptureView> BgAdd { get; } = new();

    /// <summary>Number of background layers that actually have content in the current room.</summary>
    public int BgLayerCount { get; private set; }
    public bool HasForeground { get; private set; }
    /// <summary>Increments whenever the layer set changes (new room / new background).</summary>
    public int Generation { get; private set; }

    public Vector2 VisibleSize { get; private set; } = new Vector2(1920, 1080);

    public LayerManager(Window root, VrConfig cfg)
    {
        _root = root;
        _cfg = cfg;
        Rest = new CaptureView("Rest", RestBit, cfg.UiRenderScale, root);
        Stage = new CaptureView("Stage", StageBit, cfg.SceneRenderScale, root);
        Foreground = new CaptureView("Foreground", FgBit, cfg.SceneRenderScale, root);
        RestAdd = new CaptureView("RestAdd", RestAddBit, cfg.UiRenderScale, root);
        StageAdd = new CaptureView("StageAdd", StageAddBit, cfg.SceneRenderScale, root);
        FgAdd = new CaptureView("FgAdd", FgAddBit, cfg.SceneRenderScale, root);
        Hand = new CaptureView("Hand", HandBit, cfg.HandRenderScale, root);
        HandAdd = new CaptureView("HandAdd", HandAddBit, cfg.HandRenderScale, root);
        Hud = new CaptureView("Hud", HudBit, cfg.UiRenderScale, root);
        HudAdd = new CaptureView("HudAdd", HudAddBit, cfg.UiRenderScale, root);
        ((SceneTree)Engine.GetMainLoop()).NodeAdded += OnNodeAdded;
    }

    public CaptureView GetBg(int i)
    {
        while (Bg.Count <= i)
        {
            int idx = Bg.Count;
            Bg.Add(new CaptureView($"Bg{idx:D2}", 1u << (FirstBgBit + idx), _cfg.SceneRenderScale, _root));
        }
        return Bg[i];
    }

    public CaptureView GetBgAdd(int i)
    {
        if (!BgAdd.TryGetValue(i, out CaptureView? c))
        {
            c = new CaptureView($"Bg{i:D2}Add", 1u << (FirstBgAddBit + i), _cfg.SceneRenderScale, _root);
            BgAdd[i] = c;
        }
        return c;
    }

    public IEnumerable<CaptureView> All()
    {
        yield return Rest;
        yield return Stage;
        yield return Foreground;
        yield return RestAdd;
        yield return StageAdd;
        yield return FgAdd;
        yield return Hand;
        yield return HandAdd;
        yield return Hud;
        yield return HudAdd;
        foreach (CaptureView c in Bg) yield return c;
        foreach (CaptureView c in BgAdd.Values) yield return c;
    }

    // ---------------------------------------------------------------- additive items

    private enum ShaderKind { Normal, Additive, ReadsScreen }

    private ShaderKind KindOf(Shader s)
    {
        ulong id = s.GetInstanceId();
        if (!_shaderKinds.TryGetValue(id, out ShaderKind k))
        {
            string code = s.Code ?? "";
            k = code.Contains("hint_screen_texture") || code.Contains("SCREEN_TEXTURE") ? ShaderKind.ReadsScreen
              : code.Contains("blend_add") ? ShaderKind.Additive
              : ShaderKind.Normal;
            _shaderKinds[id] = k;
        }
        return k;
    }

    private Material? EffectiveMaterial(CanvasItem ci)
    {
        CanvasItem? cur = ci;
        while (cur != null && cur.UseParentMaterial) cur = cur.GetParent() as CanvasItem;
        return cur?.Material;
    }

    private bool IsAdditive(CanvasItem ci)
    {
        Material? m = EffectiveMaterial(ci);
        if (m is CanvasItemMaterial cim) return cim.BlendMode == CanvasItemMaterial.BlendModeEnum.Add;
        if (m is ShaderMaterial sm && sm.Shader != null) return KindOf(sm.Shader) == ShaderKind.Additive;
        return false;
    }

    /// <summary>
    /// Shaders that read the screen (blur backstops, distortion) see nothing behind them in a
    /// separate layer and come out black. They stay on the desktop but are hidden in VR.
    /// </summary>
    private bool ReadsScreen(CanvasItem ci)
    {
        return ci.Material is ShaderMaterial sm && sm.Shader != null && KindOf(sm.Shader) == ShaderKind.ReadsScreen;
    }

    /// <summary>Move additive items on transparent layers to their additive companion layer.</summary>
    private void ScanAdditive(Node node, bool recurse = true)
    {
        if (node is CanvasItem sc && sc.VisibilityLayer != DesktopOnlyBit && ReadsScreen(sc))
        {
            sc.VisibilityLayer = DesktopOnlyBit;
            VrLog.Info($"Hidden in VR (reads screen): {sc.GetPath()}");
            return;
        }
        if (node is CanvasItem ci && (ci.VisibilityLayer & AddBits) == 0 && IsAdditive(ci))
        {
            uint layer = ci.VisibilityLayer;
            uint add = (layer & HandBit) != 0 ? HandAddBit
                     : (layer & HudBit) != 0 ? HudAddBit
                     : (layer & StageBit) != 0 ? StageAddBit
                     : (layer & FgBit) != 0 ? FgAddBit
                     : (layer & RestBit) != 0 ? RestAddBit
                     : BgWallAddBit(layer); // Layer_00 is opaque: additive already works there
            if (add != 0)
            {
                SetSubtree(node, add);
                for (Node? p = node.GetParent(); p != null; p = p.GetParent())
                {
                    if (p is CanvasItem pc) pc.VisibilityLayer |= add;
                }
                AdditiveCount++;
                return;
            }
        }
        if (!recurse) return;
        int n = node.GetChildCount();
        for (int i = 0; i < n; i++) ScanAdditive(node.GetChild(i));
    }

    private uint BgWallAddBit(uint layer)
    {
        for (int i = 1; i <= 8 && i < MaxBgLayers; i++)
        {
            if ((layer & (1u << (FirstBgBit + i))) != 0)
            {
                GetBgAdd(i);
                return 1u << (FirstBgAddBit + i);
            }
        }
        return 0;
    }

    private void ProcessPending()
    {
        if (!_initialScanDone)
        {
            _initialScanDone = true;
            ScanAdditive(_root);
            VrLog.Info($"Initial additive scan: {AdditiveCount} items");
        }
        if (_pending.Count == 0) return;
        foreach (ulong id in _pending)
        {
            if (GodotObject.InstanceFromId(id) is CanvasItem ci && GodotObject.IsInstanceValid(ci) && ci.IsInsideTree())
                ScanAdditive(ci, recurse: false);
        }
        _pending.Clear();
    }

    // ---------------------------------------------------------------- screen profiles

    /// <summary>How the current screen is split into depths.</summary>
    private sealed class Profile
    {
        public string Kind = "none";
        public string Key = "";
        public Node? Sky;                       // far backdrop: shown once, surrounded by haze
        public readonly List<Node> Walls = new(); // mid background layers, far to near
        public Node? Fg;
        public readonly List<Node> Stage = new(); // characters / creatures
        public Node? Room;                      // the room node itself, for dumps
        public readonly List<CanvasItem> Hide = new(); // dark full-screen fills, hidden in VR only
    }

    private Profile? _profile;
    private readonly List<Node> _profileTagged = new();
    private Control? _mapBackstop;

    public string SceneKind => _profile?.Kind ?? "none";
    /// <summary>True when the current screen has a backdrop or stage (a diorama), not just flat UI.</summary>
    public bool HasScene { get; private set; }
    public bool HasStage { get; private set; }
    /// <summary>Kept for the diorama: true for any screen that has depth.</summary>
    public bool CombatActive => HasScene;

    private static bool Live(Node? n) => n != null && GodotObject.IsInstanceValid(n) && n.IsInsideTree();
    private static bool Shown(Node? n) => Live(n) && (n is not CanvasItem ci || ci.IsVisibleInTree());

    private static T? Safe<T>(Func<T?> f) where T : class
    {
        try { return f(); } catch { return null; }
    }

    private Profile? Detect()
    {
        NRun? run = Safe(() => NRun.Instance);

        NCombatRoom? combat = Safe(() => run?.CombatRoom);
        if (Shown(combat))
        {
            var p = new Profile { Kind = "combat" };
            p.Stage.Add(combat!.SceneContainer);
            if (Live(combat.BackCombatVfxContainer)) p.Stage.Add(combat.BackCombatVfxContainer);
            if (Live(combat.CombatVfxContainer)) p.Stage.Add(combat.CombatVfxContainer);
            NCombatBackground? bg = combat.Background;
            if (Live(bg))
            {
                List<Node> layers = bg!.GetChildren()
                    .Where(n => n.Name.ToString().StartsWith("Layer_") && n.GetChildCount() > 0)
                    .OrderBy(n => n.Name.ToString(), StringComparer.Ordinal)
                    .Take(MaxBgLayers)
                    .ToList();
                if (layers.Count > 0) p.Sky = layers[0];
                p.Walls.AddRange(layers.Skip(1));
                Node? fg = bg.GetNodeOrNull("Foreground");
                if (fg != null && fg.GetChildCount() > 0) p.Fg = fg;
            }
            p.Key = $"combat:{combat.GetInstanceId()}:{bg?.GetInstanceId()}";
            return p;
        }

        NEventRoom? ev = Safe(() => run?.EventRoom);
        if (Shown(ev))
        {
            var p = new Profile { Kind = "event" };
            p.Room = ev;
            NAncientEventLayout? anc = FindFirst<NAncientEventLayout>(ev!, 6);
            if (anc != null)
            {
                p.Kind = "ancient";
                Node? abg = anc.GetNodeOrNull("%AncientBgContainer");
                // The container holds one scene per ancient (e.g. "Neow"): back painting, the
                // ancient (Spine), fog, then a front painting. Split those into depths.
                Node? ancScene = abg != null && abg.GetChildCount() == 1 ? abg.GetChild(0) : abg;
                p.Sky = ancScene;
                if (ancScene != null)
                {
                    bool seenSpine = false, seenBackRect = false;
                    Node? lastFrontRect = null;
                    foreach (Node c in ancScene.GetChildren())
                    {
                        string nm = c.Name.ToString().ToLowerInvariant();
                        // Only lift the ancient forward when a painted backdrop sits behind it;
                        // some ancients (Tezcatara) are a single animated painting.
                        if (!seenSpine && c is TextureRect) seenBackRect = true;
                        if (c.GetClass() == "SpineSprite" && seenBackRect) { p.Stage.Add(c); seenSpine = true; }
                        else if (nm.StartsWith("fog")) p.Walls.Add(c);
                        else if (seenSpine && c is TextureRect) lastFrontRect = c;
                    }
                    p.Fg = lastFrontRect;
                }
            }
            if (p.Kind == "event" && Safe(() => ev!.Layout) is NEventLayout lay && lay is not NCombatEventLayout)
            {
                // Normal events: the picture is the scenery; the text and options stay on the UI panel.
                if (lay.GetNodeOrNull("%Portrait") is TextureRect por && por.IsVisibleInTree()) p.Sky = por;
            }
            p.Sky ??= FindBackdrop(ev!);
            FindBackstops(ev!, p);
            p.Key = $"{p.Kind}:{ev!.GetInstanceId()}:{p.Sky?.GetInstanceId()}";
            return p;
        }

        NMerchantRoom? shop = Safe(() => run?.MerchantRoom);
        if (Shown(shop))
        {
            var p = new Profile { Kind = "shop" };
            Node? chars = shop!.GetNodeOrNull("%CharacterContainer");
            if (chars != null) p.Stage.Add(chars);
            p.Sky = FindBackdrop(shop);
            p.Key = $"shop:{shop.GetInstanceId()}:{p.Sky?.GetInstanceId()}";
            return p;
        }

        NRestSiteRoom? rest = Safe(() => run?.RestSiteRoom);
        if (Shown(rest))
        {
            var p = new Profile { Kind = "rest" };
            p.Sky = rest!.GetNodeOrNull("BgContainer") ?? FindBackdrop(rest);
            for (int i = 1; i <= 4; i++)
            {
                Node? c = rest.GetNodeOrNull($"BgContainer/Character_{i}");
                if (c != null) p.Stage.Add(c);
            }
            p.Key = $"rest:{rest.GetInstanceId()}";
            return p;
        }

        NTreasureRoom? chest = Safe(() => run?.TreasureRoom);
        if (Shown(chest))
        {
            var p = new Profile { Kind = "treasure" };
            p.Room = chest;
            p.Sky = FindBackdrop(chest!);
            FindBackstops(chest!, p);
            p.Key = $"treasure:{chest!.GetInstanceId()}:{p.Sky?.GetInstanceId()}";
            return p;
        }

        Node? scene = Safe(() => NGame.Instance?.RootSceneContainer?.CurrentScene);
        if (scene is NMainMenu menu && Shown(menu))
        {
            var p = new Profile { Kind = "menu" };
            Node? bgc = menu.GetNodeOrNull("%MainMenuBg/BgContainer");
            if (bgc != null)
            {
                p.Sky = bgc.GetNodeOrNull("Bg");
                foreach (string w in new[] { "stars", "clouds2", "clouds" })
                    if (bgc.GetNodeOrNull(w) is Node wn) p.Walls.Add(wn);
                p.Fg = bgc.GetNodeOrNull("Fg");
                if (bgc.GetNodeOrNull("Control") is Node logo) p.Stage.Add(logo);
            }
            p.Sky ??= menu.GetNodeOrNull("%MainMenuBg");
            p.Key = $"menu:{menu.GetInstanceId()}";
            return p;
        }

        return null;
    }

    private static T? FindFirst<T>(Node root, int maxDepth) where T : Node
    {
        if (root is T t) return t;
        if (maxDepth <= 0) return null;
        foreach (Node c in root.GetChildren())
        {
            T? r = FindFirst<T>(c, maxDepth - 1);
            if (r != null) return r;
        }
        return null;
    }

    /// <summary>
    /// Best guess at a screen's background art: the shallowest node named like "Bg"/"Background"
    /// that covers most of the screen.
    /// </summary>
    /// <summary>
    /// Dark full-screen fills (dimmers, black backstops) look like a black wall in VR, where
    /// there is scenery behind the UI instead of a monitor edge. They stay on the desktop.
    /// </summary>
    private void FindBackstops(Node root, Profile p)
    {
        Vector2 screen = VisibleSize;
        var queue = new Queue<(Node n, int d)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (n, d) = queue.Dequeue();
            if (p.Sky != null && (n == p.Sky || p.Sky.IsAncestorOf(n))) continue;
            if (n is Control ctl && ctl.IsVisibleInTree() && (p.Sky == null || !n.IsAncestorOf(p.Sky)))
            {
                Vector2 s = ctl.GetGlobalRect().Size;
                bool full = s.X >= screen.X * 0.85f && s.Y >= screen.Y * 0.85f;
                string name = n.Name.ToString().ToLowerInvariant();
                bool darkName = name.Contains("black") || name.Contains("backstop") || name.Contains("darken") || name.Contains("dim") || name.Contains("shade");
                bool darkFill = n is ColorRect cr && cr.Color.A * ctl.Modulate.A > 0.3f && cr.Color.V < 0.3f;
                if (full && (darkFill || darkName)) { p.Hide.Add(ctl); continue; }
            }
            if (d < 6) foreach (Node c in n.GetChildren()) queue.Enqueue((c, d + 1));
        }
    }

    private readonly Dictionary<ulong, (CanvasItem item, uint layer)> _hidden = new();

    private Node? FindBackdrop(Node root)
    {
        var queue = new Queue<(Node n, int d)>();
        queue.Enqueue((root, 0));
        Vector2 screen = VisibleSize;
        while (queue.Count > 0)
        {
            var (n, d) = queue.Dequeue();
            if (n != root)
            {
                string name = n.Name.ToString().ToLowerInvariant();
                bool named = name == "bg" || name.StartsWith("bg") || name.EndsWith("bg") || name.Contains("background") || name.Contains("backdrop");
                if (named && n is CanvasItem ci && ci.IsVisibleInTree())
                {
                    if (n is not Control ctl) return n;
                    Vector2 s = ctl.GetGlobalRect().Size;
                    if (s.X >= screen.X * 0.8f && s.Y >= screen.Y * 0.8f) return n;
                    // Containers often have zero size but full-screen children
                    if (s.X < 2 && s.Y < 2 && n.GetChildCount() > 0) return n;
                }
            }
            if (d < 4) foreach (Node c in n.GetChildren()) queue.Enqueue((c, d + 1));
        }
        return null;
    }

    private string _cheapKey = "";
    private ulong _changedAtMs;
    private ulong _lastDetectMs;

    /// <summary>Which room / menu is showing; cheap enough to compute every frame.</summary>
    private static string CheapKey()
    {
        NRun? run = Safe(() => NRun.Instance);
        NCombatRoom? combat = Safe(() => run?.CombatRoom);
        if (Shown(combat)) return $"c{combat!.GetInstanceId()}:{combat.Background?.GetInstanceId()}";
        Node? room = Safe(() => (Node?)run?.EventRoom) ?? Safe(() => (Node?)run?.MerchantRoom)
                  ?? Safe(() => (Node?)run?.RestSiteRoom) ?? Safe(() => (Node?)run?.TreasureRoom);
        if (Shown(room)) return $"r{room!.GetInstanceId()}";
        Node? scene = Safe(() => NGame.Instance?.RootSceneContainer?.CurrentScene);
        if (scene is NMainMenu && Shown(scene)) return $"m{scene.GetInstanceId()}";
        return "none";
    }

    public void Update()
    {
        VisibleSize = _root.GetVisibleRect().Size;
        foreach (CaptureView c in All()) c.Sync(_root, VisibleSize);

        ulong now = Time.GetTicksMsec();
        string cheap = CheapKey();
        if (cheap != _cheapKey)
        {
            _cheapKey = cheap;
            _changedAtMs = now;
            _lastDetectMs = 0;
        }
        // Full detection right after a change, then a few retries while the screen finishes building.
        if (now - _changedAtMs < 4000 && now - _lastDetectMs >= 400)
        {
            _lastDetectMs = now;
            Profile? p = Detect();
            if ((p?.Key ?? "none") != (_profile?.Key ?? "none")) ApplyProfile(p);
        }

        UpdateHandHud();
        if (++_repairTick % 30 == 0) RepairAncestors();
        HideMapBackstop();
        ProcessPending();
    }

    private int _repairTick;

    /// <summary>A tagged node only renders if every ancestor shares its bit; re-apply after nodes move.</summary>
    private void RepairAncestors()
    {
        foreach (var (id, bits) in _tagged)
        {
            if (GodotObject.InstanceFromId(id) is not Node n) continue;
            for (Node? p = n.GetParent(); p != null; p = p.GetParent())
                if (p is CanvasItem ci && (ci.VisibilityLayer & bits) != bits && ci.VisibilityLayer != DesktopOnlyBit) ci.VisibilityLayer |= bits;
        }
    }

    // ------------------------------------------------------------------ held cards & following HUD

    /// <summary>Set by the diorama: show the hand on the right controller instead of in the scene.</summary>
    public bool HandDetached { get; set; }
    /// <summary>Set by the diorama: show the top bar on the panel that follows your view.</summary>
    public bool HudDetached { get; set; }
    /// <summary>A fight's hand of cards is on screen.</summary>
    public bool HasHand { get; private set; }
    /// <summary>A card is being played or the hand is in a "choose a card" mode: show it in the scene.</summary>
    public bool HandBusy { get; private set; }
    public bool HasHud { get; private set; }
    public Rect2 HandRect { get; private set; }
    public Rect2 HudRect { get; private set; }

    private Node? _handNode, _topBarNode, _relicNode;

    private void UpdateHandHud()
    {
        Vector2 s = VisibleSize;
        NPlayerHand? hand = Safe(() => NPlayerHand.Instance);
        HasHand = Live(hand) && hand!.IsVisibleInTree() && Shown(Safe(() => NRun.Instance?.CombatRoom));
        if (Live(hand) && hand != _handNode && !_tagged.ContainsKey(hand!.GetInstanceId()))
        {
            Tag(hand, HandBit);
            _handNode = hand;
            VrLog.Info("Hand of cards found");
        }
        bool busy = false;
        try { busy = HasHand && (hand!.InCardPlay || hand.IsInCardSelection); } catch { /* hand being torn down */ }
        HandBusy = busy;
        // The fan of cards sits along the bottom of the screen; hovered cards grow upwards.
        HandRect = new Rect2(s.X * 0.02f, s.Y * 0.42f, s.X * 0.96f, s.Y * 0.58f);

        var gui = Safe(() => NRun.Instance?.GlobalUi);
        Control? top = Safe(() => (Control?)gui?.TopBar);
        Control? relics = Safe(() => (Control?)gui?.RelicInventory);
        if (Live(top) && top != _topBarNode && !_tagged.ContainsKey(top!.GetInstanceId())) { Tag(top, HudBit); _topBarNode = top; }
        if (Live(relics) && relics != _relicNode && !_tagged.ContainsKey(relics!.GetInstanceId())) { Tag(relics, HudBit); _relicNode = relics; }
        HasHud = Live(top) && top!.IsVisibleInTree();
        if (HasHud)
        {
            float bottom = top!.GetGlobalRect().End.Y;
            if (Live(relics) && relics!.IsVisibleInTree())
            {
                Rect2 rr = relics.GetGlobalRect();
                if (rr.Size.Y > 1 && rr.End.Y < s.Y * 0.4f) bottom = Mathf.Max(bottom, rr.End.Y);
            }
            HudRect = new Rect2(0, 0, s.X, Mathf.Clamp(bottom + 6f, 40f, s.Y * 0.3f));
        }

        bool handOff = HandDetached && HasHand && !HandBusy;
        bool hudOff = HudDetached && HasHud;
        Rest.View.CanvasCullMask = RestBit | (handOff ? 0 : HandBit) | (hudOff ? 0 : HudBit);
        RestAdd.View.CanvasCullMask = RestAddBit | (handOff ? 0 : HandAddBit) | (hudOff ? 0 : HudAddBit);
        Hand.Crop = HandAdd.Crop = HandRect;
        Hud.Crop = HudAdd.Crop = HudRect;
        var handMode = handOff ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        var hudMode = hudOff ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (Hand.View.RenderTargetUpdateMode != handMode) Hand.View.RenderTargetUpdateMode = HandAdd.View.RenderTargetUpdateMode = handMode;
        if (Hud.View.RenderTargetUpdateMode != hudMode) Hud.View.RenderTargetUpdateMode = HudAdd.View.RenderTargetUpdateMode = hudMode;
    }

    public bool HandOnController => HandDetached && HasHand && !HandBusy;
    public bool HudOnPanel => HudDetached && HasHud;

    private void ApplyProfile(Profile? p)
    {
        // Return the previous screen's nodes (if they still exist) to the flat UI layer.
        foreach (Node n in _profileTagged)
        {
            if (GodotObject.IsInstanceValid(n))
            {
                _tagged.Remove(n.GetInstanceId());
                SetSubtree(n, RestBit);
                ScanAdditive(n);
            }
        }
        _profileTagged.Clear();
        PruneTags();
        foreach (var (item, layer) in _hidden.Values)
            if (GodotObject.IsInstanceValid(item)) item.VisibilityLayer = layer;
        _hidden.Clear();

        _profile = p;
        BgLayerCount = 0;
        HasForeground = false;
        HasStage = false;
        HasScene = false;

        if (p != null)
        {
            // Outer nodes first, so nested parts (characters inside a backdrop) end up in their own layer.
            var parts = new List<(Node node, uint bits)>();
            if (Live(p.Sky)) { GetBg(0); parts.Add((p.Sky!, 1u << FirstBgBit)); BgLayerCount = 1; }
            for (int i = 0; i < p.Walls.Count && BgLayerCount > 0; i++)
            {
                if (!Live(p.Walls[i])) continue;
                int idx = BgLayerCount++;
                GetBg(idx);
                parts.Add((p.Walls[i], 1u << (FirstBgBit + idx)));
            }
            if (Live(p.Fg)) { parts.Add((p.Fg!, FgBit)); HasForeground = true; }
            foreach (Node s in p.Stage) if (Live(s)) { parts.Add((s, StageBit)); HasStage = true; }

            foreach (var (node, bits) in parts.OrderBy(x => Depth(x.node)))
            {
                Tag(node, bits);
                _profileTagged.Add(node);
            }
            foreach (CanvasItem h in p.Hide)
            {
                _hidden[h.GetInstanceId()] = (h, h.VisibilityLayer);
                h.VisibilityLayer = DesktopOnlyBit;
                VrLog.Info($"Hidden in VR (backstop): {h.GetPath()}");
            }
            HasScene = BgLayerCount > 0 || HasStage;
            DumpOnce(p);
        }

        Generation++;
        VrLog.Info($"Screen: {p?.Kind ?? "flat"} (backdrop layers={BgLayerCount}, stage={HasStage}, fg={HasForeground})");
    }

    private static int Depth(Node n)
    {
        int d = 0;
        for (Node? p = n.GetParent(); p != null; p = p.GetParent()) d++;
        return d;
    }

    /// <summary>
    /// The map's dark backstop stays on the desktop but is hidden in VR, so the scene stays
    /// around you while you read the map. Bit 31 is drawn by the main window only.
    /// </summary>
    private void HideMapBackstop()
    {
        if (Live(_mapBackstop)) return;
        NMapScreen? map = Safe(() => NMapScreen.Instance);
        if (!Live(map)) return;
        _mapBackstop = map!.GetNodeOrNull<Control>("%Backstop");
        if (_mapBackstop != null)
        {
            _mapBackstop.VisibilityLayer = DesktopOnlyBit;
            VrLog.Info("Map backstop hidden in VR");
        }
    }

    public const uint DesktopOnlyBit = 1u << 31;

    private readonly HashSet<string> _dumped = new();

    /// <summary>Write the node tree of each new kind of screen once, to tune the profiles.</summary>
    public void DumpCurrent(string path)
    {
        if (_profile != null) DumpProfile(_profile, path);
        else System.IO.File.WriteAllText(path, VrManager.DescribeTree(NGame.Instance, 6));
    }

    private void DumpOnce(Profile p)
    {
        if (!_dumped.Add(p.Kind)) return;
        string dir = System.IO.Path.Combine(_cfg.ModDir, "dumps");
        System.IO.Directory.CreateDirectory(dir);
        DumpProfile(p, System.IO.Path.Combine(dir, p.Kind + ".txt"));
    }

    private void DumpProfile(Profile p, string path)
    {
        Node? root = p.Sky ?? (p.Stage.Count > 0 ? p.Stage[0] : null);
        while (root != null && root.GetParent() is Node par && par != _root && !(par.GetType().Name.StartsWith("N") && par.GetType().Name.EndsWith("Room")) && par.GetType().Name != "NMainMenu")
            root = par;
        if (root?.GetParent() is Node top && top != _root) root = top;
        if (root == null) root = p.Room;
        if (root == null) return;
        try
        {
            System.IO.File.WriteAllText(path, VrManager.DescribeTree(root, 12));
        }
        catch (Exception e) { VrLog.Warn("Dump failed: " + e.Message); }
    }

    private void Tag(Node node, uint bits)
    {
        _tagged[node.GetInstanceId()] = bits;
        SetSubtree(node, bits);
        // Every canvas ancestor must share the bit, or the layer is culled.
        for (Node? p = node.GetParent(); p != null; p = p.GetParent())
        {
            if (p is CanvasItem ci) ci.VisibilityLayer |= bits;
        }
        ScanAdditive(node);
    }

    private static void SetSubtree(Node node, uint bits)
    {
        if (node is CanvasItem ci) ci.VisibilityLayer = bits;
        int n = node.GetChildCount();
        for (int i = 0; i < n; i++) SetSubtree(node.GetChild(i), bits);
    }

    private void OnNodeAdded(Node node)
    {
        if (node is not CanvasItem ci) return;
        if (node.HasMeta(Spectator.DesktopMeta)) return;
        // Inside an additive subtree: stay in that additive layer.
        if (node.GetParent() is CanvasItem pc)
        {
            uint pl = pc.VisibilityLayer;
            if ((pl & AddBits) != 0 && (pl & ~AddBits) == 0)
            {
                ci.VisibilityLayer = pl;
                return;
            }
        }
        // Material is often assigned in _Ready, after this signal: check next frame.
        _pending.Add(ci.GetInstanceId());
        if (_tagged.TryGetValue(ci.GetInstanceId(), out uint own)) { ci.VisibilityLayer = own; return; }
        for (Node? p = node.GetParent(); p != null; p = p.GetParent())
        {
            if (_tagged.TryGetValue(p.GetInstanceId(), out uint bits))
            {
                ci.VisibilityLayer = bits;
                return;
            }
        }
        // Not under any tagged part. Nodes are reused: a card that flew through the combat
        // effects layer to the discard pile comes back into the hand still carrying that layer,
        // so always reset to the flat UI layer (the additive check runs again next frame).
        ci.VisibilityLayer = RestBit;
    }

    private void PruneTags()
    {
        foreach (ulong id in _tagged.Keys.ToList())
        {
            if (GodotObject.InstanceFromId(id) is not Node n || !GodotObject.IsInstanceValid(n)) _tagged.Remove(id);
        }
    }
}
