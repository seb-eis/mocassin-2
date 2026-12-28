#version 450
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
layout(set = 0, binding = 1) uniform MaterialUniforms {
    vec4 color;
    vec4 params;
} material;
layout(location = 0) in vec3 inNormal;
layout(location = 1) in vec3 inWorldPosition;
layout(location = 0) out vec4 outColor;

vec3 directionalLight(vec3 base, vec3 n, vec3 specTint, float shininess, float specStrength, vec3 direction, vec4 lightColor, float intensity, vec3 viewDir) {
    if (intensity <= 0.0) return vec3(0.0);
    vec3 l = normalize(-direction);
    float ndl = max(dot(n, l), 0.0);
    vec3 result = base * lightColor.rgb * ndl * intensity;
    vec3 halfVector = normalize(l + viewDir);
    float spec = pow(max(dot(n, halfVector), 0.0), shininess) * specStrength;
    result += specTint * lightColor.rgb * spec * intensity;
    return result;
}

void main() {
    vec3 base = material.color.rgb;
    float opacity = clamp(material.color.a * material.params.z, 0.0, 1.0);
    if (opacity <= 0.0) discard;
    vec3 lit;
    if (material.params.w > 0.5) {
        lit = base;
    } else {
        vec3 n = normalize(inNormal);
        if (dot(n, n) < 0.5) n = vec3(0.0, 1.0, 0.0);
        vec3 viewDir = normalize(scene.cameraPosition.xyz - inWorldPosition);
        float roughness = clamp(material.params.x, 0.0, 1.0);
        float metallic = clamp(material.params.y, 0.0, 1.0);
        vec3 specTint = mix(vec3(0.35), base, metallic);
        float shininess = mix(64.0, 4.0, roughness);
        float specStrength = (1.0 - roughness) * 0.35;
        lit = base * scene.ambient.rgb;
        lit += directionalLight(base, n, specTint, shininess, specStrength, scene.dir0Direction.xyz, scene.dir0Color, scene.dir0Direction.w, viewDir);
        lit += directionalLight(base, n, specTint, shininess, specStrength, scene.dir1Direction.xyz, scene.dir1Color, scene.dir1Direction.w, viewDir);
        float pointIntensity = scene.pointColorIntensity.w;
        float pointRange = max(scene.pointPositionRange.w, 0.0001);
        if (pointIntensity > 0.0) {
            vec3 toLight = scene.pointPositionRange.xyz - inWorldPosition;
            float distance = length(toLight);
            if (distance > 0.0001 && distance < pointRange) {
                vec3 l = toLight / distance;
                float attenuation = max(0.0, 1.0 - distance / pointRange) * max(0.0, 1.0 - distance / pointRange);
                float ndl = max(dot(n, l), 0.0);
                lit += base * scene.pointColorIntensity.rgb * ndl * pointIntensity * attenuation;
                vec3 halfVector = normalize(l + viewDir);
                float spec = pow(max(dot(n, halfVector), 0.0), shininess) * specStrength;
                lit += specTint * scene.pointColorIntensity.rgb * spec * pointIntensity * attenuation;
            }
        }
    }
    outColor = vec4(clamp(lit, 0.0, 1.0) * opacity, opacity);
}
