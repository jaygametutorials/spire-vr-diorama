using System;
using Godot;

namespace StsVr;

/// <summary>
/// Slowly drifting glowing motes all around the player, tinted from the brightest colours of the
/// current backdrop (fireflies in a jungle, embers in a cave...). Gives the space behind and
/// around you depth and life without inventing or repeating any art.
/// </summary>
public sealed class Ambience
{
    private readonly GpuParticles3D _particles;
    private readonly ParticleProcessMaterial _process;
    private CaptureView? _source;
    private ulong _sampleAtMs;

    public Ambience(Node3D parent, VrConfig cfg)
    {
        var ramp = new Gradient();
        ramp.SetColor(0, new Color(1, 1, 1, 0));
        ramp.SetColor(1, new Color(1, 1, 1, 0));
        ramp.AddPoint(0.25f, new Color(1, 1, 1, 1));
        ramp.AddPoint(0.75f, new Color(1, 1, 1, 1));

        _process = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(11f, 3.5f, 11f),
            Gravity = Vector3.Zero,
            Direction = new Vector3(0, 1, 0),
            Spread = 180f,
            InitialVelocityMin = 0.02f,
            InitialVelocityMax = 0.10f,
            ScaleMin = 0.5f,
            ScaleMax = 1.4f,
            TurbulenceEnabled = true,
            TurbulenceNoiseStrength = 0.6f,
            TurbulenceNoiseScale = 5f,
            TurbulenceInfluenceMin = 0.02f,
            TurbulenceInfluenceMax = 0.06f,
            ColorRamp = new GradientTexture1D { Gradient = ramp },
            Color = new Color(1f, 0.9f, 0.6f),
        };

        var dot = new Gradient();
        dot.SetColor(0, new Color(1, 1, 1, 1));
        dot.SetColor(1, new Color(1, 1, 1, 0));
        dot.AddPoint(0.25f, new Color(1, 1, 1, 0.55f));
        var dotTex = new GradientTexture2D
        {
            Gradient = dot,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f),
            FillTo = new Vector2(0.5f, 0f),
            Width = 64,
            Height = 64,
        };
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = dotTex,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
            RenderPriority = 30,
        };

        _particles = new GpuParticles3D
        {
            Name = "Ambience",
            Amount = Math.Max(0, cfg.AmbientParticleCount),
            Lifetime = 12.0,
            Preprocess = 12.0,
            ProcessMaterial = _process,
            DrawPass1 = new QuadMesh { Size = new Vector2(0.045f, 0.045f), Material = mat },
            VisibilityAabb = new Aabb(new Vector3(-14, -6, -14), new Vector3(28, 12, 28)),
            Position = new Vector3(0, 0.3f, 0),
            Visible = cfg.AmbientParticles && cfg.AmbientParticleCount > 0,
        };
        parent.AddChild(_particles);
    }

    /// <summary>Receives the smoothed top-to-bottom colour profile of the backdrop.</summary>
    public Action<Texture2D>? OnHaze;
    private int _samplesLeft;

    /// <summary>Resample from this capture once it has had time to render (and once more later).</summary>
    public void SetSource(CaptureView source)
    {
        _source = source;
        _sampleAtMs = Time.GetTicksMsec() + 1200;
        _samplesLeft = 2;
    }

    /// <summary>
    /// Average each row of the backdrop, then blur heavily from top to bottom so no sharp
    /// horizontal bands survive. 64 rows, used as a 1D gradient by the sky shader.
    /// </summary>
    private static Texture2D BuildHaze(Image img)
    {
        const int W = 48, H = 64;
        var small = (Image)img.Duplicate();
        small.Resize(W, H, Image.Interpolation.Bilinear);
        // Per row: alpha-weighted colour sum and total alpha, so transparent parts of a
        // backdrop that covers only part of the screen (event pictures) don't darken the haze.
        var rows = new Color[H];
        var cover = new float[H];
        float total = 0;
        for (int y = 0; y < H; y++)
        {
            float r = 0, g = 0, b = 0, a = 0;
            for (int x = 0; x < W; x++)
            {
                Color c = small.GetPixel(x, y);
                r += c.R * c.A; g += c.G * c.A; b += c.B * c.A; a += c.A;
            }
            rows[y] = new Color(r, g, b, 1);
            cover[y] = a;
            total += a;
        }
        if (total < 0.5f) return ImageTexture.CreateFromImage(Image.CreateEmpty(1, H, false, Image.Format.Rgba8));
        // Gaussian blur along the height, sigma ~7 rows (11% of the picture); rows with no
        // coverage take their colour from the nearest covered rows.
        const float sigma = 7f;
        var outImg = Image.CreateEmpty(1, H, false, Image.Format.Rgba8);
        for (int y = 0; y < H; y++)
        {
            float r = 0, g = 0, b = 0, wsum = 0;
            for (float s = sigma; wsum < 0.05f && s < H * 4; s *= 2)
            {
                r = g = b = wsum = 0;
                int reach = (int)(s * 3);
                for (int k = -reach; k <= reach; k++)
                {
                    int yy = Math.Clamp(y + k, 0, H - 1);
                    float w = Mathf.Exp(-(k * k) / (2 * s * s));
                    r += rows[yy].R * w; g += rows[yy].G * w; b += rows[yy].B * w; wsum += cover[yy] * w;
                }
            }
            if (wsum <= 0) wsum = 1;
            outImg.SetPixel(0, y, new Color(Mathf.Min(r / wsum, 1), Mathf.Min(g / wsum, 1), Mathf.Min(b / wsum, 1), 1));
        }
        return ImageTexture.CreateFromImage(outImg);
    }

    public void Update()
    {
        if (_sampleAtMs == 0 || Time.GetTicksMsec() < _sampleAtMs || _source == null) return;
        _samplesLeft--;
        _sampleAtMs = _samplesLeft > 0 ? Time.GetTicksMsec() + 3000 : 0;
        try
        {
            Image img = _source.View.GetTexture().GetImage();
            if (img == null || img.IsEmpty()) return;
            OnHaze?.Invoke(BuildHaze(img));
            img.Resize(64, 36, Image.Interpolation.Bilinear);
            // Accent colour: average of the brightest ~6% of pixels, then made glowy.
            var lum = new float[64 * 36];
            int k = 0;
            for (int y = 0; y < 36; y++)
                for (int x = 0; x < 64; x++)
                    lum[k++] = img.GetPixel(x, y).Luminance;
            float[] sorted = (float[])lum.Clone();
            Array.Sort(sorted);
            float cut = sorted[(int)(sorted.Length * 0.94f)];
            Color acc = new Color(0, 0, 0);
            int n = 0;
            k = 0;
            for (int y = 0; y < 36; y++)
                for (int x = 0; x < 64; x++, k++)
                    if (lum[k] >= cut) { acc += img.GetPixel(x, y); n++; }
            if (n == 0) return;
            acc = new Color(acc.R / n, acc.G / n, acc.B / n);
            acc.S = Mathf.Clamp(acc.S * 1.3f, 0f, 0.85f);
            acc.V = Mathf.Clamp(Mathf.Max(acc.V, 0.75f) * 1.2f, 0f, 1f);
            _process.Color = acc;
            VrLog.Info($"Ambience tint {acc}");
        }
        catch (Exception e)
        {
            VrLog.Warn("Ambience sample failed: " + e.Message);
        }
    }
}
