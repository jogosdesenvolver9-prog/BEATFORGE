shader_type canvas_item;
render_mode unshaded;

uniform vec4 line_color : source_color = vec4(0.32, 0.92, 1.0, 1.0);
uniform float shock_strength : hint_range(0.0, 1.0) = 0.0;
uniform float shock_phase : hint_range(0.0, 1.0) = 0.0;
uniform float scan_glow : hint_range(0.0, 2.0) = 0.35;

void fragment() {
    vec2 uv = UV;
    float center = abs(uv.y - 0.5);
    float core = 1.0 - smoothstep(0.04, 0.17, center);
    float shock = exp(-abs(center - shock_phase * 0.5) * 34.0) * shock_strength;
    float glow = exp(-center * 8.0) * scan_glow;
    float alpha = clamp(core + glow + shock, 0.0, 1.0);
    COLOR = vec4(line_color.rgb * (0.55 + glow + shock * 1.6), alpha * line_color.a);
}
