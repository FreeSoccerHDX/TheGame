// 0.49: rim on the ground around a path cell or a field (BuildingViewHighlight49.cs): a thin line with a soft glow along
// the edge of the footprint, on a sheet that follows the ground. No box, nothing over the gravel itself.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, depth_test_disabled;
stencil_mode read, compare_not_equal, 64;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec4 color : source_color = vec4(1.0, 0.9, 0.64, 1.0);
uniform float energy = 1.25;
uniform float alpha = 1.0;
uniform float fill = 0.0;
uniform vec2 half_size = vec2(0.5);

varying vec2 v_local;

void vertex() {
	v_local = VERTEX.xz;
}

void fragment() {
	const float corner = 0.14;
	vec2 q = abs(v_local) - half_size + corner;
	float d = length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - corner;
	float px = max(fwidth(v_local.x), fwidth(v_local.y));
	float hw = max(0.022, px * 1.1);
	float line = 1.0 - smoothstep(hw, hw + px * 1.2, abs(d));
	float glow = 0.34 * exp(-abs(d) / max(0.07, px * 2.5));
	float a = max(line, max(glow, d < 0.0 ? fill : 0.0));
	float depth = texture(depth_tex, SCREEN_UV).r;
	vec4 scene = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	if (VERTEX.z < scene.z / scene.w - (0.2 + 0.004 * -VERTEX.z)) {
		discard; // something stands in front
	}
	ALBEDO = color.rgb * energy;
	ALPHA = clamp(a * alpha, 0.0, 1.0);
}
