// 0.49: gravel of the paths (path.gdshader = the surface, path_fade.gdshader = its soft edge). UV = place in the world in
// metres (modulo 256, the period of everything here), so the gravel runs on across cells and chunks and never swims when
// the floating origin moves. Sand with pebbles of all sizes, larger patches lighter and darker; far away only the patches.

float path_hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float path_noise(vec2 at, float freq) {
	float period = 256.0 * freq;
	vec2 p = at * freq, i = floor(p), f = p - i;
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(path_hash(mod(i, period)), path_hash(mod(i + vec2(1.0, 0.0), period)), f.x),
			mix(path_hash(mod(i + vec2(0.0, 1.0), period)), path_hash(mod(i + vec2(1.0, 1.0), period)), f.x), f.y);
}

// Pebbles: xy = slope, z = how much stone is here, w = a number of its own.
vec4 path_pebbles(vec2 at, float freq, float share) {
	float period = 256.0 * freq;
	vec2 p = at * freq, i = floor(p), f = p - i;
	vec4 best = vec4(0.0);
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			vec2 o = vec2(float(x), float(y));
			vec2 c = mod(i + o, period);
			float n = path_hash(c + 7.3);
			if (n > share) {
				continue;
			}
			vec2 centre = o + 0.2 + 0.6 * vec2(path_hash(c + 19.1), path_hash(c + 41.7)) - f;
			float a = n * 40.0;
			vec2 d = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * centre * vec2(1.0, 1.25);
			float r = 0.24 + 0.2 * path_hash(c + 3.9);
			float h = 1.0 - dot(d, d) / (r * r);
			if (h > best.z) {
				best = vec4(-centre / r, h, fract(n * 57.0));
			}
		}
	}
	best.z = smoothstep(0.0, 0.3, best.z);
	return best;
}

vec3 path_colour(vec2 at, out vec2 slope) {
	float px = max(length(dFdx(at)), length(dFdy(at)));
	float big = path_noise(at, 0.375) * 0.6 + path_noise(at + 31.0, 1.0) * 0.4;
	float fine = path_noise(at, 9.0);
	vec3 sand = mix(vec3(0.225, 0.172, 0.108), vec3(0.345, 0.275, 0.185), big);
	float near = 1.0 - smoothstep(0.012, 0.05, px);
	sand *= 1.0 + (fine - 0.5) * 0.28 * near;
	vec4 large = path_pebbles(at, 3.5, 0.45);
	vec4 small = path_pebbles(at + 11.0, 8.0, 0.6);
	float n1 = 1.0 - smoothstep(0.04, 0.13, px), n2 = 1.0 - smoothstep(0.02, 0.06, px);
	vec3 col = sand;
	vec3 s2 = mix(vec3(0.20, 0.175, 0.14), vec3(0.42, 0.375, 0.30), small.w);
	col = mix(col, s2, small.z * n2 * 0.85);
	slope = small.xy * small.z * 0.35 * n2;
	vec3 s1 = mix(vec3(0.21, 0.195, 0.175), vec3(0.45, 0.42, 0.36), large.w);
	col = mix(col, s1, large.z * n1);
	slope = mix(slope, large.xy * 0.5, large.z * n1);
	return col;
}
