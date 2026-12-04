// Selection highlight, ground ring (SelectionHighlight): a disc mesh that follows the terrain
// (heights sampled on the CPU), drawn as a crisp ring at `radius` with a soft halo outside and
// a faint fill inside. Radius, flash and alpha are animated from C# (confirmation pulse,
// breathing). Depth is tested by hand: where opaque geometry hides the ring (a crown above it,
// the rock itself) only the ring line is drawn, with occluded_alpha (x-ray hint for targets).
// Stencil "greater 1": never drawn over the visible player figure (64). Drawn before the
// outline masks, so a highlighted crown does not cut the ring.
shader_type spatial;
render_mode unshaded, blend_mix, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
stencil_mode read, compare_greater, 1;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec4 color : source_color = vec4(0.3, 0.82, 1.0, 1.0);
uniform float energy = 1.0;
uniform float radius = 1.0;         // centre line of the ring (m)
uniform float half_width = 0.05;    // half line width (m) ...
uniform float min_px = 1.3;         // ... but never thinner than this many pixels
uniform float glow = 0.3;           // soft halo outside the line
uniform float fill = 0.1;           // faint disc inside the line
uniform float flash = 0.0;          // 0..1 confirmation flash (brighter, whiter)
uniform float alpha = 1.0;
uniform float occluded_alpha = 0.0;
uniform float mesh_radius = 2.0;    // outer edge of the disc mesh; everything fades out before it

varying vec2 v_local;
varying float v_px;

void vertex() {
	v_local = VERTEX.xz;
	vec3 v = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float persp = PROJECTION_MATRIX[3][3] == 0.0 ? -v.z : 1.0;
	// Metres per pixel at this depth, in pixels of a 900 px high view (like the outline width).
	v_px = persp * 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y) * clamp(VIEWPORT_SIZE.y / 900.0, 0.75, 2.5);
}

void fragment() {
	float d = length(v_local);
	float hw = max(half_width, min_px * v_px);
	float aa = max(fwidth(d), 1e-4);
	float off = d - radius;
	float line = 1.0 - smoothstep(hw - aa, hw + aa, abs(off));
	float halo_w = max(hw * 3.0, 0.1);
	float halo = glow * exp(-max(off, 0.0) / halo_w) * smoothstep(-aa, aa, off);
	float inner = fill * (0.35 + 0.65 * smoothstep(0.0, radius, d)) * (1.0 - smoothstep(-aa, aa, off));
	float edge = 1.0 - smoothstep(mesh_radius * 0.8, mesh_radius * 0.98, d);
	float a = max(line, max(halo, inner) * edge);

	float depth = texture(depth_tex, SCREEN_UV).r;
	vec4 scene = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	float scene_z = scene.z / scene.w;
	float tol = 0.25 + 0.004 * -VERTEX.z;
	if (VERTEX.z < scene_z - tol) {
		a = line * occluded_alpha;
	}
	a *= alpha * color.a;
	if (a <= 0.003) {
		discard;
	}
	vec3 c = mix(color.rgb, vec3(1.0), flash * 0.55);
	ALBEDO = c * energy * (1.0 + 0.6 * flash);
	ALPHA = clamp(a * (1.0 + 0.5 * flash), 0.0, 1.0);
}
