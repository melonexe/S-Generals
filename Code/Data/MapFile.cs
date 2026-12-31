/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from DataChunk.cpp, WorldHeightMap.cpp and refdecode.cpp.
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
using System.Linq;
using System.Text;

namespace SGenerals.Data;

/// <summary>A map: its terrain and what stands on it. Heights are per grid point, tiles and cliffs per cell.</summary>
// shortcut: base tiles only, add blends and stretched cliff textures when the terrain needs to look right
public sealed class MapFile
{
	public const float CellSize = 10, HeightScale = CellSize / 16;

	public sealed record TileSet( string Name, int FirstTile, int Count, int Width );
	public sealed record MapObject( string Name, float X, float Y, float Z, float Angle, int Flags, Dictionary<string, object> Properties );

	public int Width, Height, Border;
	public byte[] Heights = [];
	public short[] Tiles = [];
	public bool[] Cliffs = [];
	public List<TileSet> TileSets = new();
	public List<MapObject> Objects = new();

	byte[] data;
	int position;
	readonly Dictionary<uint, string> names = new();

	/// <summary>A map made in code, all one tile and with nothing on it.</summary>
	public MapFile( int width, int height, byte[] heights )
	{
		(Width, Height, Heights) = (width, height, heights);
		Tiles = new short[heights.Length];
		Cliffs = new bool[heights.Length];
		FindCliffs();
	}

	public MapFile( byte[] file )
	{
		data = Unpack( file );
		if ( Encoding.Latin1.GetString( data, 0, 4 ) != "CkMp" ) throw new InvalidDataException( "Not a map" );

		position = 4;
		var count = Int();
		for ( var i = 0; i < count; i++ )
		{
			var name = Text( data[position++] );
			names[(uint)Int()] = name;
		}

		ReadChunks( data.Length );
		if ( Heights.Length == 0 || Tiles.Length == 0 ) throw new InvalidDataException( "The map has no terrain" );
		data = null;
	}

	/// <summary>Height at a grid point. Points off the edge take the nearest one's.</summary>
	public float HeightAt( int x, int y ) => Heights[Math.Clamp( y, 0, Height - 1 ) * Width + Math.Clamp( x, 0, Width - 1 )] * HeightScale;

	/// <summary>Ground height at a world position. The playable area starts at 0, 0, inside the border.</summary>
	public float GroundAt( float worldX, float worldY )
	{
		float x = worldX / CellSize + Border, y = worldY / CellSize + Border;
		int cellX = (int)MathF.Floor( x ), cellY = (int)MathF.Floor( y );
		float dx = x - cellX, dy = y - cellY;
		float a = HeightAt( cellX, cellY ), b = HeightAt( cellX + 1, cellY ), c = HeightAt( cellX + 1, cellY + 1 ), d = HeightAt( cellX, cellY + 1 );

		// The same two triangles as the terrain mesh, which split from this corner to the opposite one
		return dy > dx ? a + dy * (d - a) + dx * (c - d) : a + dx * (b - a) + dy * (c - b);
	}

	void ReadChunks( int end )
	{
		while ( position + 10 <= end )
		{
			var name = names.GetValueOrDefault( (uint)Int(), "" );
			var version = BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
			var size = Int();
			var next = position + size;
			if ( size < 0 || next > end ) throw new InvalidDataException( $"Map section {name} is cut short" );

			switch ( name )
			{
				case "HeightMapData": ReadHeights( version ); break;
				case "BlendTileData": ReadTiles( version ); break;
				case "ObjectsList": ReadChunks( next ); break;
				case "Object": ReadObject( version ); break;
			}
			position = next;
		}
	}

	void ReadHeights( int version )
	{
		if ( version < 2 ) throw new InvalidDataException( "This map uses an early height format" );
		Width = Int();
		Height = Int();
		Border = version >= 3 ? Int() : 0;
		if ( version >= 4 ) Take( 8 * Int() );

		var size = Int();
		if ( Width <= 0 || Height <= 0 || size != Width * Height ) throw new InvalidDataException( "Map size doesn't match its height data" );
		Heights = Take( size ).ToArray();
	}

	void ReadTiles( int version )
	{
		var size = Int();
		if ( version < 2 || size != Heights.Length ) throw new InvalidDataException( "Map tiles don't match its height data" );

		var tiles = Take( size * 2 );
		Tiles = new short[size];
		for ( var i = 0; i < size; i++ ) Tiles[i] = BinaryPrimitives.ReadInt16LittleEndian( tiles[(i * 2)..] );

		Take( size * 2 );
		if ( version >= 6 ) Take( size * 2 );
		if ( version >= 5 ) Take( size * 2 );

		Cliffs = new bool[size];
		if ( version >= 7 )
		{
			// Version 7 was saved with rows a byte short
			var row = (Width + (version == 7 ? 1 : 7)) / 8;
			var flags = Take( row * Height );
			for ( var i = 0; i < size; i++ )
			{
				var x = i % Width;
				Cliffs[i] = x / 8 < row && (flags[i / Width * row + x / 8] & 1 << x % 8) != 0;
			}
		}
		else
		{
			FindCliffs();
		}

		Take( version >= 5 ? 12 : 8 );
		var sets = Int();
		for ( var i = 0; i < sets; i++ )
		{
			int first = Int(), count = Int(), width = Int();
			Int();
			TileSets.Add( new TileSet( Text(), first, count, width ) );
		}
	}

