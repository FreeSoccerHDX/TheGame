// Sea and lakes at height 0. Colour and opacity follow the water thickness read
// from the depth buffer; a soft foam band marks shorelines. UV periods divide 256
// (floating-origin rebase step).
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform vec3 shallow_color : source_color = vec3(0.14, 0.58, 0.64);
uniform vec3 deep_color : source_color = vec3(0.03, 0.22, 0.42);
// Stylised: weaker, blurrier sky reflection so the water keeps its colour from above.
uniform float reflection = 0.18;
uniform float roughness = 0.22;
uniform float depth_fade = 6.0;    // metres until the deep colour dominates
uniform float opacity_fade = 1.0;  // metres until the ground is no longer visible through the water
uniform float foam_depth = 0.25;
uniform float normal_strength = 0.55;
// Scales the self-glow with daylight (day/night cycle, set by DayNightCycle; 1 = day).
uniform float light_level = 1.0;

varying vec3 v_world;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float depth = texture(depth_tex, SCREEN_UV).r;
	vec4 behind = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	behind.xyz /= behind.w;
	// Vertical water depth (ground below the surface), independent of the viewing angle.
	vec3 ground = (INV_VIEW_MATRIX * vec4(behind.xyz, 1.0)).xyz;
	float thickness = max(v_world.y - ground.y, 0.0);
	float t = 1.0 - exp(-thickness / depth_fade);

	vec2 uv1 = v_world.xz / 32.0 + TIME * vec2(0.010, 0.006);
	vec2 uv2 = v_world.xz / 64.0 + TIME * vec2(-0.007, 0.009);
	vec3 n = mix(texture(normal_tex, uv1).rgb, texture(normal_tex, uv2).rgb, 0.5);

	float foam = 1.0 - smoothstep(0.0, foam_depth, thickness);
	foam *= 0.55 + 0.45 * sin(TIME * 1.3 + (v_world.x + v_world.z) * 0.19635);

	vec3 col = mix(shallow_color, deep_color, t);
	ALBEDO = mix(col, vec3(0.92, 0.96, 0.97), clamp(foam, 0.0, 1.0) * 0.6);
	float opaque = 1.0 - exp(-thickness / opacity_fade);
	ALPHA = clamp(mix(0.55, 1.0, opaque) + foam * 0.2, 0.0, 1.0);
	NORMAL_MAP = n;
	NORMAL_MAP_DEPTH = normal_strength;
	EMISSION = col * 0.18 * light_level * (1.0 - foam);
	ROUGHNESS = roughness;
	SPECULAR = reflection;
}
