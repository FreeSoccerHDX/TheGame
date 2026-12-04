// Silhouette of the player character where something opaque (tree, rock, hill) hides it.
// Used as next pass of the character materials. Drawn without depth test; a fragment is
// kept only when the opaque scene in front of it is clearly closer, so the character
// never tints itself (body parts overlap by less than occluder_min).
shader_type spatial;
render_mode unshaded, blend_mix, depth_test_disabled, depth_draw_never, cull_back, shadows_disabled;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec4 color : source_color = vec4(1.0, 0.86, 0.55, 0.6);
uniform float occluder_min = 0.7; // metres between occluder and character before the silhouette shows

void fragment() {
	float depth = texture(depth_tex, SCREEN_UV).r;
	vec4 scene = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	float scene_z = scene.z / scene.w; // view space, negative in front of the camera
	if (VERTEX.z > scene_z - occluder_min) {
		discard;
	}
	float rim = 1.0 - abs(dot(normalize(NORMAL), normalize(VIEW)));
	ALBEDO = color.rgb;
	ALPHA = color.a * (0.55 + 0.45 * rim * rim);
}
