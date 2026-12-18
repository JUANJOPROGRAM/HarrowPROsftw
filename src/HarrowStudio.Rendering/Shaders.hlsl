// Sombreado del mando: materiales fisicos (GGX) con luces de estudio, sombra proyectada y halo de las luces LED.

cbuffer Frame : register(b0)
{
    row_major float4x4 ViewProjection;
    row_major float4x4 LightProjection;
    float4 Eye;
    float4 Key; // direccion hacia la luz principal
};

cbuffer Object : register(b1)
{
    row_major float4x4 World;
    float4 Albedo;    // rgb lineal, a = rugosidad
    float4 Emissive;  // rgb lineal, a = intensidad de la textura de luz
    float4 Highlight; // rgb lineal, a = 1 si hay textura de superficie
};

cbuffer Post : register(b2)
{
    float4 Step;   // xy = paso del desenfoque
    float4 Shadow; // centro (xy) y radios (zw) de la sombra del suelo, en coordenadas de textura
};

Texture2D SurfaceMap : register(t0);
Texture2D GlowMap : register(t1);
Texture2D ShadowMap : register(t2);
SamplerState Smooth : register(s0);
SamplerComparisonState Compare : register(s1);

struct Input { float3 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD; };
struct Varying { float4 clip : SV_Position; float3 world : WORLD; float3 normal : NORMAL; float2 uv : TEXCOORD; };

Varying SceneVS(Input input)
{
    Varying o;
    float4 world = mul(float4(input.position, 1), World);
    o.world = world.xyz;
    o.clip = mul(world, ViewProjection);
    o.normal = mul(input.normal, (float3x3)World);
    o.uv = input.uv;
    return o;
}

float4 ShadowVS(Input input) : SV_Position
{
    return mul(mul(float4(input.position, 1), World), LightProjection);
}

float Panel(float3 d, float3 center, float3 up, float2 size, float blur)
{
    float3 axis = normalize(center);
    float along = dot(d, axis);
    if (along < .02) return 0;
    float3 right = normalize(cross(up, axis));
    float3 vertical = cross(axis, right);
    float2 p = abs(float2(dot(d, right), dot(d, vertical)) / along);
    float2 edge = 1 - smoothstep(size - blur, size + blur, p);
    return edge.x * edge.y;
}

// Estudio fotografico: techo luminoso, dos tiras laterales y un contraluz rojo.
float3 Studio(float3 d, float roughness)
{
    float blur = .06 + roughness * .9;
    float dim = 1 / (1 + roughness * 2.2);
    float3 light = lerp(float3(.012, .013, .016), float3(.075, .080, .092), smoothstep(-.9, 1, d.y));
    light += Panel(d, float3(-.1, 1, .55), float3(0, 0, 1), float2(1.1, .30), blur) * float3(1.0, 1.0, 1.04) * 2.6 * dim;
    light += Panel(d, float3(-1, .25, .30), float3(0, 1, 0), float2(.16, .9), blur) * float3(.80, .90, 1.0) * 1.5 * dim;
    light += Panel(d, float3(1, .10, .05), float3(0, 1, 0), float2(.14, .8), blur) * float3(1.0, .26, .30) * 1.5 * dim;
    return light;
}

float ShadowAt(float3 world, float3 normal)
{
    // Donde la luz solo roza, la sombra se funde con la de la propia forma: asi no salen escalones.
    float facing = dot(normal, Key.xyz);
    float4 p = mul(float4(world + normal * lerp(.035, .012, saturate(facing)), 1), LightProjection);
    float2 uv = p.xy * float2(.5, -.5) + .5;
    float sum = 0;
    [unroll] for (int y = -2; y <= 2; y++)
        [unroll] for (int x = -2; x <= 2; x++)
            sum += ShadowMap.SampleCmpLevelZero(Compare, uv + float2(x, y) * 2.4 / 2048, p.z - .0015);
    return sum / 25 * smoothstep(.02, .35, facing);
}

float3 Light(float3 n, float3 v, float3 l, float3 color, float3 albedo, float roughness)
{
    float nl = saturate(dot(n, l));
    float3 h = normalize(l + v);
    float nv = saturate(dot(n, v)) + 1e-4, nh = saturate(dot(n, h)), vh = saturate(dot(v, h));
    float a = roughness * roughness, a2 = a * a;
    float q = nh * nh * (a2 - 1) + 1;
    float d = a2 / (3.14159 * q * q);
    float k = (roughness + 1) * (roughness + 1) / 8;
    float g = 1 / ((nv * (1 - k) + k) * (nl * (1 - k) + k) * 4);
    float f = .04 + .96 * pow(abs(1 - vh), 5);
    return (albedo / 3.14159 + d * g * f) * color * nl;
}

