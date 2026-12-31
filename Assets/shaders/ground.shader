// The original's ground: one texture for each cell, with up to two more faded in from its corners.
import sbox.surface.v1;

public struct GroundBlend
{
	public float4 First : TEXCOORD4;    // Texture coordinates of the first blend, how much of it shows, how much of the second
	public float4 Second : TEXCOORD5;   // Texture coordinates of the second blend
}

[Stream( Stream.VertexPaintBlend ), Stream( Stream.VertexPaintTint ), VertexLayout( VertexLayout.Common )]
public struct Ground : ISurface
{
	typealias Varyings = GroundBlend;

	[Srgb] Texture2D Color;
	[Srgb] Texture2D ColorB;
	[Srgb] Texture2D ColorC;

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 color = i.Sample( Color, i.Uv ).rgb;
		color = lerp( color, i.Sample( ColorB, i.Varyings.First.xy ).rgb, i.Varyings.First.z );
		o.Albedo = lerp( color, i.Sample( ColorC, i.Varyings.Second.xy ).rgb, i.Varyings.First.w );
		o.Roughness = 1;
		o.Metalness = 0;
	}
}