	void FindCliffs()
	{
		for ( var y = 0; y < Height - 1; y++ )
			for ( var x = 0; x < Width - 1; x++ )
				Cliffs[y * Width + x] = IsSteep( x, y );
	}

	bool IsSteep( int x, int y )
	{
		float a = HeightAt( x, y ), b = HeightAt( x + 1, y ), c = HeightAt( x, y + 1 ), d = HeightAt( x + 1, y + 1 );
		const float slopeLimit = 9.8f;
		return MathF.Max( MathF.Max( a, b ), MathF.Max( c, d ) ) - MathF.Min( MathF.Min( a, b ), MathF.Min( c, d ) ) > slopeLimit;
	}

	void ReadObject( int version )
	{
		float x = Real(), y = Real(), z = Real(), angle = Real();
		var flags = Int();
		var name = Text();
		Objects.Add( new MapObject( name, x, y, version <= 2 ? 0 : z, angle, flags, version >= 2 ? Properties() : new() ) );
	}

	Dictionary<string, object> Properties()
	{
		var properties = new Dictionary<string, object>();
		var count = BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
		for ( var i = 0; i < count; i++ )
		{
			var key = Int();
			properties[names.GetValueOrDefault( (uint)key >> 8, "" )] = (key & 0xff) switch
			{
				0 => Take( 1 )[0] != 0,
				1 => Int(),
				2 => Real(),
				3 => Text(),
				4 => Encoding.Unicode.GetString( Take( 2 * BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) ) ) ),
				_ => throw new InvalidDataException( "Unknown property type in map" )
			};
		}
		return properties;
	}

	ReadOnlySpan<byte> Take( int count )
	{
		if ( count < 0 || count > data.Length - position ) throw new InvalidDataException( "The map ends too soon" );
		position += count;
		return data.AsSpan( position - count, count );
	}

	int Int() => BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) );
	float Real() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
	string Text() => Text( BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) ) );
	string Text( int length ) => Encoding.Latin1.GetString( Take( length ) );

	/// <summary>Most maps are compressed, with a four letter tag and the full size in front.</summary>
	static byte[] Unpack( byte[] file )
	{
		if ( file.Length < 10 ) throw new InvalidDataException( "Not a map" );
		var tag = Encoding.Latin1.GetString( file, 0, 3 );
		if ( tag != "EAR" && !tag.StartsWith( "ZL" ) ) return file;

		var size = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( 4 ) );
		if ( size is <= 0 or > 64 << 20 ) throw new InvalidDataException( "Unlikely map size" );
		if ( tag == "EAR" ) return UnpackRef( file.AsSpan( 8 ), size );

		// s&box doesn't allow ZLibStream. After its two byte header, zlib data is plain deflate
		using var zlib = new System.IO.Compression.DeflateStream( new MemoryStream( file, 10, file.Length - 10 ), System.IO.Compression.CompressionMode.Decompress );
		var result = new byte[size];
		zlib.ReadExactly( result );
		return result;
	}

	/// <summary>EA's RefPack: runs of new bytes, each followed by a copy of earlier output.</summary>
	static byte[] UnpackRef( ReadOnlySpan<byte> packed, int size )
	{
		var result = new byte[size];
		int type = packed[0] << 8 | packed[1], sizeBytes = (type & 0x8000) != 0 ? 4 : 3;
		int read = 2 + sizeBytes * ((type & 0x100) != 0 ? 2 : 1), write = 0;

		while ( true )
		{
			int a = packed[read++], fresh, distance = 0, copy = 0;
			if ( a < 0x80 )
			{
				int b = packed[read++];
				(fresh, distance, copy) = (a & 3, ((a & 0x60) << 3) + b + 1, (a >> 2 & 7) + 3);
			}
			else if ( a < 0xc0 )
			{
				int b = packed[read++], c = packed[read++];
				(fresh, distance, copy) = (b >> 6, ((b & 0x3f) << 8) + c + 1, (a & 0x3f) + 4);
			}
			else if ( a < 0xe0 )
			{
				int b = packed[read++], c = packed[read++], d = packed[read++];
				(fresh, distance, copy) = (a & 3, ((a & 0x10) << 12) + (b << 8) + c + 1, ((a & 0x0c) << 6) + d + 5);
			}
			else
			{
				fresh = a < 0xfc ? ((a & 0x1f) << 2) + 4 : a & 3;
			}

			packed.Slice( read, fresh ).CopyTo( result.AsSpan( write ) );
			read += fresh;
			write += fresh;
			for ( ; copy > 0; copy--, write++ ) result[write] = result[write - distance];
			if ( a >= 0xfc ) break;
		}

		if ( write != size ) throw new InvalidDataException( "The compressed map is damaged" );
		return result;
	}
}