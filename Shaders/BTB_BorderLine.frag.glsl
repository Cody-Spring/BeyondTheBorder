#version 450


layout(location = 1) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Rect; // @default = vec4(0.0, 0.0, 250.0, 250.0)
    vec4 _Line; // @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _Outline; // @default = vec4(0.0, 0.0, 0.0, 0.0)
    vec4 _Shape; // @default = vec4(1.0, 0.1, 0.0, 0.0)
    vec4 _Pattern; // @default = vec4(0.6, 0.4, 1.0, 0.0)
    vec4 _Extra; // @default = vec4(0.6, 1.0, 0.0, 0.0)
} u;

float cov(float sd, float aa) { return clamp(sd / aa + 0.5, 0.0, 1.0); }
float modp(float a, float m) { return a - m * floor(a / m); }

void main()
{
    vec2 p = vUv;
    float cpp = max(max(length(dFdx(p)), length(dFdy(p))), 1e-4);
    float aa = cpp;

    float eW = u._Rect.x - p.x, eE = p.x - u._Rect.z, eS = u._Rect.y - p.y, eN = p.y - u._Rect.w;
    float d = eW; float t = p.y - u._Rect.y; float len = u._Rect.w - u._Rect.y;
    if (eE > d) { d = eE; t = u._Rect.w - p.y; len = u._Rect.w - u._Rect.y; }
    if (eS > d) { d = eS; t = u._Rect.z - p.x; len = u._Rect.z - u._Rect.x; }
    if (eN > d) { d = eN; t = p.x - u._Rect.x; len = u._Rect.z - u._Rect.x; }

    int style = int(u._Shape.x + 0.5);
    float offset = u._Shape.w;
    vec3 lineRgb = u._Line.rgb * u._Extra.y;
    vec3 outRgb = u._Outline.rgb * u._Extra.y;

    if (style == 2)
    {
        float depth = u._Pattern.x;
        int side = int(u._Pattern.y + 0.5);
        int falloff = int(u._Pattern.z + 0.5);
        float s0 = d - offset;
        float uu = -1.0;
        if (side != 1 && s0 >= 0.0) uu = s0 / depth;
        else if (side != 0 && s0 <= 0.0) uu = -s0 / depth;
        if (uu < 0.0 || uu > 1.0) discard;
        float k = 1.0 - uu;
        if (falloff == 1) k = k * k * (3.0 - 2.0 * k);
        else if (falloff == 2) k = clamp((1.0 - uu) * depth / aa, 0.0, 1.0);
        outColor = vec4(lineRgb, u._Line.a * k);
        return;
    }

    float w = u._Shape.z > 0.5 ? u._Shape.y * cpp : u._Shape.y;
    float hw = w * 0.5;
    bool outlined = u._Outline.a > 0.0;
    float o = outlined ? w * u._Extra.x : 0.0;
    float s = d - offset;
    float tt = t + offset, L = len + 2.0 * offset;
    float halfAll = hw + o;
    float fill, outer;

    if (style == 1)
    {
        float P = u._Pattern.x + u._Pattern.y;
        float sc = 1.0;
        bool snap = u._Pattern.z > 0.5;
        if (snap) sc = L / max(1.0, floor(L / P + 0.5)) / P;
        float Ps = P * sc, dash = u._Pattern.x * sc, gap = u._Pattern.y * sc;
        float local = modp(tt, Ps) - Ps * 0.5;
        float along = cov(dash * 0.5 - abs(local), aa);
        if (snap) along = max(along, max(cov(gap * 0.5 - tt, aa), cov(gap * 0.5 - (L - tt), aa)));
        along = max(along, max(cov(-tt, aa), cov(tt - L, aa)));
        fill = along * cov(hw - abs(s), aa);
        outer = along * cov(halfAll - abs(s), aa);
    }
    else if (style == 4)
    {
        float P = u._Pattern.x;
        if (u._Pattern.z > 0.5) P = L / max(1.0, floor(L / P + 0.5));
        float c = floor(tt / P + 0.5) * P;
        float dist = length(vec2(tt - c, s));
        fill = cov(hw - dist, aa);
        outer = cov(halfAll - dist, aa);
    }
    else if (style == 5)
    {
        float half = w * u._Pattern.x * 0.5;
        float a1 = abs(s - half), a2 = abs(s + half);
        fill = max(cov(hw - a1, aa), cov(hw - a2, aa));
        outer = max(cov(halfAll - a1, aa), cov(halfAll - a2, aa));
    }
    else if (style == 6)
    {
        float core = cov(hw - abs(s), aa);
        float rr = max(w * u._Pattern.x, aa);
        float q = clamp(1.0 - max(abs(s) - hw, 0.0) / rr, 0.0, 1.0);
        float a = u._Line.a * max(core, u._Pattern.y * q * q);
        if (a <= 0.0) discard;
        outColor = vec4(lineRgb, a);
        return;
    }
    else if (style == 7)
    {
        float arm = u._Pattern.x;
        fill = max(cov(arm - tt, aa), cov(arm - (L - tt), aa)) * cov(hw - abs(s), aa);
        outer = max(cov(arm + o - tt, aa), cov(arm + o - (L - tt), aa)) * cov(halfAll - abs(s), aa);
    }
    else
    {
        fill = cov(hw - abs(s), aa);
        outer = cov(halfAll - abs(s), aa);
    }

    float la = fill * u._Line.a;
    float oa = outlined ? max(outer - fill, 0.0) * u._Outline.a : 0.0;
    float a = la + oa * (1.0 - la);
    if (a <= 0.0) discard;
    outColor = vec4((lineRgb * la + outRgb * oa * (1.0 - la)) / a, a);
}
