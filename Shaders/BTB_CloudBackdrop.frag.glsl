#version 450
layout(location = 1) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms {
    vec4 _Sky; // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _Bounds; // @default = vec4(250.0, 250.0, 48.0, 48.0)
    vec4 _Weather; // @default = vec4(0.0, 0.0, 0.0, 0.0)
    vec4 _CloudShape; // @default = vec4(1.0, 1.0, 1.0, 0.62)
    vec4 _CloudTone; // @default = vec4(1.0, 1.0, 1.0, 0.42)
    vec4 _CloudTint; // @default = vec4(1.0, 1.0, 1.0, 1.0)
    float _ShiftZ; // @default = 0.0
    float _Glow; // @default = 1.0
    float _FlashSeed; // @default = 0.0
    float _FadeStart; // @default = 0.82
    float _Mode; // @default = 0.0
} u;

layout(set = 2, binding = 1) uniform sampler2D _MainTex;
layout(set = 2, binding = 2) uniform sampler2D _HazeTex;

float cloudField(vec2 uv) {
    vec2 f = fract(uv);
    vec2 w = smoothstep(0.22, 0.48, abs(f - 0.5));
    float c00 = texture(_MainTex, fract(uv)).r;
    float c10 = texture(_MainTex, fract(uv + vec2(0.5, 0.0))).r;
    float c01 = texture(_MainTex, fract(uv + vec2(0.0, 0.5))).r;
    float c11 = texture(_MainTex, fract(uv + vec2(0.5, 0.5))).r;
    return mix(mix(c00, c10, w.x), mix(c01, c11, w.x), w.y);
}

float vaporHash(vec2 p) {
    p = fract(p * vec2(0.1031, 0.1030));
    p += dot(p, p.yx + 33.33);
    return fract((p.x + p.y) * p.x);
}

float vaporNoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = vaporHash(i);
    float b = vaporHash(i + vec2(1.0, 0.0));
    float c = vaporHash(i + vec2(0.0, 1.0));
    float d = vaporHash(i + vec2(1.0, 1.0));
    return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

