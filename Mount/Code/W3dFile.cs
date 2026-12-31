/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from w3d_file.h, meshmdlio.cpp, htree.cpp and hlod.cpp.
**	This is a modified version and is not the original program.
**
**	This program is free software: you can redistribute it and/or modify
**	it under the terms of the GNU General Public License as published by
**	the Free Software Foundation, either version 3 of the License, or
**	(at your option) any later version.
**
**	This program is distributed in the hope that it will be useful,
**	but WITHOUT ANY WARRANTY; without even the implied warranty of
**	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
**	GNU General Public License for more details.
**
**	You should have received a copy of the GNU General Public License
**	along with this program.  If not, see <http://www.gnu.org/licenses/>.
**	Additional terms under GPL section 7 apply: see NOTICE.md.
*/

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Mat4 = System.Numerics.Matrix4x4;
using Quat = System.Numerics.Quaternion;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace GeneralsMount;

/// <summary>The meshes, skeleton, object list and animations of one .w3d file.</summary>
public sealed class W3dFile
{
	const int NameLength = 16;

	public sealed class Mesh
	{
		/// <summary>"container.mesh", how object lists name it.</summary>
		public string Name;
		public uint Attributes;
		public Vec3[] Vertices = [];
		public Vec3[] Normals = [];
		public int[] Indices = [];

		/// <summary>Bone of each vertex, for skins only.</summary>
		public ushort[] Bones;

		public List<string> Textures = new();

		/// <summary>First pass, first stage: one texture index for the mesh, or one per triangle.</summary>
		public uint[] TextureIds = [];
		public Vec2[] TexCoords = [];

		public List<Shader> Shaders = new();

		/// <summary>First pass: one shader index for the mesh, or one per triangle.</summary>
		public uint[] ShaderIds = [];

		public bool IsHidden => (Attributes & 0x1000) != 0;
		public bool IsTwoSided => (Attributes & 0x2000) != 0;
		public bool IsSkin => (Attributes & 0x00FF0000) == 0x00020000;
	}

	public readonly record struct Shader( bool AlphaTest, bool Translucent, bool Additive );
	public readonly record struct Pivot( string Name, int Parent, Mat4 Local, Mat4 World );
	public readonly record struct SubObject( string Name, int Bone );

	public List<Mesh> Meshes { get; } = new();
	public List<Pivot> Pivots { get; } = new();
	public List<W3dAnimation> Animations { get; } = new();

	/// <summary>Objects of the most detailed level, which the format stores last.</summary>
	public List<SubObject> Objects { get; private set; } = new();

	/// <summary>Skeleton the object list uses, often in a file of its own.</summary>
	public string HierarchyName { get; private set; }

	/// <summary>The skeleton a file that starts with an animation is for, from its first 52 bytes.</summary>
	public static string AnimatedHierarchy( byte[] start )
		=> start.Length >= 52 && UInt( start ) is 0x200 or 0x280 ? Text( start.AsSpan( 36, NameLength ) ) : null;

	public W3dFile( byte[] bytes )
	{
		foreach ( var (type, data) in Chunks( bytes ) )
		{
			switch ( type )
			{
				case 0x000: Meshes.Add( ReadMesh( data ) ); break;
				case 0x100: ReadHierarchy( data ); break;
				case 0x200 or 0x280: Animations.Add( new( data, type == 0x280 ) ); break;
				case 0x700: ReadHLod( data ); break;
			}
		}
	}

	internal static List<(uint Type, ReadOnlyMemory<byte> Data)> Chunks( ReadOnlyMemory<byte> data )
	{
		var chunks = new List<(uint, ReadOnlyMemory<byte>)>();
		while ( data.Length >= 8 )
		{
			var type = UInt( data.Span );
			var size = (int)(UInt( data.Span[4..] ) & 0x7FFFFFFF); // the top bit only marks a chunk holding chunks
			if ( size > data.Length - 8 ) throw new InvalidDataException( $"Chunk {type:X} runs past its parent" );

			chunks.Add( (type, data.Slice( 8, size )) );
			data = data[(8 + size)..];
		}
		return chunks;
	}

	internal static uint UInt( ReadOnlySpan<byte> data ) => BinaryPrimitives.ReadUInt32LittleEndian( data );
	internal static float Float( ReadOnlySpan<byte> data ) => BinaryPrimitives.ReadSingleLittleEndian( data );
	static Vec3 ReadVec3( ReadOnlySpan<byte> data ) => new( Float( data ), Float( data[4..] ), Float( data[8..] ) );

	internal delegate T Reader<T>( ReadOnlySpan<byte> record );

	internal static T[] Array<T>( ReadOnlyMemory<byte> data, int stride, Reader<T> read )
	{
		var items = new T[data.Length / stride];
		for ( int i = 0; i < items.Length; i++ ) items[i] = read( data.Span.Slice( i * stride, stride ) );
		return items;
	}

	internal static string Text( ReadOnlySpan<byte> data )
	{
		var end = data.IndexOf( (byte)0 );
		return Encoding.Latin1.GetString( end < 0 ? data : data[..end] );
	}

