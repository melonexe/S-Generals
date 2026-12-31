using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using Mat4 = System.Numerics.Matrix4x4;
using Vec3 = System.Numerics.Vector3;

namespace GeneralsMount;

/// <summary>Builds a model from a .w3d in its rest pose, at the original's scale: one game unit is one s&amp;box unit.</summary>
// shortcut: no bones or animation, add them when units need to move
sealed class ArchiveModel( string path ) : ResourceLoader<GeneralsZeroHourMount>
{
	readonly Dictionary<(string, W3dFile.Shader, bool), Material> materials = new();

	protected override object Load()
	{
		var file = new W3dFile( Host.Archives.Read( path ) );
		var pivots = file.Pivots;

		var skeleton = $"art/w3d/{file.HierarchyName?.ToLowerInvariant()}.w3d";
		if ( pivots.Count == 0 && Host.Archives.Contains( skeleton ) )
			pivots = new W3dFile( Host.Archives.Read( skeleton ) ).Pivots;

		Mat4 Bone( int index ) => (uint)index < pivots.Count ? pivots[index].World : Mat4.Identity;

		var builder = Model.Builder.WithName( Path );
		foreach ( var mesh in file.Meshes )
		{
			if ( mesh.IsHidden || mesh.Indices.Length == 0 ) continue;

			var part = file.Objects.FirstOrDefault( x => x.Name.Equals( mesh.Name, StringComparison.OrdinalIgnoreCase ) );

			// The object list leaves out meshes that belong to lower detail levels
			if ( part.Name is null && file.Objects.Count > 0 ) continue;

			AddMesh( builder, mesh, i => Bone( mesh.IsSkin && i < mesh.Bones?.Length ? mesh.Bones[i] : part.Bone ) );
		}
		return builder.Create();
	}

	void AddMesh( ModelBuilder builder, W3dFile.Mesh source, Func<int, Mat4> bone )
	{
		var vertices = new SimpleVertex[source.Vertices.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var transform = bone( i );
			Vector3 normal = i < source.Normals.Length ? Vec3.TransformNormal( source.Normals[i], transform ) : Vec3.UnitZ;
			var uv = i < source.TexCoords.Length ? source.TexCoords[i] : default;
			var tangent = Vector3.Cross( normal, MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal;

			vertices[i] = new( Vec3.Transform( source.Vertices[i], transform ), normal, tangent, new Vector2( uv.X, uv.Y ) );
		}

		var triangles = Enumerable.Range( 0, source.Indices.Length / 3 );
		foreach ( var group in triangles.GroupBy( t => (Texture: Pick( source.TextureIds, t ), Shader: Pick( source.ShaderIds, t )) ) )
		{
			var texture = group.Key.Texture < source.Textures.Count ? source.Textures[(int)group.Key.Texture] : null;
			var shader = group.Key.Shader < source.Shaders.Count ? source.Shaders[(int)group.Key.Shader] : default;
			var indices = group.SelectMany( t => source.Indices.Skip( t * 3 ).Take( 3 ) ).ToArray();

			var mesh = new Mesh( GetMaterial( texture, shader, source.IsTwoSided ) );
			mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
			mesh.CreateIndexBuffer( indices.Length, indices );
			mesh.Bounds = BBox.FromPoints( vertices.Select( x => x.position ) );
			builder.AddMesh( mesh );
		}
	}

	/// <summary>Ids are stored once for the whole mesh or once per triangle. Unset ones are uint.MaxValue.</summary>
	static uint Pick( uint[] ids, int triangle ) => ids.Length switch { 0 => uint.MaxValue, 1 => ids[0], _ => ids[triangle] };

	Material GetMaterial( string texture, W3dFile.Shader shader, bool twoSided )
	{
		if ( materials.TryGetValue( (texture, shader, twoSided), out var material ) ) return material;

		material = Material.Create( $"{Path}_{materials.Count}", "shaders/complex.shader" );
		material.Set( "g_tColor", Host.FindTexture( texture ) ?? Texture.White );

		// The original has none of these. Anything left unset shows as a checked error texture
		material.Set( "g_tNormal", Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish() );
		material.Set( "g_tRoughness", Texture.White );
		material.Set( "g_tMetalness", Texture.Black );
		material.Set( "g_tAmbientOcclusion", Texture.White );

		if ( shader.AlphaTest ) material.SetFeature( "F_ALPHA_TEST", 1 );
		if ( shader.Translucent ) material.SetFeature( "F_TRANSLUCENT", 1 );
		if ( shader.Additive ) material.SetFeature( "F_ADDITIVE_BLEND", 1 );
		if ( twoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
		return materials[(texture, shader, twoSided)] = material;
	}
}