float4 ScenePS(Varying input, bool front : SV_IsFrontFace) : SV_Target
{
    float3 n = normalize(input.normal);
    float3 v = normalize(Eye.xyz - input.world);
    float3 map = SurfaceMap.Sample(Smooth, input.uv).rgb;
    float4 glow = GlowMap.Sample(Smooth, input.uv);
    float3 albedo = Albedo.rgb;
    float roughness = Albedo.a;

    // El relieve (costuras, trama de las empunaduras) sale del propio dibujo.
    float height = dot(map, .333) * .013 * Highlight.a;
    float3 px = ddx(input.world), py = ddy(input.world);
    float3 r1 = cross(py, n), r2 = cross(n, px);
    float area = dot(px, r1);
    float3 slope = sign(area) * (ddx(height) * r1 + ddy(height) * r2);
    float3 change = fwidth(n);
    if (Highlight.a > 0)
    {
        n = normalize(abs(area) * n - slope + n * 1e-9);
        albedo = pow(abs(map), 2.2);
    }

    // Sin esto, los cantos muy curvos parpadean al girar.
    roughness = saturate(max(roughness, sqrt(dot(change, change)) * .35));

    float shadow = ShadowAt(input.world, normalize(input.normal));
    float3 color = Light(n, v, Key.xyz, float3(1, .98, .95) * 3.9 * shadow, albedo, roughness);
    color += Light(n, v, normalize(float3(.9, .15, .55)), float3(.62, .66, .78) * 1.1, albedo, roughness);
    color += Light(n, v, normalize(float3(-.5, -.5, .8)), float3(.6, .65, .8) * .40, albedo, roughness);

    float nv = saturate(dot(n, v));
    float3 ambient = lerp(float3(.24, .245, .27), float3(.62, .63, .67), n.y * .5 + .5);
    color += albedo * ambient;
    float4 c = roughness * float4(-1, -.0275, -.572, .022) + float4(1, .0425, 1.04, -.04);
    float a = min(c.x * c.x, exp2(-9.28 * nv)) * c.x + c.y;
    float reflectance = .04 * (-1.04 * a + c.z) + 1.04 * a + c.w;
    color += Studio(reflect(-v, n), roughness) * reflectance * lerp(.55, 1, shadow);

    color += pow(abs(glow.rgb), 1.6) * Emissive.a + Emissive.rgb;
    float rim = (1 - nv) * (1 - nv);
    color += Highlight.rgb * (.30 + .55 * saturate(n.y * .5 + .6) + .9 * rim);
    return float4(front ? color : float3(.002, .002, .003), 1);
}

struct Screen { float4 clip : SV_Position; float2 uv : TEXCOORD; };

Screen ScreenVS(uint id : SV_VertexID)
{
    Screen o;
    o.uv = float2((id << 1) & 2, id & 2);
    o.clip = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

float4 BrightPS(Screen input) : SV_Target
{
    float3 c = 0;
    [unroll] for (int y = 0; y < 2; y++)
        [unroll] for (int x = 0; x < 2; x++)
            c += min(SurfaceMap.SampleLevel(Smooth, input.uv + (float2(x, y) * 2 - 1) * Step.xy, 0).rgb, 6);
    c /= 4;
    float peak = max(c.r, max(c.g, c.b));
    return float4(c * smoothstep(.9, 1.6, peak), 1);
}

float4 BlurPS(Screen input) : SV_Target
{
    float3 sum = 0;
    float total = 0;
    [unroll] for (int i = -10; i <= 10; i++)
    {
        float w = exp(-i * i / 38.0);
        sum += SurfaceMap.SampleLevel(Smooth, input.uv + Step.xy * i, 0).rgb * w;
        total += w;
    }
    return float4(sum / total, 1);
}

float3 Develop(float3 c)
{
    c = saturate(c * (2.51 * c + .03) / (c * (2.43 * c + .59) + .14));
    return pow(abs(c), 1 / 2.2);
}

float4 FinishPS(Screen input) : SV_Target
{
    float4 scene = SurfaceMap.SampleLevel(Smooth, input.uv, 0);
    float3 halo = GlowMap.SampleLevel(Smooth, input.uv, 0).rgb * .24;
    float2 ground = (input.uv - Shadow.xy) / Shadow.zw;
    float far = length(ground);
    float alpha = scene.a + (1 - scene.a) * .62 * exp(-3.2 * far * far) * (1 - smoothstep(.6, 1.5, far));
    float3 color = Develop(scene.rgb / max(scene.a, 1e-3) + halo) * scene.a + Develop(halo) * (1 - scene.a);
    // Fondo propio: WinUI no deja ver a traves del panel 3D lo que la interfaz pinta detras.
    float glowing = 1 - smoothstep(0, .78, length((input.uv - float2(.5, .46)) * float2(1, 1.1)));
    color += lerp(float3(.043, .047, .057), float3(.158, .168, .196), glowing * glowing) * (1 - alpha);
    // Ruido minimo contra las bandas en los degradados oscuros.
    float noise = frac(sin(dot(input.clip.xy, float2(12.9898, 78.233))) * 43758.5453) - .5;
    return float4(saturate(color + noise / 255), 1);
}
