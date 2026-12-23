// 0.49: a falling snowflake (Precipitation.CreateSnow): a soft round spot turned to the camera, every flake its own size,
// never thinner than about a pixel far away and faded out right in front of the lens.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform;

uniform vec4 color : source_color = vec4(0.97, 0.98, 1.0, 0.9);
uniform float light = 1.0;      // daylight (DayNightCycle)
uniform float min_px = 0.0016;  // metres per metre of distance

varying float v_alpha;
varying float v_soft;

void vertex() {
	float n = fract(sin(float(INSTANCE_ID) * 12.9898) * 43758.5453);
	vec3 centre = MODEL_MATRIX[3].xyz;
	float d = distance(centre, CAMERA_POSITION_WORLD);
	float size = mix(0.035, 0.105, n * n);
	float shown = max(size, d * min_px * 1.6);
	VERTEX = (VIEW_MATRIX * vec4(centre, 1.0)).xyz + vec3(VERTEX.xy * shown, 0.0);
	NORMAL = vec3(0.0, 0.0, 1.0);
	// A flake drawn larger than it is gets fainter instead.
	v_alpha = color.a * smoothstep(1.0, 4.5, d) * clamp(size / shown + 0.35, 0.0, 1.0);
	v_soft = mix(0.75, 0.25, smoothstep(3.0, 12.0, d));
}

void fragment() {
	float r = length(UV - 0.5) * 2.0;
	ALBEDO = color.rgb * light;
	ALPHA = v_alpha * (1.0 - smoothstep(1.0 - v_soft, 1.0, r));
}
