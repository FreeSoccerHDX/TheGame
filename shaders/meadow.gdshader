// 0.49: grass tufts, flowers and pebbles near the camera (MeadowView49.cs). COLOR.r = height within the plant 0..1,
// COLOR.g = 1 on a blossom, COLOR.b = 1 on stones. INSTANCE_CUSTOM.rgb = ground colour there (linear), .a = colour of the
// blossom (0..5) plus 0.5 when the plant follows the seasons. Lit like the ground (normal up), so a tuft belongs to the
// meadow; it sways, bends away from the hero, sinks into snow and shrinks away at the end of the range.
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

global uniform vec4 season_ground;
uniform vec3 focus = vec3(0.0);     // render coordinates of what the camera looks at
uniform vec3 hero = vec3(0.0, -1000.0, 0.0);
uniform float range = 56.0;

const vec3 BLOSSOM[6] = vec3[6](
		vec3(0.90, 0.88, 0.80), vec3(0.92, 0.62, 0.05), vec3(0.62, 0.05, 0.05),
		vec3(0.20, 0.17, 0.62), vec3(0.72, 0.25, 0.48), vec3(0.48, 0.17, 0.60));

varying vec3 v_col;

void vertex() {
	vec3 at = MODEL_MATRIX[3].xyz; // all factors on it are whole periods of 256 m, the step of the floating origin
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float h = COLOR.r, stone = COLOR.b;
	float gone = smoothstep(range * 0.72, range, distance(at.xz, focus.xz) + 6.0 * fract(at.x * 3.75 + at.z * 5.25));
	int flower = clamp(int(floor(INSTANCE_CUSTOM.a + 0.01)), 0, 5);
	float alive = step(0.3, fract(INSTANCE_CUSTOM.a + 0.01));
	float snow = season_ground.a * alive;
	float size = (1.0 - gone) * (1.0 - snow * mix(0.70, 1.0, max(COLOR.g, step(0.45, fract(at.x * 2.625 + at.z * 4.375)))));
	world = mix(at, world, size);
	if (stone < 0.5) {
		float wave = sin(TIME * 1.6 + at.x * 0.34361 + at.z * 0.22089) + 0.5 * sin(TIME * 3.7 + at.x * 1.30081 - at.z * 0.90811);
		world.xz += vec2(0.045, 0.02) * wave * h * h * size;
		vec2 off = at.xz - hero.xz;
		float d = length(off);
		float push = (1.0 - smoothstep(0.15, 0.75, d)) * (1.0 - smoothstep(0.6, 1.4, abs(at.y - hero.y)));
		world.xz += off / max(d, 0.05) * push * 0.28 * h;
		world.y -= push * 0.16 * h;
	}
	VERTEX = (inverse(MODEL_MATRIX) * vec4(world, 1.0)).xyz;
	vec3 up = normalize(mix(vec3(0.0, 1.0, 0.0), (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz, stone * 0.9));
	NORMAL = normalize((inverse(MODEL_MATRIX) * vec4(up, 0.0)).xyz);
	vec3 ground = INSTANCE_CUSTOM.rgb;
	float tone = 0.88 + 0.3 * fract(at.x * 1.75 + at.z * 2.875);
	vec3 plant = ground * mix(vec3(1.0), season_ground.rgb, alive);
	// The foot has the colour of the ground, the tips are lighter and a little yellower.
	plant *= mix(vec3(0.62, 0.68, 0.62), vec3(1.85, 1.62, 1.15) * tone, h);
	plant = mix(plant, vec3(0.72, 0.78, 0.86), snow * smoothstep(0.2, 0.9, h) * 0.8);
	vec3 petal = BLOSSOM[flower] * (h > 0.97 ? 0.75 : 1.0);
	vec3 rock = mix(vec3(0.21, 0.205, 0.195), ground, 0.25) * (0.75 + 0.6 * tone * h);
	rock = mix(rock, vec3(0.78, 0.84, 0.92), season_ground.a * alive * h);
	v_col = mix(mix(plant, petal, COLOR.g), rock, stone);
}

void fragment() {
	ALBEDO = v_col;
	ROUGHNESS = 0.95;
	SPECULAR = 0.2;
	NORMAL = FRONT_FACING ? NORMAL : -NORMAL; // both sides of a blade look up
}
