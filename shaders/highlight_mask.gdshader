// Selection highlight, pass 1 of an outline (SelectionHighlight): marks the silhouette of the
// highlighted tree / rock / pile in the stencil buffer (value 1), so the outline passes that
// follow draw only outside of it. Drawn without depth test, so the whole silhouette is marked,
// also where it is hidden or where its crown is faded out (the outline never fills a crown).
// Stencil: "greater or equal 1" passes where the buffer is 0 or already 1 (every face of the mesh
// gets its chance to tint), never on pixels of the visible player figure (64, CharacterModel /
// fx_xray.gdshader), which are left untouched.
// Optionally tints the object's own visible surface with a soft rim (tint > 0): only where the
// opaque scene at that pixel IS this surface, so hidden or faded parts stay clear.
shader_type spatial;
render_mode unshaded, blend_mix, depth_test_disabled, depth_draw_never, cull_back, shadows_disabled, fog_disabled;
stencil_mode read, write, compare_greater_or_equal, 1;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec4 tint_color : source_color = vec4(1.0, 0.92, 0.7, 1.0);
uniform float tint = 0.0;       // 0 = invisible mask only
uniform float energy = 1.0;

void fragment() {
	float a = 0.0;
	if (tint > 0.0) {
		float depth = texture(depth_tex, SCREEN_UV).r;
		vec4 scene = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
		float scene_z = scene.z / scene.w; // view space, negative in front of the camera
		float tol = 0.06 + 0.002 * -VERTEX.z;
		if (abs(VERTEX.z - scene_z) < tol) {
			float facing = abs(dot(normalize(NORMAL), normalize(VIEW)));
			float rim = 1.0 - facing;
			a = tint * (0.3 + 0.7 * rim * rim);
		}
	}
	ALBEDO = tint_color.rgb * energy;
	ALPHA = clamp(a, 0.0, 1.0);
}