	static Mesh ReadMesh( ReadOnlyMemory<byte> data )
	{
		var mesh = new Mesh();
		var passes = new List<ReadOnlyMemory<byte>>();

		foreach ( var (type, chunk) in Chunks( data ) )
		{
			switch ( type )
			{
				case 0x1F:
					mesh.Attributes = UInt( chunk.Span[4..] );
					var name = Text( chunk.Span.Slice( 8, NameLength ) );
					var container = Text( chunk.Span.Slice( 8 + NameLength, NameLength ) );
					mesh.Name = container.Length > 0 ? $"{container}.{name}" : name;
					break;
				case 0x02: mesh.Vertices = Array( chunk, 12, ReadVec3 ); break;
				case 0x03: mesh.Normals = Array( chunk, 12, ReadVec3 ); break;
				case 0x0E:
					// 8 byte records: the bone, then padding
					mesh.Bones = Array( chunk, 8, BinaryPrimitives.ReadUInt16LittleEndian );
					break;
				case 0x20:
					// 32 byte records: three indices, then attributes and the plane
					mesh.Indices = new int[chunk.Length / 32 * 3];
					for ( int i = 0; i < mesh.Indices.Length; i++ ) mesh.Indices[i] = (int)UInt( chunk.Span[(i / 3 * 32 + i % 3 * 4)..] );
					break;
				case 0x29:
					// 16 byte records: byte 3 is the destination blend, 12 the alpha test
					for ( var rest = chunk.Span; rest.Length >= 16; rest = rest[16..] )
						mesh.Shaders.Add( new( rest[12] != 0, rest[3] == 5, rest[3] == 1 ) );
					break;
				case 0x30:
					foreach ( var (_, texture) in Chunks( chunk ) )
						foreach ( var (field, value) in Chunks( texture ) )
							if ( field == 0x32 ) mesh.Textures.Add( Text( value.Span ) );
					break;
				case 0x38: passes.Add( chunk ); break;
			}
		}

		// shortcut: draws one pass and stage, add the rest when night glow and reflections are drawn
		if ( passes.Count > 0 ) ReadPass( mesh, passes[0] );
		if ( passes.Count > 1 )
		{
			// A see-through second pass is the real surface, laid over a reflection of the sky that only shows in windows
			var over = new Mesh();
			ReadPass( over, passes[1] );
			if ( over.ShaderIds.Length > 0 && over.ShaderIds[0] < mesh.Shaders.Count && mesh.Shaders[(int)over.ShaderIds[0]].Translucent )
			{
				(mesh.TextureIds, mesh.TexCoords) = (over.TextureIds, over.TexCoords);
				mesh.ShaderIds = [];
			}
		}

		foreach ( var index in mesh.Indices )
			if ( (uint)index >= mesh.Vertices.Length ) throw new InvalidDataException( $"{mesh.Name} has a triangle outside its vertices" );

		return mesh;
	}

	static void ReadPass( Mesh mesh, ReadOnlyMemory<byte> pass )
	{
		foreach ( var (type, stage) in Chunks( pass ) )
		{
			if ( type == 0x3A ) mesh.ShaderIds = Array( stage, 4, UInt );
			if ( type != 0x48 ) continue;

			foreach ( var (field, value) in Chunks( stage ) )
			{
				if ( field == 0x49 ) mesh.TextureIds = Array( value, 4, UInt );
				if ( field == 0x4A ) mesh.TexCoords = Array( value, 8, x => new Vec2( Float( x ), 1 - Float( x[4..] ) ) );
			}
			return;
		}
	}

	void ReadHierarchy( ReadOnlyMemory<byte> data )
	{
		foreach ( var (type, chunk) in Chunks( data ) )
		{
			if ( type != 0x102 ) continue;

			const int size = NameLength + 4 + 12 + 12 + 16;
			for ( var rest = chunk.Span; rest.Length >= size; rest = rest[size..] )
			{
				var parent = (int)UInt( rest[NameLength..] );
				if ( parent >= Pivots.Count ) throw new InvalidDataException( "A bone comes before its parent" );

				var q = rest[(NameLength + 28)..];
				var local = Mat4.CreateFromQuaternion( new Quat( ReadVec3( q ), Float( q[12..] ) ) );
				local.Translation = ReadVec3( rest[(NameLength + 4)..] );
				Pivots.Add( new Pivot( Text( rest[..NameLength] ), parent, local, parent < 0 ? local : local * Pivots[parent].World ) );
			}
		}
	}

	void ReadHLod( ReadOnlyMemory<byte> data )
	{
		foreach ( var (type, chunk) in Chunks( data ) )
		{
			if ( type == 0x701 ) HierarchyName = Text( chunk.Span.Slice( 8 + NameLength, NameLength ) );
			if ( type != 0x702 ) continue;

			Objects = new();
			foreach ( var (field, value) in Chunks( chunk ) )
				if ( field == 0x704 ) Objects.Add( new( Text( value.Span[4..] ), (int)UInt( value.Span ) ) );
		}
	}
}
