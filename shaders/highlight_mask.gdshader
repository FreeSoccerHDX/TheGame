// Selection highlight, pass 1 of an outline (SelectionHighlight): marks the silhouette of the
// highlighted tree / rock / pile in the stencil buffer (value 1), so the outline passes that
// follow draw only outside of it. Drawn without depth test, so the whole silhouette is marked,
// also where it is hidden or where its crown is faded out (the outline never fills a crown).
// Stencil: "greater or equal 1" passes where the buffer is 0 or already 1, never on pixels of the visible player
// figure (64, CharacterModel / fx_xray.gdshader), which are left untouched. The tint is a pass of its own before this
// one (highlight_tint.gdshader).
shader_type spatial;
render_mode unshaded, blend_mix, depth_test_disabled, depth_draw_never, cull_back, shadows_disabled, fog_disabled;
stencil_mode read, write, compare_greater_or_equal, 1;

void fragment() {
	ALBEDO = vec3(0.0);
	ALPHA = 0.0;
}
