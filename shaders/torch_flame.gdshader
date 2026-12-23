// 0.49: the small flame of a torch (CaveFlame49.cs). UV.y = 0 at the wick, 1 at the tip: the tip sways and the flame
// stretches in the wind of its own heat; bright yellow inside, orange outside, thin at the tip.
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, fog_disabled, shadows_disabled;

uniform vec3 core : source_color = vec3(1.0, 0.86, 0.42);
uniform vec3 edge : source_color = vec3(1.0, 0.36, 0.08);
uniform float strength = 1.6;

float wave(float t) {
	return sin(t) * 0.6 + sin(t * 2.3 + 1.7) * 0.4;
}

void vertex() {
	float seed = dot(NODE_POSITION_WORLD, vec3(1.7, 0.9, 2.3));
	float h = UV.y * UV.y;
	VERTEX.x += wave(TIME * 6.1 + seed) * 0.075 * h;
	VERTEX.z += wave(TIME * 5.3 + seed * 1.9) * 0.075 * h;
	VERTEX.y += wave(TIME * 8.7 + seed * 0.7) * 0.05 * UV.y;
	float swell = 1.0 + 0.14 * sin(TIME * 11.0 + seed + UV.y * 5.0);
	VERTEX.xz *= mix(1.0, swell, 0.6);
}

void fragment() {
	float facing = abs(dot(normalize(NORMAL), normalize(VIEW)));
	float body = smoothstep(0.0, 0.75, facing);
	float tip = 1.0 - smoothstep(0.45, 1.0, UV.y);
	ALBEDO = mix(edge, core, body * tip) * strength;
	ALPHA = clamp(body * (0.35 + 0.65 * tip), 0.0, 1.0);
}
