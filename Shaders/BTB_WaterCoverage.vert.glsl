#version 450
layout(location=0) in vec3 point; // @vertex Position required
layout(set=0,binding=0) uniform View { mat4 camera; } scene;
layout(push_constant) uniform Placement { mat4 model; } chunk;
layout(set=2,binding=0) uniform Flood {
    vec4 stock[6];
    vec4 domain;
    vec4 channel;
} layer;
layout(set=2,binding=6) uniform sampler2D cells;
layout(location=0) out vec4 tint;
layout(location=1) out vec2 surface;
layout(location=2) out vec4 projected;
void main() {
    surface = point.xz;
    vec2 p = (surface + layer.domain.xy) * layer.domain.zw;
    vec4 weights = textureLod(cells, vec2(p.x, 1.0-p.y), 0.0);
    tint = vec4(1,1,1,dot(layer.channel, weights));
    projected = scene.camera * chunk.model * vec4(point, 1);
    gl_Position = projected;
}
