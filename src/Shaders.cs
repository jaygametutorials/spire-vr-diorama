namespace StsVr;

/// <summary>
/// Shader sources. The game's picture is mapped onto cylinders centred on the player:
///   u = azimuth / arc_w + 0.5          (azimuth 0 = straight ahead, positive = right)
///   v = 0.5 - (y/r - tan(elev0)) / (arc_w * aspect)
/// so every layer covers the same angles and lines up exactly from the sweet spot,
/// and moving your head gives real parallax between layers.
/// </summary>
internal static class Shaders
{
    /// <summary>Colour hint for viewport textures: sRGB unless the game renders 2D in HDR (linear).</summary>
    private static string Hint(bool linear) => linear ? "" : "source_color, ";

    public static string Sky(bool linear) => $@"
shader_type sky;

// The art is shown once, at its true size, fading out inside its own border.
// Everywhere else is atmosphere built from the art's colours: for each height,
// the average colour of that row of the painting (no stretched or repeated pixels),
// broken up with soft, slowly varying mist.
uniform sampler2D haze_tex : {Hint(linear)}filter_linear, repeat_disable; // smoothed colour profile, top to bottom
uniform sampler2D tex : {Hint(linear)}filter_linear, repeat_disable;
uniform float arc_w = 1.745;       // radians the picture spans horizontally
uniform float aspect = 0.5625;     // picture height / width
uniform float tan_elev0 = -0.105;  // tan(centre elevation)
uniform float fade_x = 0.22;       // fraction of the picture width used to fade into the haze, per side
uniform float fade_y = 0.18;       // same, for top/bottom
uniform float blur = 0.0;          // blur radius in UV for the art (menus)
uniform float mist = 0.35;         // strength of the mist variation in the haze
uniform float brightness = 1.0;
uniform float behind_dim = 0.55;   // how much darker the haze is directly behind you

vec3 tap(vec2 uv) {{
    return texture(tex, clamp(uv, vec2(0.001), vec2(0.999))).rgb;
}}

float soft_alpha(vec2 uv) {{
    float a = 0.0;
    for (int i = 0; i < 8; i++) {{
        float t = float(i) * 0.7854;
        a += texture(tex, clamp(uv + vec2(cos(t), sin(t) * 1.7778) * 0.025, 0.0, 1.0)).a;
    }}
    a = a * 0.0625 + texture(tex, uv).a * 0.5;
    return smoothstep(0.15, 0.95, a);
}}

vec3 blurred(vec2 uv, float r) {{
    if (r <= 0.0) {{ return tap(uv); }}
    vec3 acc = tap(uv) * 0.2;
    for (int i = 0; i < 6; i++) {{
        float a = float(i) * 1.0472;
        vec2 inner = vec2(cos(a), sin(a) * 1.7778) * r * 0.5;
        vec2 outer = vec2(cos(a + 0.5236), sin(a + 0.5236) * 1.7778) * r;
        acc += tap(uv + inner) * 0.0667;
        acc += tap(uv + outer) * 0.0667;
    }}
    return acc;
}}

// Average colour of one row of the painting.
vec3 row_avg(float v) {{
    vec3 acc = vec3(0.0);
    for (int i = 0; i < 16; i++) {{
        acc += tap(vec2((float(i) + 0.5) / 16.0, v));
    }}
    return acc / 16.0;
}}

float hash(vec3 p) {{
    p = fract(p * 0.3183099 + 0.1);
    p *= 17.0;
    return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}}

float vnoise(vec3 x) {{
    vec3 i = floor(x);
    vec3 f = fract(x);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(mix(hash(i + vec3(0, 0, 0)), hash(i + vec3(1, 0, 0)), f.x),
                   mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
               mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x),
                   mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}}

float fbm(vec3 p) {{
    float a = 0.5, s = 0.0;
    for (int i = 0; i < 4; i++) {{ s += a * vnoise(p); p *= 2.03; a *= 0.5; }}
    return s;
}}

void sky() {{
    vec3 d = normalize(EYEDIR);
    float az = atan(d.x, -d.z);
    float horiz = max(length(d.xz), 1e-4);
    float y_over_r = clamp(d.y / horiz, -6.0, 6.0);

    float u = az / arc_w + 0.5;
    float v = 0.5 - (y_over_r - tan_elev0) / (arc_w * aspect);
    float vc = clamp(v, 0.003, 0.997);

    // Haze: the painting's colour at this height, averaged across its width.
    vec3 haze = texture(haze_tex, vec2(0.5, vc)).rgb;
    // Beyond the top and bottom of the painting, deepen gently towards zenith / nadir.
    float out_v = max(-v, v - 1.0);
    haze *= mix(1.0, 0.7, smoothstep(0.0, 1.2, out_v));
    // Soft mist so the haze is not a flat gradient.
    float n = fbm(d * 2.2 + vec3(3.1, 0.0, 7.7));
    float n2 = fbm(vec3(d.x * 1.2, d.y * 5.0, d.z * 1.2) + vec3(11.0, 2.0, 5.0));
    haze *= 1.0 + mist * ((n - 0.5) * 0.9 + (n2 - 0.5) * 0.6);
    // Dim what is directly behind you so attention stays on the scene.
    haze *= mix(1.0, behind_dim, smoothstep(0.35, 1.0, -d.z * 0.5 + 0.5) * smoothstep(0.0, 1.0, abs(az) / 3.1416));

    // The painting itself, fading out inside its own edges.
    float inside_x = min(u, 1.0 - u);
    float inside_y = min(v, 1.0 - v);
    float w = smoothstep(0.0, fade_x, inside_x) * smoothstep(0.0, fade_y, inside_y);
    if (w > 0.0) {{ w *= soft_alpha(vec2(u, v)); }}
    vec3 col = haze;
    if (w > 0.0) {{
        col = mix(haze, blurred(vec2(u, v), blur), w);
    }}

    COLOR = col * brightness;
}}
";

