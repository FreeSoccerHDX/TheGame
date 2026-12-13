// 0.40: the warning area of a boss attack on the ground. UV.x = 0 at the boss .. 1 at the rim, UV.y = 0..1 across the
// sector. The bright border is the exact hit area from the first moment; the fill runs outwards and reaches the rim at
// the impact. Circles (slam) carry rings, sectors (club sweep) carry rays, so they differ without their colour too.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

uniform vec4 tint : source_color = vec4(1.0, 0.3, 0.1, 1.0);
uniform float progress = 0.0;   // 0..1
uniform float radius = 3.6;     // m
uniform float arc = 6.2831853;  // rad
uniform float flash = 0.0;      // 1 at the impact, then fading

void fragment() {
	bool sector = arc < 6.28;
	float edge = (1.0 - UV.x) * radius;
	if (sector) edge = min(edge, min(UV.y, 1.0 - UV.y) * arc * UV.x * radius);
	float border = 1.0 - smoothstep(0.07, 0.13, edge);
	float filled = step(UV.x, progress);
	float front = filled * smoothstep(progress - 0.35 / radius, progress, UV.x);
	float pattern = sector ? smoothstep(0.75, 0.95, abs(fract(UV.y * 7.0) * 2.0 - 1.0))
		: smoothstep(0.75, 0.95, abs(fract(UV.x * radius / 0.9) * 2.0 - 1.0));
	float a = 0.12 + 0.1 * pattern + filled * (0.22 + 0.12 * pattern) + front * 0.3;
	a = max(a, border * 0.95);
	if (flash > 0.0) a = max(a, 0.85) * flash;
	ALBEDO = mix(tint.rgb, vec3(1.0, 0.95, 0.85), max(flash * 0.7, front * 0.35));
	ALPHA = clamp(a, 0.0, 1.0) * tint.a;
}
