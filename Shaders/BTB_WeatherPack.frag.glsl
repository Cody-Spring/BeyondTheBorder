#version 450
layout(location=0) out vec4 packedWeather;
layout(set=2,binding=0) uniform MaterialUniforms {
    vec4 _Region;
    vec4 _Weather;
} config;
layout(set=2,binding=1) uniform sampler2D _TerrainData;
layout(set=2,binding=2) uniform sampler2D _Coverage;
layout(set=2,binding=3) uniform sampler2D _Edge;

void main() {
    ivec2 extent = ivec2(config._Region.zw);
    ivec2 size = textureSize(_TerrainData, 0);
    ivec2 at = ivec2(gl_FragCoord.xy);
    ivec2 cell = ivec2(at.x, extent.y - 1 - at.y);
    cell = (cell + extent + ivec2(config._Region.xy)) % extent;
    if (any(greaterThanEqual(cell, size))) {
        packedWeather = vec4(0,0,1,1);
        return;
    }
    cell.y = size.y - 1 - cell.y;
    vec4 field = texelFetch(_TerrainData, cell, 0);
    ivec4 code = ivec4(round(field * 255.0));
    if (code.b == 255) {
        packedWeather = texelFetch(_Edge, ivec2(code.r + 256 * code.g, 0), 0);
        if (config._Weather.x < 0.0) packedWeather.b = 1.0;
        return;
    }
    bool water = (code.b & 2) != 0;
    bool open = (code.b & 1) != 0;
    vec2 climate = texelFetch(_Coverage, cell, 0).rg;
    if (config._Weather.x < 0.0) {
        float ice = water ? climate.g : 0.0;
        float depth = config._Weather.y < 0.0 ? climate.r :
            (water && ice == 0.0 ? 0.0 : config._Weather.y);
        packedWeather = open ? vec4(depth, float((code.b >> 2) & 1), 1, max(0.0, field.a - ice))
                             : vec4(0,0,1,field.a);
    } else {
        float coefficient = float(code.r + 256 * code.g) / 8192.0;
        float pool = climate.r < 40.5/255.0 ? min(coefficient * config._Weather.x, config._Weather.z) : 0.0;
        packedWeather = !open || (code.b & 8) == 0 ? vec4(0) :
            (water ? vec4(0,0,1,1) : vec4(pool,config._Weather.y,0,1));
    }
}
