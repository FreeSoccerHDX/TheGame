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

global uniform float canopy_strength; // 0 = off, 1 = full (zoom, option, smoothed over time)
global uniform vec3 canopy_focus;     // centre of the character (world / render coordinates)
global uniform vec3 canopy_camera;    // position of the main camera; other views keep the crown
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
	ALBEDO = albedo.rgb * COLOR.rgb * tint;
	ROUGHNESS = roughness;
	SPECULAR = specular;
	METALLIC = 0.0;

	float cut = 1.0 - opacity;
	// Main camera only: shadow maps (orthographic or another position) keep the full crown.
	if (canopy_strength > 0.0 && PROJECTION_MATRIX[3][3] < 0.5
			&& distance(CAMERA_POSITION_WORLD, canopy_camera) < 0.25) {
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
