// 0.49: material of baked building meshes with windows or lamps (StaticBatch.cs, NightGlass49.cs). Same look as the plain
// vertex-coloured material; the alpha of the vertex colour marks glass: 1 = no glass, 0.1..0.45 = a window (its own
// brightness), 0.6 = a lamp. Glass glows warmly when it gets dark.
shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform float night = 0.0;          // 0 day .. 1 lights on
instance uniform float lit = 1.0;   // 0 = nobody lives here: the windows stay dark (lamps do not care)

// UV = roughness and metallic, UV2.x = specular of the part this corner belongs to (StaticBatch.cs): one surface for all looks.
varying float v_window;
varying float v_lamp;
varying float v_tone;
varying vec3 v_world;

void vertex() {
	v_window = COLOR.a < 0.5 ? 1.0 : 0.0;
	v_lamp = COLOR.a > 0.55 && COLOR.a < 0.7 ? 1.0 : 0.0;
	v_tone = COLOR.a;
	v_world = MODEL_MATRIX[3].xyz;
	COLOR.rgb = mix(pow((COLOR.rgb + vec3(0.055)) * (1.0 / (1.0 + 0.055)), vec3(2.4)), COLOR.rgb * (1.0 / 12.92), lessThan(COLOR.rgb, vec3(0.04045)));
}

void fragment() {
	float glass = max(v_window, v_lamp);
	float on = night * mix(lit, 1.0, v_lamp);
	// Dark panes: cool and a little shiny, so an empty house looks asleep, not lit.
	vec3 pane = mix(COLOR.rgb, vec3(0.035, 0.05, 0.085), v_window * night * (1.0 - lit));
	ALBEDO = mix(pane, pane * 0.45, glass * on);
	ROUGHNESS = mix(UV.x, 0.35, glass);
	METALLIC = UV.y;
	SPECULAR = UV2.x;
	if (glass > 0.5) {
		float phase = v_tone * 97.0 + v_world.x * 0.7 + v_world.z * 1.3;
		float flicker = 0.95 + 0.035 * sin(TIME * 2.3 + phase) + 0.025 * sin(TIME * 5.9 + phase * 1.7);
		float strength = mix(0.55 + 1.7 * v_tone, 2.1, v_lamp);
		EMISSION = vec3(1.0, 0.50, 0.15) * strength * flicker * on;
	}
}
