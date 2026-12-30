// Selection highlight, pass 0 of an outline (0.52.1): tints the object's own visible surface with a soft rim, every pixel
// exactly once. Before, the mask pass did it for every face within the tolerance below: where two parts of a building lie
// close behind each other (beam on wall, stones of a base) the tint was added twice and showed as bright patches.
// The first face that is the visible surface writes stencil 1, "greater" then refuses the others; faces that are not
// visible are discarded and leave the stencil alone. The mask pass afterwards marks the whole silhouette.
shader_type spatial;
render_mode unshaded, blend_mix, depth_test_disabled, depth_draw_never, cull_back, shadows_disabled, fog_disabled;
stencil_mode read, write, compare_greater, 1;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec4 tint_color : source_color = vec4(1.0, 0.92, 0.7, 1.0);
uniform float tint = 0.0;       // 0 = nothing drawn
uniform float energy = 1.0;

void fragment() {
	if (tint <= 0.0) discard;
	float depth = texture(depth_tex, SCREEN_UV).r;
	vec4 scene = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	float scene_z = scene.z / scene.w; // view space, negative in front of the camera
	float tol = 0.06 + 0.002 * -VERTEX.z;
	if (abs(VERTEX.z - scene_z) >= tol) discard;
	float facing = abs(dot(normalize(NORMAL), normalize(VIEW)));
	float rim = 1.0 - facing;
	ALBEDO = tint_color.rgb * energy;
	ALPHA = clamp(tint * (0.3 + 0.7 * rim * rim), 0.0, 1.0);
}
