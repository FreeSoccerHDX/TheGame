// Sea and lakes at height 0. Colour and opacity follow the water thickness read
// from the depth buffer; a soft foam band marks shorelines. UV periods divide 256
// (floating-origin rebase step).
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform vec3 shallow_color : source_color = vec3(0.14, 0.58, 0.64);
uniform vec3 deep_color : source_color = vec3(0.03, 0.22, 0.42);
// Stylised: weaker, blurrier sky reflection so the water keeps its colour from above.
uniform float reflection = 0.18;
uniform float roughness = 0.22;
uniform float depth_fade = 6.0;    // metres until the deep colour dominates
uniform float opacity_fade = 1.0;  // metres until the ground is no longer visible through the water
uniform float foam_depth = 0.25;
uniform float normal_strength = 0.55;
// Scales the self-glow with daylight (day/night cycle, set by DayNightCycle; 1 = day).
uniform float light_level = 1.0;

// 0.49: figures in the water (WaterRings49.cs): xy = place (render coordinates), z = radius in metres, w = how fast it
// moves (0..1). The shore foam knows only the depth and painted white bellies onto swimmers; around them it is replaced by
// a narrow ring of ripples.
uniform vec4 swimmers[8];
uniform int swimmer_count = 0;

varying vec3 v_world;
varying float v_opaque;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float depth = texture(depth_tex, SCREEN_UV).r;
	vec4 behind = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	behind.xyz /= behind.w;
	// Vertical water depth (ground below the surface), independent of the viewing angle.
	vec3 ground = (INV_VIEW_MATRIX * vec4(behind.xyz, 1.0)).xyz;
	float thickness = max(v_world.y - ground.y, 0.0);
	float t = 1.0 - exp(-thickness / depth_fade);

	vec2 uv1 = v_world.xz / 32.0 + TIME * vec2(0.010, 0.006);
	vec2 uv2 = v_world.xz / 64.0 + TIME * vec2(-0.007, 0.009);
	vec3 n = mix(texture(normal_tex, uv1).rgb, texture(normal_tex, uv2).rgb, 0.5);

	float foam = 1.0 - smoothstep(0.0, foam_depth, thickness);
	foam *= 0.55 + 0.45 * sin(TIME * 1.3 + (v_world.x + v_world.z) * 0.19635);
	float ring = 0.0;
	for (int i = 0; i < swimmer_count; i++) {
		vec4 s = swimmers[i];
		vec2 off = v_world.xz - s.xy;
		float d = length(off);
		if (d > s.z + 2.2) {
			continue;
		}
		foam *= smoothstep(s.z + 0.45, s.z + 0.9, d);
		float a = atan(off.y, off.x);
		float r = s.z + 0.05 * sin(a * 3.0 + TIME * 1.7) + 0.03 * sin(a * 5.0 - TIME * 2.3);
		float gap = 0.72 + 0.28 * sin(a * 4.0 + TIME * 0.9 + d * 3.0);
		// The water line at the body, and two waves that run outwards and fade.
		ring += (1.0 - smoothstep(0.02, 0.075, abs(d - r))) * 0.75 * gap;
		for (int k = 0; k < 2; k++) {
			float age = fract(TIME * mix(0.38, 0.75, s.w) + float(k) * 0.5);
			float w = r + age * 1.5;
			ring += (1.0 - smoothstep(0.012, 0.05 + 0.05 * age, abs(d - w))) * (1.0 - age) * (1.0 - age) * mix(0.35, 0.6, s.w) * gap;
		}
	}
	foam = clamp(foam + clamp(ring, 0.0, 1.0), 0.0, 1.0);

	vec3 col = mix(shallow_color, deep_color, t);
	ALBEDO = mix(col, vec3(0.92, 0.96, 0.97), clamp(foam, 0.0, 1.0) * 0.6);
	float opaque = 1.0 - exp(-thickness / opacity_fade);
	v_opaque = opaque;
	ALPHA = clamp(mix(0.55, 1.0, opaque) + foam * 0.2, 0.0, 1.0);
	NORMAL_MAP = n;
	NORMAL_MAP_DEPTH = normal_strength;
	EMISSION = col * 0.18 * light_level * (1.0 - foam);
	ROUGHNESS = roughness;
	SPECULAR = reflection;
}

// The built-in light (Burley, GGX), but where the ground shows through, the shadow lies on the ground and not on the water
// too: figures at the shore had two.
void light() {
	float shade = LIGHT_IS_DIRECTIONAL ? mix(1.0, ATTENUATION, v_opaque * v_opaque) : ATTENUATION;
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
	float f0 = 0.16 * reflection * reflection;
	float fresnel = f0 + (clamp(50.0 * f0, 0.0, 1.0) - f0) * pow(1.0 - ldoth, 5.0);
	SPECULAR_LIGHT += LIGHT_COLOR * shade * SPECULAR_AMOUNT * dist * vis * fresnel * ndotl;
}
