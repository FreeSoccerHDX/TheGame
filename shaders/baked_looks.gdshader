// Material of baked building meshes whose parts shine differently (StaticBatch.cs): the look of the plain vertex-coloured
// material, with UV = roughness and metallic and UV2.x = specular of each part. One surface instead of one per look saves a
// draw call in the picture and in every shadow map.
shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

void vertex() {
	COLOR.rgb = mix(pow((COLOR.rgb + vec3(0.055)) * (1.0 / (1.0 + 0.055)), vec3(2.4)), COLOR.rgb * (1.0 / 12.92), lessThan(COLOR.rgb, vec3(0.04045)));
}

void fragment() {
	ALBEDO = COLOR.rgb;
	ROUGHNESS = UV.x;
	METALLIC = UV.y;
	SPECULAR = UV2.x;
}
