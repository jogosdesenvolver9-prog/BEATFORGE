shader_type canvas_item;

uniform float clock_time = 0.0;
uniform float beat_energy = 0.0;
uniform vec4 base_color : source_color = vec4(0.010, 0.017, 0.043, 1.0);
uniform vec4 cyan_color : source_color = vec4(0.12, 0.78, 0.98, 1.0);
uniform vec4 violet_color : source_color = vec4(0.47, 0.26, 0.96, 1.0);
uniform vec4 pink_color : source_color = vec4(0.98, 0.22, 0.57, 1.0);

float blob(vec2 p, vec2 center, vec2 scale, float falloff) {
    vec2 d = (p - center) * scale;
    return exp(-dot(d, d) * falloff);
}

void fragment() {
    vec2 uv = UV;
    vec2 p = uv - 0.5;
    float t = clock_time * 0.12;
    float energy = clamp(beat_energy, 0.0, 1.0);
    vec2 cyan_pos = vec2(0.12 + 0.08 * sin(t * 1.3), 0.22 + 0.06 * cos(t));
    vec2 violet_pos = vec2(0.90 + 0.06 * cos(t * 0.8), 0.73 + 0.08 * sin(t * 0.9));
    vec2 pink_pos = vec2(0.42 + 0.10 * sin(t * 0.55), 0.94 + 0.025 * cos(t));
    float cyan_glow = blob(uv, cyan_pos, vec2(1.3, 0.8), 7.2);
    float violet_glow = blob(uv, violet_pos, vec2(1.1, 0.85), 8.1);
    float pink_glow = blob(uv, pink_pos, vec2(0.8, 1.1), 10.0);
    float wave_a = sin(uv.y * 18.0 + sin(uv.x * 8.0 + t) * 2.0 + t * 1.4);
    float wave_b = sin(uv.y * 31.0 - uv.x * 5.0 - t * 1.1);
    float aurora = smoothstep(0.55, 1.0, (wave_a * 0.55 + wave_b * 0.45) * 0.5 + 0.5);
    float grid_x = smoothstep(0.988, 1.0, abs(sin((uv.x + 0.018 * sin(uv.y * 10.0 + t)) * 38.0)));
    float grid_y = smoothstep(0.991, 1.0, abs(sin(uv.y * 58.0)));
    float grid = max(grid_x, grid_y);
    float scan = 0.5 + 0.5 * sin(uv.y * 540.0 + t * 3.0);
    float vignette = 1.0 - smoothstep(0.26, 0.78, length(p * vec2(0.9, 0.65)));
    vec3 color = base_color.rgb;
    color += cyan_color.rgb * cyan_glow * (0.10 + energy * 0.16);
    color += violet_color.rgb * violet_glow * 0.13;
    color += pink_color.rgb * pink_glow * 0.055;
    color += mix(cyan_color.rgb, violet_color.rgb, uv.x) * aurora * 0.025;
    color += vec3(0.03, 0.08, 0.13) * grid * (0.30 + scan * 0.40);
    color *= 0.72 + vignette * 0.28;
    color += vec3(0.015, 0.045, 0.07) * energy * 0.07;
    COLOR = vec4(color, 1.0);
}
