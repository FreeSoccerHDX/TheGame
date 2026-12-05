// 0.19 seasons: snow on roofs and other upward faces of buildings (material_overlay, set by SeasonLook in winter).
// Alpha follows the snow cover of the season (global season_ground.a) and how much a face points up.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx;

global uniform vec4 season_ground;

void fragment() {
	vec3 wn = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
	float a = clamp(season_ground.a * 1.2, 0.0, 1.0) * smoothstep(0.3, 0.6, wn.y);
	if (a < 0.02) {
		discard;
	}
	ALBEDO = vec3(0.92, 0.94, 0.98);
	ROUGHNESS = 0.85;
	SPECULAR = 0.3;
	ALPHA = a;
}
