// Fluessiges Glas: bricht den Hintergrund zum Rand hin wie eine Linse, trennt dort leicht die
// Farben und setzt helle Lichtkanten. Uebersetzen: python compile.py (erzeugt LiquidGlass.ps).
sampler2D input : register(s0);
float4 shape : register(c0); // Breite, Hoehe, Eckenradius, Brechung (px)
float4 look : register(c1);  // Mattheit (px), Lichtkante, Farbsaum, Saettigung

float RoundedBox(float2 p, float2 half_size, float radius)
{
    float2 q = abs(p) - half_size + radius;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float2 size = max(shape.xy, 1.0);
    float2 h = size * 0.5;
    float r = min(shape.z, min(h.x, h.y));
    float2 p = (uv - 0.5) * size;
    float d = RoundedBox(p, h, r);

    // 0 in der Mitte, 1 direkt an der Kante
    float band = clamp(min(h.x, h.y) * 0.55, 10.0, 34.0);
    float t = saturate(1.0 + d / band);
    float bend = t * t * t;

    float2 g = float2(
        RoundedBox(p + float2(1.0, 0.0), h, r) - RoundedBox(p - float2(1.0, 0.0), h, r),
        RoundedBox(p + float2(0.0, 1.0), h, r) - RoundedBox(p - float2(0.0, 1.0), h, r));
    float2 n = g / max(length(g), 0.0001);

    float2 offset = -n * bend * shape.w / size;
    float2 suv = saturate(uv + offset);

    float4 c = 0.0;
    for (int i = 0; i < 10; i++)
    {
        float a = i * 2.39996;
        float radius = sqrt((i + 0.5) / 10.0) * look.x;
        float2 o = float2(cos(a), sin(a)) * radius / size;
        c += tex2Dlod(input, float4(saturate(suv + o), 0.0, 0.0));
    }
    c *= 0.1;

    float2 fringe = offset * look.z;
    c.r = lerp(c.r, tex2Dlod(input, float4(saturate(suv + fringe), 0.0, 0.0)).r, bend);
    c.b = lerp(c.b, tex2Dlod(input, float4(saturate(suv - fringe), 0.0, 0.0)).b, bend);

    float luma = dot(c.rgb, float3(0.2126, 0.7152, 0.0722));
    c.rgb = saturate(lerp(luma.xxx, c.rgb, look.w));

    float2 light = normalize(float2(-0.55, -0.83));
    float rim = smoothstep(-1.8, -0.4, d) * (1.0 - smoothstep(-0.4, 0.0, d));
    float spec = pow(saturate(dot(n, light)), 4.0) + 0.35 * pow(saturate(dot(n, -light)), 5.0);
    float glow = pow(t, 6.0) * 0.04;
    c.rgb = saturate(c.rgb + (rim * spec * 0.45 + glow) * look.y * c.a);
    return c * saturate(0.5 - d);
}
