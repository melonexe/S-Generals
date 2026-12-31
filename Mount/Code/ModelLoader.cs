using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using Mat4 = System.Numerics.Matrix4x4;
using Vec3 = System.Numerics.Vector3;

namespace GeneralsMount;

/// <summary>Builds a model with its bones and animations from a .w3d, at the original's scale: one game unit is one s&amp;box unit.</summary>
sealed class ArchiveModel( string path ) : ResourceLoader<GeneralsZeroHourMount>
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	readonly Dictionary<(string, W3dFile.Shader, bool, string), Material> materials = new();

	protected override object Load()
	{
		var file = new W3dFile( Host.Archives.Read( path ) );
		var pivots = file.Pivots;

		var skeleton = $"art/w3d/{file.HierarchyName?.ToLowerInvariant()}.w3d";
		if ( pivots.Count == 0 && Host.Archives.Contains( skeleton ) )
			pivots = new W3dFile( Host.Archives.Read( skeleton ) ).Pivots;

		var builder = Model.Builder.WithName( Path );
		AddBones( builder, file, pivots );
		foreach ( var mesh in file.Meshes )
		{
			if ( mesh.IsHidden || mesh.Indices.Length == 0 ) continue;

			var part = file.Objects.FirstOrDefault( x => x.Name.Equals( mesh.Name, StringComparison.OrdinalIgnoreCase ) );

			// The object list leaves out meshes that belong to lower detail levels
			if ( part.Name is null && file.Objects.Count > 0 ) continue;

			AddMesh( builder, mesh, pivots, i => mesh.IsSkin && i < mesh.Bones?.Length ? mesh.Bones[i] : part.Bone );
		}
		return builder.Create();
	}

	void AddBones( ModelBuilder builder, W3dFile file, List<W3dFile.Pivot> pivots )
	{
		// shortcut: a vertex names its bone in one byte, so the one model with more stays in its rest pose
		if ( pivots.Count is 0 or > 255 ) return;

		// s&box skins a bone under another bone from the wrong place, so every bone is placed from the model's origin
		Transform[] Pose( Mat4[] local )
		{
			var world = new Mat4[local.Length];
			for ( int i = 0; i < local.Length; i++ ) world[i] = pivots[i].Parent < 0 ? local[i] : local[i] * world[pivots[i].Parent];
			return world.Select( x => new Transform( x.Translation, System.Numerics.Quaternion.CreateFromRotationMatrix( x ) ) ).ToArray();
		}

		var rest = Pose( pivots.Select( x => x.Local ).ToArray() );
		for ( int i = 0; i < pivots.Count; i++ ) builder.AddBone( pivots[i].Name, rest[i].Position, rest[i].Rotation );
		builder.WithData( new BoneData
		{
			Parents = string.Join( ' ', pivots.Select( x => x.Parent ) ),
			Meshes = string.Join( '|', file.Objects.Select( x => $"{x.Name[(x.Name.IndexOf( '.' ) + 1)..]}={x.Bone}" ) )
		} );

		builder.AddAnimation( "rest", 30 ).AddFrame( rest.AsSpan() );
		var shared = Host.Animations.GetValueOrDefault( file.HierarchyName ?? "" ) ?? [];
		foreach ( var animation in file.Animations.Concat( shared.SelectMany( ReadAnimations ) ) )
		{
			var frames = builder.AddAnimation( animation.Name.ToLowerInvariant(), animation.FrameRate );
			for ( int i = 0; i < animation.FrameCount; i++ ) frames.AddFrame( Pose( animation.Pose( i, pivots ) ).AsSpan() );
		}
	}

	/// <summary>A few of the game's own animation files are damaged, and a model can do without them.</summary>
	List<W3dAnimation> ReadAnimations( string file )
	{
		try
		{
			return new W3dFile( Host.Archives.Read( file ) ).Animations;
		}
		catch ( System.IO.InvalidDataException e )
		{
			Log.Warning( $"Skipped {file}: {e.Message}" );
			return [];
		}
	}

	void AddMesh( ModelBuilder builder, W3dFile.Mesh source, List<W3dFile.Pivot> pivots, Func<int, int> boneOf )
	{
		var vertices = new Vertex[source.Vertices.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var bone = boneOf( i );
			if ( (uint)bone >= pivots.Count ) bone = 0;
			var transform = pivots.Count > 0 ? pivots[bone].World : Mat4.Identity;
			Vector3 normal = i < source.Normals.Length ? Vec3.TransformNormal( source.Normals[i], transform ) : Vec3.UnitZ;
			var uv = i < source.TexCoords.Length ? source.TexCoords[i] : default;
			var tangent = Vector3.Cross( normal, MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal;

			vertices[i] = new()
			{
				Position = Vec3.Transform( source.Vertices[i], transform ), Normal = normal, Tangent = new Vector4( tangent, 1 ), TexCoord = new Vector2( uv.X, uv.Y ),
				Bones = new Color32( (byte)Math.Min( bone, 255 ), 0, 0, 0 ), Weights = new Color32( 255, 0, 0, 0 )
			};
		}

		var triangles = Enumerable.Range( 0, source.Indices.Length / 3 );
		foreach ( var group in triangles.GroupBy( t => (Texture: Pick( source.TextureIds, t ), Shader: Pick( source.ShaderIds, t )) ) )
		{
			var texture = group.Key.Texture < source.Textures.Count ? source.Textures[(int)group.Key.Texture] : null;
			var shader = group.Key.Shader < source.Shaders.Count ? source.Shaders[(int)group.Key.Shader] : default;
			var indices = group.SelectMany( t => source.Indices.Skip( t * 3 ).Take( 3 ) ).ToArray();

			var mesh = new Mesh( GetMaterial( texture, shader, source.IsTwoSided, SideColor( source.Name, texture ) ) );
			mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
			mesh.CreateIndexBuffer( indices.Length, indices );
			mesh.Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) );
			builder.AddMesh( mesh );
		}
	}

	/// <summary>Ids are stored once for the whole mesh or once per triangle. Unset ones are uint.MaxValue.</summary>
	static uint Pick( uint[] ids, int triangle ) => ids.Length switch { 0 => uint.MaxValue, 1 => ids[0], _ => ids[triangle] };

	/// <summary>How a mesh shows its side's colour, which the game reads from the end of the material's name: all over, or where its texture is see-through.</summary>
	static string SideColor( string mesh, string texture )
		=> mesh[(mesh.IndexOf( '.' ) + 1)..].StartsWith( "HOUSECOLOR", StringComparison.OrdinalIgnoreCase ) ? "_sidetint"
		: texture?.StartsWith( "ZHCA", StringComparison.OrdinalIgnoreCase ) == true ? "_sidemask" : "";

	Material GetMaterial( string texture, W3dFile.Shader shader, bool twoSided, string sideColor )
	{
		if ( materials.TryGetValue( (texture, shader, twoSided, sideColor), out var material ) ) return material;

		material = Material.Create( $"{Path}_{materials.Count}{sideColor}", "shaders/complex.shader" );
		material.Set( "g_tColor", Host.FindTexture( texture ) ?? Texture.White );

		// The original has none of these. Anything left unset shows as a checked error texture
		material.Set( "g_tNormal", Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish() );
		material.Set( "g_tRoughness", Texture.White );
		material.Set( "g_tMetalness", Texture.Black );
		material.Set( "g_tAmbientOcclusion", Texture.White );

		if ( shader.AlphaTest ) material.SetFeature( "F_ALPHA_TEST", 1 );
		if ( shader.Translucent || shader.Additive ) material.SetFeature( "F_TRANSLUCENT", 1 );
		if ( shader.Additive ) material.SetFeature( "F_ADDITIVE_BLEND", 1 );
		if ( twoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
		return materials[(texture, shader, twoSided, sideColor)] = material;
	}
}

/// <summary>What s&amp;box doesn't keep about a model's bones. The game has its own copy of this class to read it with.</summary>
[Sandbox.ModelEditor.GameData( "generals_bones" )]
public sealed class BoneData
{
	/// <summary>The bone each bone hangs from, or -1, separated by spaces.</summary>
	public string Parents { get; set; }

	/// <summary>Each mesh and its bone, as NAME=3, separated by |. Muzzle flashes are found by mesh.</summary>
	public string Meshes { get; set; }
}
