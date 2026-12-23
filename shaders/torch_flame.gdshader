// 0.49: flame of a torch (TorchFire49.cs) on one upright quad that turns to the camera: licking tongues in the colours of
// the campfire (yellow heart, orange, red tips) and a few sparks rising from it. COLOR is not used; every torch burns in
// its own time (from its place).
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

instance uniform float cold = 0.0; // 1 = the blue flame of the ice caves

varying float v_seed;

void vertex() {
	vec3 at = MODEL_MATRIX[3].xyz;
	v_seed = fract(dot(at.xz - floor(at.xz / 64.0) * 64.0, vec2(0.731, 1.317))) * 20.0;
	vec3 to_cam = CAMERA_POSITION_WORLD - at;
	vec3 side = normalize(vec3(to_cam.z, 0.0, -to_cam.x) + vec3(0.0001, 0.0, 0.0));
	// Seen from above the quad leans back a little, so it never shrinks to a line.
	vec3 up = normalize(vec3(0.0, 1.0, 0.0) - normalize(to_cam) * clamp(to_cam.y / max(length(to_cam), 0.001), 0.0, 0.8) * 0.8);
	mat4 m = mat4(vec4(side, 0.0), vec4(up, 0.0), vec4(cross(side, up), 0.0), vec4(at, 1.0));
	MODELVIEW_MATRIX = VIEW_MATRIX * m;
}

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float noise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

void fragment() {
	float t = TIME + v_seed;
	vec2 p = vec2((UV.x - 0.5) * 2.0, 1.0 - UV.y); // x -1..1, y 0..1 from the foot
	float h = p.y / 0.74;                            // the flame fills three quarters, sparks the rest
	float sway = (noise(vec2(h * 2.2 - t * 2.6, 3.7)) - 0.5) * 0.75 * h;
	float x = p.x + sway;
	float height = 0.86 + 0.16 * noise(vec2(t * 3.1, 9.0));
	float body = h / height;
	// Teardrop: narrow foot, belly at a third, a tip that breaks up into tongues.
	float width = 0.52 * pow(clamp(body + 0.16, 0.0, 1.0), 0.42) * pow(clamp(1.0 - body, 0.0, 1.0), 0.72);
	float tongues = (noise(vec2(x * 3.4 + 7.0, h * 2.6 - t * 3.4)) - 0.42) * 0.62 * smoothstep(0.12, 0.9, body);
	float d = (width + tongues * width * 2.2) - abs(x);
	float shape = smoothstep(0.0, 0.05, d);
	float heat = clamp(d / 0.34, 0.0, 1.0) * (1.15 - 0.62 * body);
	vec3 col = mix(vec3(0.95, 0.12, 0.015), vec3(1.6, 0.42, 0.045), smoothstep(0.04, 0.3, heat));
	col = mix(col, vec3(2.0, 1.05, 0.22), smoothstep(0.3, 0.55, heat));
	col = mix(col, vec3(2.4, 1.9, 0.85), smoothstep(0.58, 0.85, heat));
	float a = shape * mix(0.96, 0.7, body);
	// Sparks: four at a time, each rising on its own winding way and burning out.
	float spark = 0.0;
	for (int i = 0; i < 4; i++) {
		float k = float(i);
		float life = t * (0.42 + 0.09 * k) + k * 0.27;
		float run = floor(life), age = life - run;
		vec2 at = vec2((hash(vec2(run, k)) - 0.5) * 0.7 + sin(age * 7.0 + k * 2.0) * 0.14, 0.22 + age * 0.78);
		vec2 off = (p - at) * vec2(0.62, 1.0);
		spark = max(spark, (1.0 - smoothstep(0.008, 0.02, length(off))) * (1.0 - age) * step(hash(vec2(k, run)), 0.75));
	}
	vec3 fire = mix(col, vec3(2.4, 1.0, 0.25), spark);
	ALBEDO = mix(fire, vec3(fire.b * 1.1, fire.g * 0.95 + fire.r * 0.08, fire.r), cold);
	ALPHA = clamp(max(a, spark), 0.0, 1.0);
}
