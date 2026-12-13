// 0.40: standing water in caves. The old StandardMaterial mirrored the sky (Environment reflections) and the sun,
// also deep under the rock. Here only real lamps count: torches, the lantern, crystals and the shaft of daylight at
// the exit (omni lights) glint on it; no sky ambient, no sky reflection and no directional light (sun, moon).
// The sea and the lakes use water.gdshader and are not touched by this.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, ambient_light_disabled, fog_disabled;

uniform vec4 water_color : source_color = vec4(0.07, 0.065, 0.06, 0.8);
// Faint own brightness, so a puddle far from every torch is dark water and no black hole.
uniform vec3 depth_color : source_color = vec3(0.05, 0.055, 0.06);
uniform float gloss = 1600.0;
uniform float glint = 0.9;

void fragment() {
	ALBEDO = water_color.rgb;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	EMISSION = depth_color * 0.6;
	ALPHA = water_color.a;
}

void light() {
	if (!LIGHT_IS_DIRECTIONAL) {
		float ndotl = max(dot(NORMAL, LIGHT), 0.0);
		DIFFUSE_LIGHT += ndotl * ATTENUATION * LIGHT_COLOR / PI;
		vec3 h = normalize(LIGHT + VIEW);
		// Flat water shows a lamp better the flatter one looks at it.
		float fresnel = 0.25 + 0.75 * pow(1.0 - max(dot(h, VIEW), 0.0), 3.0);
		SPECULAR_LIGHT += pow(max(dot(NORMAL, h), 0.0), gloss) * fresnel * glint * ATTENUATION * LIGHT_COLOR * step(0.0, ndotl);
	}
}
