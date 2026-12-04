// Selection highlight, outline band (SelectionHighlight): the highlighted mesh (smooth normals)
// grown along its normals by a fixed number of screen pixels, drawn only where the stencil is
// still 0 – outside the silhouette marked by highlight_mask.gdshader, outside the visible player
// figure (64) and outside bands drawn before (each band writes 1, so overlapping parts of the
// hull never blend twice). A thin bright line plus a wider faint halo gives a soft edge.
// Depth is tested by hand against the opaque scene: where something hides the band it is drawn
// with occluded_alpha (x-ray hint for the target, 0 for hover).
// Where CanopyFade cuts crowns away around the player (same globals and maths as
// canopy_crown.gdshader), the band of a crown keeps only cut_keep of its alpha, so no outline
// floats around a crown that is not there; trunks (below cut_min_y) and rocks are never cut.
shader_type spatial;
render_mode unshaded, blend_mix, depth_test_disabled, depth_draw_never, cull_back, shadows_disabled, fog_disabled, skip_vertex_transform;
stencil_mode read, write, compare_greater, 1;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec4 color : source_color = vec4(1.0, 0.92, 0.7, 1.0);
uniform float energy = 1.0;          // > 1 keeps the colour bright after tone mapping
uniform float width_px = 3.0;        // growth of the silhouette in pixels (at 900 px viewport height)
uniform float alpha = 1.0;
uniform float occluded_alpha = 0.0;  // alpha factor where opaque geometry hides the band
uniform float cut_keep = 1.0;        // alpha factor where the canopy fade cuts crowns (1 = no cut)
uniform float cut_min_y = 1e9;       // render-space height below which the cut does not apply

// Registered at runtime by CanopyFade (SelectionHighlight calls CanopyFade.EnsureGlobals first).
global uniform float canopy_strength;
global uniform vec3 canopy_focus;
global uniform vec3 canopy_camera;
global uniform vec4 canopy_shape;

void vertex() {
	vec3 v = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 n = normalize(MODELVIEW_NORMAL_MATRIX * NORMAL);
	// Grow only across the view ray: the silhouette widens, the depth stays.
	vec3 ray = normalize(v);
	vec3 side = n - ray * dot(n, ray);
	// Metres per pixel at this depth (perspective) or for the whole view (orthogonal).
	float persp = PROJECTION_MATRIX[3][3] == 0.0 ? -v.z : 1.0;
	// abs(): the projection carries a Y flip for the render target, so [1][1] may be negative.
	float px = persp * 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
	float scale = clamp(VIEWPORT_SIZE.y / 900.0, 0.75, 2.5);
	scale *= 1.0 + 0.4 * smoothstep(35.0, 140.0, -v.z); // a bit bolder far out, where objects get small
	VERTEX = v + side * (width_px * scale * px);
	NORMAL = n;
}

void fragment() {
	float depth = texture(depth_tex, SCREEN_UV).r;
	vec4 scene = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	float scene_z = scene.z / scene.w; // view space, negative in front of the camera
	float tol = 0.2 + 0.004 * -VERTEX.z;
	float vis = VERTEX.z >= scene_z - tol ? 1.0 : occluded_alpha;
	float keep = 1.0;
	if (cut_keep < 1.0 && canopy_strength > 0.0 && PROJECTION_MATRIX[3][3] < 0.5
			&& distance(CAMERA_POSITION_WORLD, canopy_camera) < 0.25
			&& (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).y > cut_min_y) {
		vec3 focus = (VIEW_MATRIX * vec4(canopy_focus, 1.0)).xyz;
		float focus_depth = -focus.z;
		float frag_depth = -VERTEX.z;
		vec2 at = VERTEX.xy * (focus_depth / max(frag_depth, 0.001));
		float circle = 1.0 - smoothstep(canopy_shape.x, canopy_shape.y, distance(at, focus.xy));
		float front = 1.0 - smoothstep(focus_depth + canopy_shape.z, focus_depth + canopy_shape.w, frag_depth);
		keep = mix(1.0, cut_keep, canopy_strength * circle * front);
	}
	float a = alpha * vis * keep * color.a;
	if (a <= 0.003) {
		discard; // also keeps the stencil free for a later band
	}
	ALBEDO = color.rgb * energy;
	ALPHA = clamp(a, 0.0, 1.0);
}
