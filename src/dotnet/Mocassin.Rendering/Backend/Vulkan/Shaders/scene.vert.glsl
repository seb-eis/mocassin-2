#version 450
layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec4 inModel0;
layout(location = 3) in vec4 inModel1;
layout(location = 4) in vec4 inModel2;
layout(location = 5) in vec4 inModel3;
layout(set = 0, binding = 0) uniform SceneUniforms {
    mat4 viewProjection;
    vec4 cameraPosition;
    vec4 ambient;
    vec4 dir0Direction;
    vec4 dir0Color;
    vec4 dir1Direction;
    vec4 dir1Color;
    vec4 pointPositionRange;
    vec4 pointColorIntensity;
} scene;
layout(location = 0) out vec3 outNormal;
layout(location = 1) out vec3 outWorldPosition;
void main() {
    mat4 model = mat4(inModel0, inModel1, inModel2, inModel3);
    vec4 world = model * vec4(inPosition, 1.0);
    outWorldPosition = world.xyz;
    outNormal = normalize(mat3(model) * inNormal);
    gl_Position = scene.viewProjection * world;
}
