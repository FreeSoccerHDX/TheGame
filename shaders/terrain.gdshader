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
// Seasons (SeasonLook): rgb = tint of grass and forest floor, a = snow cover 0..1 on flat ground. Savanna grass (2),
// sand (3) and jungle floor (7) keep their look all year. Registered at runtime before this shader loads.
global uniform vec4 season_ground;
// Frozen water of the snow land lies at this height (BiomeRules.IceLevel).
uniform float ice_level = 0.08;

// Per-layer colour correction: savanna grass golden, rock slightly warmer so sky light does not turn it blue, snow not
// blinding.
const vec3 LAYER_TINT[8] = vec3[8](
		vec3(1.0), vec3(1.0), vec3(1.13, 0.97, 0.62), vec3(1.07, 0.98, 0.82),
		vec3(1.08, 1.0, 0.88), vec3(0.80, 0.84, 0.89), vec3(1.0), vec3(1.0));

varying vec3 v_world;
varying vec4 v_w0;
varying vec4 v_w1;
varying float v_specular;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_w0 = COLOR;
	v_w1 = vec4(UV, UV2);
}

// 0.49: the pattern repeated every 16 m, seen as rows on wide meadows. Now the ground is cut into patches (borders from a
// slow noise), each with the pattern moved, and turned by a quarter where the material has no direction; two neighbours
// blend into each other. Derivatives are taken before, so no seams show in the mipmaps.
vec3 ground_pattern(vec2 uv, int layer, vec2 dx, vec2 dy, float patch_at) {
	float i = floor(patch_at), f = patch_at - i;
	vec3 c[2] = vec3[2](vec3(0.0), vec3(0.0));
	for (int k = 0; k < 2; k++) {
		if (k == 0 ? f > 0.72 : f < 0.28) {
			continue;
		}
		float n = i + float(k);
		vec2 move = fract(sin(vec2(n * 12.9898 + 1.7, n * 78.233 + 4.1)) * 43758.5453);
		mat2 turn = mat2(1.0);
		if (layer != 3) { // the ripples of the sand keep their direction
			float q = mod(n, 4.0);
			turn = q < 0.5 ? mat2(1.0) : q < 1.5 ? mat2(vec2(0.0, 1.0), vec2(-1.0, 0.0)) : q < 2.5 ? mat2(-1.0) : mat2(vec2(0.0, -1.0), vec2(1.0, 0.0));
		}
		c[k] = textureGrad(ground_tex, vec3(turn * uv + move, float(layer)), turn * dx, turn * dy).rgb;
	}
	// The lighter blades of either side reach over the border: no blurred band that would show as a vein from afar.
	float lift = dot(c[1] - c[0], vec3(0.9));
	return mix(c[0], c[1], smoothstep(0.38, 0.62, f + (f > 0.28 && f < 0.72 ? lift * 0.25 : 0.0)));
}

