// 0.49: the soft edge of a path: the gravel thins out in patches between the grass. COLOR.a = 1 at the path, 0 outside.
shader_type spatial;
render_mode cull_disabled, depth_draw_never, shadows_disabled;
#include "res://shaders/path_look.gdshaderinc"

void fragment() {
	vec2 slope;
	ALBEDO = path_colour(UV, slope);
	NORMAL = normalize((VIEW_MATRIX * vec4(normalize(vec3(slope.x, 1.0, slope.y)), 0.0)).xyz);
	ROUGHNESS = 0.95;
	SPECULAR = 0.25;
	float rough = path_noise(UV, 2.5) * 0.6 + path_noise(UV + 57.0, 7.0) * 0.4;
	ALPHA = smoothstep(0.0, 0.32, COLOR.a * 1.25 - rough * 0.85);
}
