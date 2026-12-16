#version 450


layout(location = 0) in vec4 vColor;
layout(location = 1) in vec2 vUv;

layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color; // @color @default = vec4(0.1, 0.1, 0.1, 1.0)
} uMaterial;

void main()
{
    outColor = vec4(uMaterial._Color.rgb, vColor.a * uMaterial._Color.a);
}
