// Tree crown of the decoration meshes (Decorations). Looks exactly like the StandardMaterial3D it
// replaces (albedo × vertex/instance colour, roughness, default specular), plus the canopy fade
// (CanopyFade): crown fragments between the main camera and the player character are dithered
// away inside a soft circle around the character, so the figure stays visible under trees.
// The fade is an ordered dither with discard (no blending), so depth sorting stays correct.
// Shadow passes (another camera) always see the full crown.
// The global parameters are registered at runtime by CanopyFade before this shader is loaded.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec4 albedo : source_color = vec4(1.0);
uniform float roughness : hint_range(0.0, 1.0) = 0.9;
uniform float specular : hint_range(0.0, 1.0) = 0.5;
// Effect proxies (HarvestEffects): the MultiMesh instance colour baked in, and the dithered
// fade-out of a felled tree (1 = solid).
uniform vec3 tint = vec3(1.0);
uniform float opacity : hint_range(0.0, 1.0) = 1.0;
// 0 = the seasons do not change it (plants of jungle, savanna, desert and snow land).
uniform float seasonal = 1.0;

global uniform float canopy_strength; // 0 = off, 1 = full (zoom, option, smoothed over time)
global uniform vec3 canopy_focus;     // centre of the character (world / render coordinates)
global uniform vec3 canopy_camera;    // position of the main camera; other views keep the crown
// 0.19 seasons (SeasonLook): season_leaf.rgb = colour the crowns turn to (times their brightness), .a = snow on top;
// season_leaf_shift = how far broadleaf crowns turn (autumn 1); conifers turn only a little.
global uniform vec4 season_leaf;
global uniform float season_leaf_shift;
global uniform vec4 canopy_ghost;     // 0.49 building being placed: middle and radius (0 = none)
global uniform vec4 canopy_shape;     // x: inner, y: outer radius (m at the character's depth),
                                      // z: depth behind the centre still fully cut, w: no cut beyond

// Ordered 8×8 Bayer threshold in [0, 1).
float bayer2(vec2 a) {
	a = floor(a);
	return fract(a.x * 0.5 + a.y * a.y * 0.75);
}
float bayer4(vec2 a) {
	return bayer2(0.5 * a) * 0.25 + bayer2(a);
}
float bayer8(vec2 a) {
	return bayer4(0.5 * a) * 0.25 + bayer2(a);
}

void fragment() {
	vec3 base = albedo.rgb * COLOR.rgb * tint;
	// 0.19: broadleaf crowns (the lighter green material) turn with the seasons, conifers barely.
	float broadleaf = step(0.045, albedo.r); // linear red: broadleaf 0.30 (sRGB) = 0.073, conifer 0.16 = 0.022
	float luma = dot(base, vec3(0.3, 0.59, 0.11));
	base = mix(base, luma * season_leaf.rgb, seasonal * season_leaf_shift * mix(0.12, 1.0, broadleaf));
	float white = season_leaf.a * seasonal;
	if (white > 0.001) {
		vec3 wn = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
		base = mix(base, vec3(0.9, 0.93, 0.97), white * smoothstep(0.15, 0.65, wn.y));
	}
	ALBEDO = base;
	ROUGHNESS = roughness;
	SPECULAR = specular;
	METALLIC = 0.0;

	float cut = 1.0 - opacity;
	// Main camera only: shadow maps (orthographic or another position) keep the full crown.
	bool main_view = PROJECTION_MATRIX[3][3] < 0.5 && distance(CAMERA_POSITION_WORLD, canopy_camera) < 0.25;
	if (canopy_ghost.w > 0.0 && main_view) {
		vec3 g = (VIEW_MATRIX * vec4(canopy_ghost.xyz, 1.0)).xyz;
		float g_depth = -g.z;
		float g_at = distance(VERTEX.xy * (g_depth / max(-VERTEX.z, 0.001)), g.xy);
		float g_front = 1.0 - smoothstep(g_depth + canopy_ghost.w, g_depth + canopy_ghost.w + 1.5, -VERTEX.z);
		cut = max(cut, 0.86 * (1.0 - smoothstep(canopy_ghost.w, canopy_ghost.w + 1.6, g_at)) * g_front);
	}
	if (canopy_strength > 0.0 && main_view) {
		vec3 focus = (VIEW_MATRIX * vec4(canopy_focus, 1.0)).xyz;
		float focus_depth = -focus.z;
		float depth = -VERTEX.z;
		// Where the view ray through this fragment crosses the character's depth.
		vec2 at = VERTEX.xy * (focus_depth / max(depth, 0.001));
		float circle = 1.0 - smoothstep(canopy_shape.x, canopy_shape.y, distance(at, focus.xy));
		float front = 1.0 - smoothstep(focus_depth + canopy_shape.z, focus_depth + canopy_shape.w, depth);
		cut = max(cut, canopy_strength * circle * front);
	}
	if (cut > bayer8(FRAGCOORD.xy)) {
		discard;
	}
}
