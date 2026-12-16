#version 450

layout(location = 0) in vec3 domainPosition; // @vertex Position required
layout(location = 2) in vec4 tint; // @vertex Color optional @default = vec4(1.0, 1.0, 1.0, 1.0)
layout(location = 3) in vec2 padding; // @vertex TexCoord0 required

layout(set = 0, binding = 0) uniform VertexUniforms { mat4 ViewProj; } camera;
layout(push_constant) uniform DrawTransform { mat4 modelMatrix; } draw;

layout(location = 0) out vec4 fragmentTint;
layout(location = 1) out vec2 flowPosition;
layout(location = 2) out vec4 screenPosition;
layout(location = 3) out vec2 surfacePosition;

void main()
{
    flowPosition = domainPosition.xz;
    surfacePosition = flowPosition - padding;
    fragmentTint = tint;
    screenPosition = camera.ViewProj * (draw.modelMatrix * vec4(domainPosition, 1.0));
    gl_Position = screenPosition;
}