void main() {
    vec2 pos = vUv - vec2(0.0, u._ShiftZ);

    float scale = max(u._CloudShape.x, 0.25);
    float density = clamp(u._CloudShape.y, 0.25, 2.5);
    float wispiness = clamp(u._CloudShape.z, 0.0, 2.0);
    float cornerRound = clamp(u._CloudShape.w, 0.0, 1.0);

    float brightness = clamp(u._CloudTone.x, 0.25, 2.0);
    float contrast = clamp(u._CloudTone.y, 0.1, 2.5);
    float weatherReact = clamp(u._CloudTone.z, 0.0, 2.0);
    float nightMin = clamp(u._CloudTone.w, 0.05, 1.0);

    vec3 tint = clamp(u._CloudTint.rgb, vec3(0.1), vec3(2.0));
    float lightningAmp = clamp(u._CloudTint.a, 0.0, 3.0);

    vec2 distanceOut = max(-pos, pos - u._Bounds.xy);
    vec2 uNorm = distanceOut / max(u._Bounds.zw, vec2(1.0));

    vec2 q = uNorm - vec2(1.0 - cornerRound);
    float dist = 1.0 + min(max(q.x, q.y), 0.0) + length(max(q, 0.0)) - cornerRound;

    float fadeStart = clamp(u._FadeStart, 0.0, 0.92);
    float band = max(1.0 - fadeStart, 0.08);
    float tRaw = (dist - fadeStart) / band;
    float t = clamp(tRaw, 0.0, 1.0);
    float edgeGuard = smoothstep(0.0, 0.05, dist);

    vec2 pScaled = pos / scale;

    float alpha;
    vec3 shade;
    float flashMod = 1.0;

    if (u._Mode < 0.5) {
        float cloudDiscard = -(0.275 * wispiness + 0.015);
        if (tRaw < cloudDiscard && dist < 0.96) discard;

        vec2 drift = vec2(u._Weather.w * 0.004, u._Weather.w * 0.002);
        float macroCloud = cloudField(pScaled * 0.0022 + drift * 0.08);
        float softCloud = cloudField(pScaled * 0.0045 - drift * 0.05 + vec2(0.37, 0.61));
        float cloud = smoothstep(0.18, 0.86, mix(macroCloud, softCloud, 0.38));

        float wispOffset = (macroCloud - 0.5) * (0.55 * wispiness) * (1.0 - t);
        float wispMask = smoothstep(0.0, 1.0, tRaw + wispOffset);

        float baseOpacity = mix(0.65 + 0.35 * cloud, 1.0, smoothstep(0.55, 1.0, t));
        float denseOpacity = clamp(baseOpacity * pow(density, 0.45), 0.0, 1.0);
        alpha = pow(wispMask, 1.25 / density) * denseOpacity * edgeGuard;
        alpha = max(alpha, smoothstep(0.97, 1.0, dist));

        vec3 baseShade = mix(vec3(0.62, 0.65, 0.68), vec3(0.95, 0.96, 0.98), cloud);
        shade = clamp(mix(vec3(0.785, 0.805, 0.83), baseShade, contrast), vec3(0.05), vec3(1.15));
        flashMod = 0.45 + 0.55 * cloud;
    } else if (u._Mode < 1.5) {
        float hazeDiscard = min(-0.12, 0.26 - 0.38 * wispiness);
        if (tRaw < hazeDiscard && dist < 0.94) discard;

        vec2 driftA = vec2(u._Weather.w * 0.00080, u._Weather.w * 0.00040);
        vec2 driftB = vec2(u._Weather.w * 0.00060, u._Weather.w * 0.00085);

        vec3 nA = texture(_HazeTex, pScaled * 0.0068 + driftA).rgb;
        vec2 pRot = mat2(0.80, -0.60, 0.60, 0.80) * pScaled;
        vec3 nB = texture(_HazeTex, pRot * 0.0155 + driftB).rgb;

        float macroShape = mix(nA.r, nB.r, 0.34);
        float clumps = mix(nA.g, nB.g, 0.56);
        float detail = mix(nA.b, nB.b, 0.50);

        float outerSeal = 1.0 - smoothstep(0.60, 0.98, t);
        float erodeField = macroShape * 0.50 + clumps * 0.38 + detail * 0.12;
        float bankDrive = tRaw + (erodeField - 0.54) * (0.82 * wispiness) * outerSeal;
        float denseAlpha = pow(smoothstep(0.28, 0.72, bankDrive), 1.0 / density);

        float clumpMask = smoothstep(0.08, 0.38, bankDrive);
        float veilZone = smoothstep(-0.08, 0.28, tRaw) * (1.0 - smoothstep(0.62, 0.96, t)) * clumpMask;
        float puffDensity = smoothstep(0.38, 0.82, clumps * 0.65 + detail * 0.35);
        float veilAlpha = clamp(veilZone * puffDensity * (0.42 * wispiness) * density, 0.0, 1.0);

        alpha = clamp(max(denseAlpha, veilAlpha) * pow(density, 0.35), 0.0, 1.0) * edgeGuard;
        alpha = max(alpha, smoothstep(0.94, 1.0, dist));

        float mistTone = clumps * 0.55 + detail * 0.45;
        vec3 outerMist = mix(vec3(0.76, 0.79, 0.83), vec3(0.82, 0.85, 0.89), mistTone);
        vec3 rimMist = mix(vec3(0.79, 0.82, 0.86), vec3(0.88, 0.90, 0.93), mistTone);
        float farCalm = smoothstep(0.40, 1.00, t);
        vec3 rawMist = mix(rimMist, outerMist, farCalm);
        float hazeContrast = contrast > 1.0 ? 1.0 + (contrast - 1.0) * 1.8 : contrast;
        shade = clamp(mix(vec3(0.81, 0.84, 0.88), rawMist, hazeContrast), vec3(0.10), vec3(1.15));
        flashMod = 0.35 + 0.65 * clumps;
    } else {
        float vaporDiscard = -(0.34 + 0.43 * wispiness);
        if (tRaw < vaporDiscard && dist < 0.92) discard;

        vec2 driftA = vec2(u._Weather.w * 0.0085, u._Weather.w * 0.0040);
        vec2 driftB = vec2(-u._Weather.w * 0.0055, u._Weather.w * 0.0070);

        vec2 pV = pScaled * 0.050;
        vec2 pRot = mat2(0.80, -0.60, 0.60, 0.80) * pV;

        float macro = vaporNoise(pV + driftA);
        float mid = vaporNoise(pRot * 2.05 + driftB + vec2(11.3, 7.1));
        float soft = vaporNoise(pV * 4.10 - driftA * 0.5 + vec2(23.7, 19.4));
        float vField = macro * 0.60 + mid * 0.30 + soft * 0.10;

        float outerSeal = 1.0 - smoothstep(0.66, 0.98, t);
        float bankDrive = tRaw + (vField - 0.50) * (0.96 * wispiness) * outerSeal;
        float bankAlpha = pow(smoothstep(0.14, 0.78, bankDrive), 1.10 / density);

        float veilNoise = vaporNoise(pRot * 1.40 - driftB * 0.8 + vec2(5.2, 17.8)) * 0.66
                        + vaporNoise(pV * 2.85 + driftA * 0.5 + vec2(31.1, 4.7)) * 0.34;
        float veilDrive = tRaw + 0.24 + (veilNoise - 0.50) * (0.82 * wispiness) * outerSeal;
        float veilZone = smoothstep(-0.08, 0.80, veilDrive) * (1.0 - smoothstep(0.68, 1.00, t));
        float veilAlpha = clamp(veilZone * (0.36 * (0.42 + 0.58 * veilNoise)) * (0.45 + 0.55 * wispiness) * density, 0.0, 0.72);

        alpha = (1.0 - (1.0 - bankAlpha) * (1.0 - veilAlpha)) * edgeGuard;
        alpha = max(alpha, smoothstep(0.92, 1.0, dist));

        float farCalm = smoothstep(0.35, 0.95, t);
        vec3 midCol = mix(vec3(0.690, 0.725, 0.768), vec3(0.665, 0.700, 0.745), farCalm);
        float toneVar = vField * 0.65 + veilNoise * 0.35 - 0.5;
        float vaporContrast = contrast > 1.0 ? 1.0 + (contrast - 1.0) * 1.6 : contrast;
        float depthAmp = 0.055 * (1.0 - 0.78 * farCalm) * vaporContrast;
        shade = clamp(midCol + vec3(toneVar * depthAmp), vec3(0.08), vec3(1.15));
        flashMod = 0.40 + 0.60 * vField;
    }

    shade *= tint * brightness;

    float rain = clamp(u._Weather.x - u._Weather.y * 0.65, 0.0, 1.0);
    shade *= max(0.25, 1.0 - 0.28 * rain * weatherReact);
    shade *= u._Sky.rgb * mix(nightMin, 1.0, smoothstep(0.0, 0.7, u._Glow));

    if (u._Weather.z > 0.001 && lightningAmp > 0.001) {
        vec2 fp = pos * 0.011 + vec2(u._FlashSeed * 1.37, u._FlashSeed * 2.13);
        float lobe = sin(fp.x + sin(fp.y * 0.73)) * cos(fp.y * 0.87 - cos(fp.x * 0.61));
        float sheet = smoothstep(0.35, 0.98, lobe * 0.5 + 0.5);
        float lightning = u._Weather.z * sheet * sheet * flashMod * lightningAmp;
        shade += vec3(0.30, 0.34, 0.40) * lightning;
    }

    outColor = vec4(shade, clamp(alpha, 0.0, 1.0));
}