    public static string Panel(bool linear, bool premultiplied) => $@"
shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, {(premultiplied ? "blend_premul_alpha" : "blend_mix")};

uniform sampler2D tex : {Hint(linear)}filter_linear, repeat_disable;
uniform bool mirror = false;
uniform float edge_fade_x = 0.0;   // soft edges, in UV units
uniform float edge_fade_y = 0.0;
uniform float opacity = 1.0;
uniform float brightness = 1.0;

void fragment() {{
    vec2 uv = UV;
    if (mirror) {{
        uv.x = 1.0 - abs(mod(uv.x, 2.0) - 1.0);
    }}
    vec4 c = texture(tex, uv);
    float a = c.a * opacity;
    if (edge_fade_x > 0.0) {{
        a *= smoothstep(0.0, edge_fade_x, min(UV.x, 1.0 - UV.x));
    }}
    if (edge_fade_y > 0.0) {{
        a *= smoothstep(0.0, edge_fade_y, min(UV.y, 1.0 - UV.y));
    }}
    {(premultiplied ? "ALBEDO = c.rgb * brightness * opacity;" : "ALBEDO = c.rgb * brightness;")}
    ALPHA = clamp(a, 0.0, 1.0);
}}
";

    /// <summary>For layers holding only additive-blended items: add their light on top.</summary>
    public static string Additive(bool linear) => $@"
shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform sampler2D tex : {Hint(linear)}filter_linear, repeat_disable;
uniform bool mirror = false;
uniform float edge_fade_x = 0.0;
uniform float edge_fade_y = 0.0;
uniform float opacity = 1.0;
uniform float brightness = 1.0;

void fragment() {{
    vec3 c = texture(tex, UV).rgb;
    float k = opacity;
    if (edge_fade_x > 0.0) {{ k *= smoothstep(0.0, edge_fade_x, min(UV.x, 1.0 - UV.x)); }}
    if (edge_fade_y > 0.0) {{ k *= smoothstep(0.0, edge_fade_y, min(UV.y, 1.0 - UV.y)); }}
    ALBEDO = c * brightness * k;
    ALPHA = 1.0;
}}
";

    public const string Solid = @"
shader_type spatial;
render_mode unshaded, cull_disabled, depth_test_disabled, shadows_disabled, blend_mix;
uniform vec4 color : source_color = vec4(1.0);
void fragment() {
    ALBEDO = color.rgb;
    ALPHA = color.a;
}
";

    public const string Controller = @"
shader_type spatial;
render_mode cull_back, shadows_disabled;
uniform vec4 color : source_color = vec4(0.12, 0.12, 0.14, 1.0);
void fragment() {
    float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 2.0);
    ALBEDO = color.rgb;
    EMISSION = vec3(0.9, 0.6, 0.25) * rim * 0.6;
    ROUGHNESS = 0.6;
}
";
}
