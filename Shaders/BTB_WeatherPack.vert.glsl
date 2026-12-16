#version 450
layout(location=0) in vec3 position; // @vertex Position required
void main() {
    gl_Position = vec4(position.xy, 0.5, 1.0);
}