void fragment() {
	vec2 uv_dx = dFdx(v_world.xz / tex_period), uv_dy = dFdy(v_world.xz / tex_period);
	float patch_at = textureLod(macro_noise, v_world.xz / 256.0 + vec2(0.13, 0.47), 2.0).r * 9.0;
	float w[8] = float[8](v_w0.r, v_w0.g, v_w0.b, v_w0.a, v_w1.x, v_w1.y, v_w1.z, v_w1.w);
	vec2 uv = v_world.xz / tex_period;
	vec2 uv_large = v_world.xz / (tex_period * 4.0) + vec2(0.31, 0.67);
	vec3 col = vec3(0.0);
	float total = 0.0;
	float veg = 0.0;
	for (int i = 0; i < 8; i++) {
		if (w[i] < 0.004) {
			continue;
		}
		vec3 s = mix(ground_pattern(uv, i, uv_dx, uv_dy, patch_at),
				texture(ground_tex, vec3(uv_large, float(i))).rgb, second_scale_mix) * LAYER_TINT[i];
		// Height-aware blend: brighter (raised) texels win at transitions.
		float h = dot(s, vec3(0.3333));
		float b = pow(w[i], blend_sharpness) * (0.35 + h);
		col += s * b;
		total += b;
		if (i == 0 || i == 1) {
			veg += b;
		}
	}
	col /= max(total, 0.0001);
	// Seasons: vegetation colour, then snow on flat ground (broken up by the macro noise).
	col = mix(col, col * season_ground.rgb, veg / max(total, 0.0001));
	float cool = w[0] + w[1] + w[5], hot = w[2] + w[3] + w[7];
	float winter = season_ground.a * (cool + hot > 0.001 ? cool / (cool + hot) : 1.0);
	if (winter > 0.001) {
		vec3 wn = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
		vec3 snow = mix(texture(ground_tex, vec3(uv, 5.0)).rgb, texture(ground_tex, vec3(uv_large, 5.0)).rgb, second_scale_mix);
		float n = texture(macro_noise, v_world.xz / (macro_period * 0.5)).r;
		float flat_ground = smoothstep(0.6, 0.85, wn.y);
		float cover = flat_ground * smoothstep(n * 0.6, n * 0.6 + 0.3, winter); // thin snow first in patches
		col = mix(col, snow * LAYER_TINT[5], cover);
	}

	float m1 = texture(macro_noise, v_world.xz / macro_period).r;
	float m2 = texture(macro_noise, v_world.xz / (macro_period * 0.25) + vec2(0.37, 0.71)).r;
	col *= 1.0 + (m1 - 0.5) * macro_strength * 2.0 + (m2 - 0.5) * 0.08;
	float lum = dot(col, vec3(0.299, 0.587, 0.114));
	col = mix(vec3(lum), col, saturation);

	// Ice: clear blue plates with pale cracks, half covered by snow drifts.
	// 0.49: along the shore the ice creeps up the snow in bays (its border was a ruler line where the coast runs straight).
	float ice = 0.0;
	if (w[5] > 0.3) {
		float creep = smoothstep(0.38, 0.72, texture(macro_noise, v_world.xz / 64.0 + vec2(0.31, 0.77)).r * 0.65 + texture(macro_noise, v_world.xz / 16.0).r * 0.35);
		float ice_top = mix(0.02, 0.85, creep);
		ice = smoothstep(0.3, 0.6, w[5]) * (1.0 - smoothstep(ice_top, ice_top + 0.04 + 0.25 * creep, v_world.y - ice_level)) * (1.0 - smoothstep(0.02, 0.06, ice_level - v_world.y));
	}
	if (ice > 0.001) {
		float c1 = texture(macro_noise, v_world.xz / 32.0).r;
		float c2 = texture(macro_noise, v_world.xz / 16.0 + vec2(0.19, 0.53)).r;
		float crack = max(1.0 - smoothstep(0.0, 0.018, abs(c1 - 0.5)), 0.7 * (1.0 - smoothstep(0.0, 0.014, abs(c2 - 0.42))));
		vec3 plate = mix(vec3(0.30, 0.52, 0.68), vec3(0.50, 0.72, 0.84), m2);
		float drift = smoothstep(0.52, 0.72, m1 * 0.6 + c2 * 0.4);
		vec3 frozen = mix(mix(plate, vec3(0.80, 0.91, 0.97), crack * 0.75), col, drift * 0.85);
		col = mix(col, frozen, ice);
		ice *= 1.0 - drift;
	}

	ALBEDO = col;
	ROUGHNESS = mix(0.93, 0.22, ice);
	SPECULAR = mix(0.25, 0.6, ice);
	v_specular = SPECULAR;
}

// 0.49: the built-in light (Burley, GGX), but under water the sun's shadows fade out with the depth: there they lie on the
// surface (water.gdshader). A swimmer had a second one on the ground, metres away.
void light() {
	float shade = LIGHT_IS_DIRECTIONAL ? mix(ATTENUATION, 1.0, 1.0 - smoothstep(-1.1, -0.25, v_world.y)) : ATTENUATION;
	float ndotl = max(dot(NORMAL, LIGHT), 0.0), ndotv = max(dot(NORMAL, VIEW), 1e-4);
	vec3 h = normalize(LIGHT + VIEW);
	float ndoth = clamp(dot(NORMAL, h), 0.0, 1.0), ldoth = clamp(dot(LIGHT, h), 0.0, 1.0);
	float f90 = 2.0 * ldoth * ldoth * ROUGHNESS - 0.5;
	float burley = (1.0 + f90 * pow(1.0 - ndotv, 5.0)) * (1.0 + f90 * pow(1.0 - ndotl, 5.0)) / PI;
	DIFFUSE_LIGHT += LIGHT_COLOR * shade * burley * ndotl;
	float a = ROUGHNESS * ROUGHNESS, a2 = a * a;
	float k = ndoth * ndoth * (a2 - 1.0) + 1.0;
	float dist = a2 / (PI * k * k);
	float vis = 0.5 / max(mix(2.0 * ndotl * ndotv, ndotl + ndotv, a), 1e-4);
	float f0 = 0.16 * v_specular * v_specular;
	float fresnel = f0 + (clamp(50.0 * f0, 0.0, 1.0) - f0) * pow(1.0 - ldoth, 5.0);
	SPECULAR_LIGHT += LIGHT_COLOR * shade * SPECULAR_AMOUNT * dist * vis * fresnel * ndotl;
}
