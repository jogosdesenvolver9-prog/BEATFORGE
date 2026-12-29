shader_type canvas_item;

uniform float clock_time = 0.0;
uniform float beat_energy = 0.0;
uniform vec4 base_color : source_color = vec4(0.012, 0.020, 0.050, 1.0);
uniform vec4 cyan_color : source_color = vec4(0.12, 0.72, 0.95, 1.0);
uniform vec4 violet_color : source_color = vec4(0.42, 0.26, 0.90, 1.0);

void fragment() {
    vec2 uv = UV;
    float time = clock_time * 0.16;
    vec2 p = uv - 0.5;
    float grid_x = smoothstep(0.985, 1.0, abs(sin((uv.x + 0.035 * sin(uv.y * 8.0 + time)) * 34.0)));
    float grid_y = smoothstep(0.985, 1.0, abs(sin(uv.y * 48.0)));
    float grid = max(grid_x, grid_y) * 0.07;
    vec2 cyan_pos = vec2(0.18 + 0.08 * sin(time), 0.20 + 0.07 * cos(time * 0.7));
    vec2 violet_pos = vec2(0.84 + 0.05 * cos(time * 0.6), 0.78 + 0.05 * sin(time * 0.8));
    float cyan_glow = exp(-dot((uv - cyan_pos) * vec2(1.2, 0.75), (uv - cyan_pos) * vec2(1.2, 0.75)) * 7.0);
    float violet_glow = exp(-dot((uv - violet_pos) * vec2(1.0, 0.8), (uv - violet_pos) * vec2(1.0, 0.8)) * 8.5);
    float scan = 0.5 + 0.5 * sin(uv.y * 520.0 + time * 2.0);
    float vignette = smoothstep(0.95, 0.18, length(p * vec2(0.8, 0.62)));
    vec3 color = base_color.rgb;
    color += cyan_color.rgb * cyan_glow * (0.11 + beat_energy * 0.12);
    color += violet_color.rgb * violet_glow * 0.12;
    color += vec3(0.025, 0.075, 0.12) * grid * (0.45 + scan * 0.55);
    color *= 0.72 + vignette * 0.28;
    COLOR = vec4(color, 1.0);
}
