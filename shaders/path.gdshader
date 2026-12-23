// 0.49: the gravel of finished paths and path sites (BuildingViewPaths.cs, BuildingViewWays.cs).
shader_type spatial;
render_mode cull_disabled;
#include "res://shaders/path_look.gdshaderinc"

void fragment() {
	vec2 slope;
	ALBEDO = path_colour(UV, slope);
	NORMAL = normalize((VIEW_MATRIX * vec4(normalize(vec3(slope.x, 1.0, slope.y)), 0.0)).xyz);
	ROUGHNESS = 0.95;
	SPECULAR = 0.25;
}
