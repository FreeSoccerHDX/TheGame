// 0.40: standing water in caves. The old StandardMaterial mirrored the sky (Environment reflections) and the sun,
// also deep under the rock. Here only real lamps count: torches, the lantern, crystals and the shaft of daylight at
// the exit (omni lights) glint on it; no sky ambient, no sky reflection and no directional light (sun, moon).
// The sea and the lakes use water.gdshader and are not touched by this.
// 0.49: a flat sheet (-1..1) on which the puddle has an outline of its own: water with a soft edge in a dark, wet rim that
// dries out into the floor; bluish, with small ripples and drops that fall now and then, so it reads as water, not as a hole.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, ambient_light_disabled, fog_disabled;

uniform vec3 shallow : source_color = vec3(0.17, 0.27, 0.31);
uniform vec3 deep : source_color = vec3(0.055, 0.125, 0.165);
// Rock mirrored at a flat angle: a constant, no real reflection (the sky must never show here).
uniform vec3 mirror : source_color = vec3(0.40, 0.42, 0.43);
uniform float gloss = 420.0;
uniform float glint = 1.1;

varying vec2 v_at;
varying vec2 v_scale;
varying float v_seed;
varying float v_water;

void vertex() {
	v_at = VERTEX.xz;
	v_scale = vec2(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[2].xyz));
	v_seed = fract(v_scale.x * 37.13) * 40.0;
	// A little towards the camera: the uneven floor would cut the flat sheet along a straight line.
	vec3 view = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	POSITION = PROJECTION_MATRIX * vec4(view * 0.965, 1.0);
}

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float noise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

// Slope of the ripples (metres): a slow swell and the rings of falling drops.
vec2 ripples(vec2 m) {
	float t = TIME;
	vec2 s = vec2(cos(m.x * 9.0 + m.y * 4.0 + t * 1.1), cos(m.y * 10.0 - m.x * 5.0 - t * 0.9)) * 0.010;
	for (int i = 0; i < 2; i++) {
		float k = float(i);
		float life = t * 0.21 + k * 0.5 + v_seed;
		float run = floor(life), age = (life - run) * 4.8;
		vec2 drop = (vec2(hash(vec2(run, k + v_seed)), hash(vec2(run + 5.0, k))) - 0.5) * v_scale * 0.8;
		vec2 off = m - drop;
		float d = max(length(off), 0.001), r = age * 0.34;
		float ring = exp(-pow((d - r) / 0.045, 2.0)) * exp(-age * 1.5);
		s += off / d * sin((d - r) * 90.0) * ring * 0.16;
	}
	return s;
}

void fragment() {
	vec2 m = v_at * v_scale;
	// Outline: a radius that wanders with the direction, plus finer bays.
	vec2 dir = v_at / max(length(v_at), 0.001);
	float outer = smoothstep(0.15, 0.55, length(v_at)); // no rays in the middle, where every direction meets
	float edge = 0.70 + outer * (0.30 * (noise(dir * 1.3 + v_seed) - 0.5) + 0.12 * (noise(dir * 3.7 + v_seed * 1.7) - 0.5)) + 0.07 * (noise(m * 9.0 + v_seed) - 0.5);
	float d = (edge - length(v_at)) * min(v_scale.x, v_scale.y); // metres inside the water line
	float water = smoothstep(-0.012, 0.03, d);
	float wet = smoothstep(-0.17, 0.0, d + 0.05 * (noise(m * 14.0) - 0.5));
	vec2 slope = ripples(m) * water;
	NORMAL = normalize((VIEW_MATRIX * vec4(normalize(vec3(-slope.x, 1.0, -slope.y)), 0.0)).xyz);
	float flat_look = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	float depth = smoothstep(0.0, 0.32, d);
	vec3 body = mix(shallow, deep, depth);
	// The glimmer of the surface: wherever a ripple leans, it catches a little light.
	float shimmer = clamp(dot(slope, vec2(0.7, 0.7)) * 9.0, -0.35, 0.8);
	float rim = smoothstep(0.045, 0.015, abs(d - 0.022)); // the thin bright line where the water ends
	vec3 look = body + mirror * (flat_look * 0.55 + rim * 0.10) + mirror * max(shimmer, 0.0) * 0.35;
	v_water = water;
	ALBEDO = mix(vec3(0.018, 0.013, 0.010), body, water);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	EMISSION = look * 0.42 * water;
	ALPHA = max(wet * 0.55, water * mix(0.72, 0.92, depth));
}

void light() {
	if (!LIGHT_IS_DIRECTIONAL) {
		float ndotl = max(dot(NORMAL, LIGHT), 0.0);
		DIFFUSE_LIGHT += ndotl * ATTENUATION * LIGHT_COLOR / PI;
		vec3 h = normalize(LIGHT + VIEW);
		// Flat water shows a lamp better the flatter one looks at it.
		float fresnel = 0.25 + 0.75 * pow(1.0 - max(dot(h, VIEW), 0.0), 3.0);
		SPECULAR_LIGHT += pow(max(dot(NORMAL, h), 0.0), gloss) * fresnel * glint * v_water * ATTENUATION * LIGHT_COLOR * step(0.0, ndotl);
	}
}
