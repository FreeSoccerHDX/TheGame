// Terrain: 8 ground materials from a Texture2DArray, blended by per-vertex weights.
// Weights: COLOR.rgba = layers 0-3, UV.xy = layers 4-5, UV2.xy = layers 6-7.
// Texture coordinates come from the world position. All periods divide 256, the
// floating-origin rebase step, so a rebase never shifts the pattern.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2DArray ground_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D macro_noise : filter_linear_mipmap, repeat_enable;
uniform float tex_period = 16.0;
uniform float macro_period = 128.0;
uniform float macro_strength = 0.24;
uniform float blend_sharpness = 2.0;
uniform float second_scale_mix = 0.42; // second sample at 4x period breaks up visible tiling
uniform float saturation = 0.86;
// Cellar cut-away (CellarView): fragments inside this rect (view-local x0, z0, x1, z1) are dropped.
uniform vec4 cut_rect = vec4(0.0);
uniform float cut_on = 0.0;

// Per-layer colour correction (rock slightly warmer so sky light does not turn it blue).
const vec3 LAYER_TINT[8] = vec3[8](
		vec3(1.0), vec3(1.0), vec3(1.0), vec3(1.0),
		vec3(1.08, 1.0, 0.88), vec3(1.0), vec3(1.0), vec3(1.0));

varying vec3 v_world;
varying vec4 v_w0;
varying vec4 v_w1;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_w0 = COLOR;
	v_w1 = vec4(UV, UV2);
}

void fragment() {
	if (cut_on > 0.5 && v_world.x > cut_rect.x && v_world.x < cut_rect.z && v_world.z > cut_rect.y && v_world.z < cut_rect.w) discard;
	float w[8] = float[8](v_w0.r, v_w0.g, v_w0.b, v_w0.a, v_w1.x, v_w1.y, v_w1.z, v_w1.w);
	vec2 uv = v_world.xz / tex_period;
	vec2 uv_large = v_world.xz / (tex_period * 4.0) + vec2(0.31, 0.67);
	vec3 col = vec3(0.0);
	float total = 0.0;
	for (int i = 0; i < 8; i++) {
		if (w[i] < 0.004) {
			continue;
		}
		vec3 s = mix(texture(ground_tex, vec3(uv, float(i))).rgb,
				texture(ground_tex, vec3(uv_large, float(i))).rgb, second_scale_mix) * LAYER_TINT[i];
		// Height-aware blend: brighter (raised) texels win at transitions.
		float h = dot(s, vec3(0.3333));
		float b = pow(w[i], blend_sharpness) * (0.35 + h);
		col += s * b;
		total += b;
	}
	col /= max(total, 0.0001);

	float m1 = texture(macro_noise, v_world.xz / macro_period).r;
	float m2 = texture(macro_noise, v_world.xz / (macro_period * 0.25) + vec2(0.37, 0.71)).r;
	col *= 1.0 + (m1 - 0.5) * macro_strength * 2.0 + (m2 - 0.5) * 0.08;
	float lum = dot(col, vec3(0.299, 0.587, 0.114));
	col = mix(vec3(lum), col, saturation);

	ALBEDO = col;
	ROUGHNESS = 0.93;
	SPECULAR = 0.25;
}
