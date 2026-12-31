/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from WorldHeightMap.cpp, PolygonTrigger.cpp, TerrainLogic.cpp and refdecode.cpp.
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
// shortcut: blends that use an edge picture instead of fading show a hard edge, add them if a map needs it
public sealed class MapFile
{
	public const float CellSize = 10, HeightScale = CellSize / 16;

	public sealed record TileSet( string Name, int FirstTile, int Count, int Width );
	/// <summary>Another tile faded in over a cell. Corners go round from the cell's own point: 1, 2, 4 and 8 for those where it shows fully.</summary>
	public readonly record struct Blend( int Tile, int Corners, bool Flip );
	/// <summary>Texture coordinates for a cell on a cliff, so its texture isn't stretched: a U and V for each corner, in pixels from the bottom left of the tile set.</summary>
	public sealed record CliffTexture( int Tile, float[] Coordinates, bool Flip );
	public sealed record MapObject( string Name, float X, float Y, float Z, float Angle, int Flags, Dictionary<string, object> Properties );

	/// <summary>An area that scripts refer to by name, such as a base's surroundings.</summary>
	public sealed class Area( string name, (int X, int Y)[] points )
	{
		public readonly string Name = name;
		readonly int left = points.Min( x => x.X ), right = points.Max( x => x.X ), bottom = points.Min( x => x.Y ), top = points.Max( x => x.Y );
		public (float X, float Y) Center => ((left + right) / 2f, (bottom + top) / 2f);
		/// <summary>The original adds the top and bottom where it means to subtract them, so this is larger than the area looks.</summary>
		public readonly float Radius = MathF.Sqrt( Square( (points.Max( x => x.X ) - points.Min( x => x.X )) / 2f ) + Square( (points.Max( x => x.Y ) + points.Min( x => x.Y )) / 2f ) );
		static float Square( float x ) => x * x;

		public bool Contains( float worldX, float worldY )
		{
			int x = (int)worldX, y = (int)worldY;
			if ( x < left || y < bottom || x > right || y > top ) return false;
			var inside = false;
			for ( var i = 0; i < points.Length; i++ )
			{
				var (a, b) = (points[i], points[(i + 1) % points.Length]);
				if ( a.Y == b.Y || (a.Y < y && b.Y < y) || (a.Y >= y && b.Y >= y) || (a.X < x && b.X < x) ) continue;
				if ( a.X + (b.X - a.X) * (y - a.Y) / (float)(b.Y - a.Y) >= x ) inside = !inside;
			}
			return inside;
		}
	}

	/// <summary>A named point, on up to three paths, with the points that can come after it.</summary>
	public sealed record Waypoint( int Id, string Name, float X, float Y, string[] Paths, bool BothWays )
	{
		public readonly List<Waypoint> Next = new();
	}

	public int Width, Height, Border;
	/// <summary>The cells a battle may use, from the inside of the border.</summary>
	public int PlayWidth, PlayHeight;
	public byte[] Heights = [];
	public short[] Tiles = [];
	public bool[] Cliffs = [];
	/// <summary>For each cell, which of the blends it has, 0 for none.</summary>
	public short[] BlendIndices = [], ExtraBlendIndices = [], CliffTextureIndices = [];
	public Blend[] Blends = [];
	public CliffTexture[] CliffTextures = [];
	public List<TileSet> TileSets = new();
	public List<MapObject> Objects = new();

	public List<Area> Areas = new();
	public List<Waypoint> Waypoints = new();

	/// <summary>Null once the map is read.</summary>
	ChunkReader read;

	/// <summary>A map made in code, all one tile and with nothing on it.</summary>
	public MapFile( int width, int height, byte[] heights )
	{
		(Width, Height, Heights) = (width, height, heights);
		(PlayWidth, PlayHeight) = (width, height);
		Tiles = new short[heights.Length];
		Cliffs = new bool[heights.Length];
		(BlendIndices, ExtraBlendIndices, CliffTextureIndices) = (new short[heights.Length], new short[heights.Length], new short[heights.Length]);
		FindCliffs();
	}

	public MapFile( byte[] file )
	{
		read = new ChunkReader( Unpack( file ) );
		ReadChunks( null );
		if ( Heights.Length == 0 || Tiles.Length == 0 ) throw new InvalidDataException( "The map has no terrain" );
		LinkWaypoints();
		read = null;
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

	void ReadChunks( int? end )
	{
		foreach ( var (name, version, next) in read.Chunks( end ) )
		{
			switch ( name )
			{
				case "HeightMapData": ReadHeights( version ); break;
				case "BlendTileData": ReadTiles( version ); break;
				case "ObjectsList": ReadChunks( next ); break;
				case "Object": ReadObject( version ); break;
				case "PolygonTriggers": ReadAreas( version ); break;
				case "WaypointsList":
					for ( var left = Int(); left > 0; left-- ) links.Add( (Int(), Int()) );
					break;
			}
		}
	}

	readonly List<(int From, int To)> links = new();

	void ReadAreas( int version )
	{
		for ( var left = Int(); left > 0; left-- )
		{
			var name = Text();
			if ( version >= 4 ) Text();
			Int();
			if ( version >= 2 ) Take( 1 );
			if ( version >= 3 ) Take( 5 );
			var points = new (int, int)[Math.Clamp( Int(), 0, 1 << 16 )];
			for ( var i = 0; i < points.Length; i++ )
			{
				points[i] = (Int(), Int());
				Int();
			}
			if ( points.Length >= 2 ) Areas.Add( new( name, points ) );
		}
	}

	/// <summary>The last waypoint in the file comes first, as in the original.</summary>
	void LinkWaypoints()
	{
		foreach ( var item in Objects )
		{
			if ( item.Properties.GetValueOrDefault( "waypointID" ) is not int id ) continue;
			string Word( string key ) => item.Properties.GetValueOrDefault( key ) as string ?? "";
			Waypoints.Insert( 0, new( id, Word( "waypointName" ), item.X, item.Y, [Word( "waypointPathLabel1" ), Word( "waypointPathLabel2" ), Word( "waypointPathLabel3" )], item.Properties.GetValueOrDefault( "waypointPathBiDirectional" ) is true ) );
		}
		foreach ( var (from, to) in links )
		{
			Waypoint a = Waypoints.LastOrDefault( x => x.Id == from ), b = Waypoints.LastOrDefault( x => x.Id == to );
			if ( a is null || b is null || a == b || a.Next.Contains( b ) ) continue;
			a.Next.Add( b );
			if ( a.BothWays && !b.Next.Contains( a ) ) b.Next.Add( a );
		}
	}

	void ReadHeights( int version )
	{
		if ( version < 2 ) throw new InvalidDataException( "This map uses an early height format" );
		Width = Int();
		Height = Int();
		Border = version >= 3 ? Int() : 0;
		(PlayWidth, PlayHeight) = (Width - 2 * Border, Height - 2 * Border);
		// Scripts can switch to the others, which only missions do
		var areas = version >= 4 ? Int() : 0;
		if ( areas > 0 )
		{
			(PlayWidth, PlayHeight) = (Int(), Int());
			Take( 8 * (areas - 1) );
		}

		var size = Int();
		if ( Width <= 0 || Height <= 0 || size != Width * Height ) throw new InvalidDataException( "Map size doesn't match its height data" );
		Heights = Take( size ).ToArray();
	}

	void ReadTiles( int version )
	{
		var size = Int();
		if ( version < 2 || size != Heights.Length ) throw new InvalidDataException( "Map tiles don't match its height data" );

		Tiles = Shorts( size );
		BlendIndices = Shorts( size );
		ExtraBlendIndices = version >= 6 ? Shorts( size ) : new short[size];
		CliffTextureIndices = version >= 5 ? Shorts( size ) : new short[size];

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

		Int();
		int blends = Int(), cliffTextures = version >= 5 ? Int() : 1;
		if ( blends is < 0 or > 1 << 16 || cliffTextures is < 0 or > 1 << 16 ) throw new InvalidDataException( "Unlikely number of blends in map" );
		var sets = Int();
		for ( var i = 0; i < sets; i++ )
		{
			int first = Int(), count = Int(), width = Int();
			Int();
			TileSets.Add( new TileSet( Text(), first, count, width ) );
		}

		if ( version >= 4 )
		{
			Int();
			var edges = Int();
			for ( var i = 0; i < edges; i++ )
			{
				Take( 12 );
				Text();
			}
		}

		Blends = new Blend[Math.Max( blends, 1 )];
		for ( var i = 1; i < blends; i++ ) Blends[i] = ReadBlend( version );
		CliffTextures = new CliffTexture[Math.Max( cliffTextures, 1 )];
		for ( var i = 1; i < cliffTextures; i++ )
		{
			var tile = Int();
			var coordinates = new float[8];
			for ( var j = 0; j < 8; j++ ) coordinates[j] = Real() * 2048;
			CliffTextures[i] = new( tile, coordinates, Take( 2 )[0] != 0 );
		}

		// 0 is no blend, and so is an index the map has nothing for
		Check( BlendIndices, Blends.Length );
		Check( ExtraBlendIndices, Blends.Length );
		Check( CliffTextureIndices, CliffTextures.Length );

		static void Check( short[] indices, int count )
		{
			for ( var i = 0; i < indices.Length; i++ ) if ( indices[i] < 0 || indices[i] >= count ) indices[i] = 0;
		}
	}

	Blend ReadBlend( int version )
	{
		const int inverted = 1, flipped = 2, endMark = 0x7ada0000;
		var tile = Int();
		var kind = Take( 5 );
		bool across = kind[0] != 0, up = kind[1] != 0, right = kind[2] != 0, left = kind[3] != 0, isInverted = (kind[4] & inverted) != 0;
		var flip = (across || up) && (kind[4] & flipped) != 0;
		var isLong = version >= 3 && Take( 1 )[0] != 0;
		var hasEdge = version >= 4 && Int() >= 0;
		if ( Int() != endMark ) throw new InvalidDataException( "The map's blends are damaged" );
		if ( hasEdge ) return new( tile, 0, false );

		var corners = 0;
		if ( across ) corners |= isInverted ? 1 | 8 : 2 | 4;
		if ( up ) corners |= isInverted ? 1 | 2 : 4 | 8;
		if ( right ) corners |= isInverted ? isLong ? 1 | 2 | 4 : 2 : isLong ? 2 | 4 | 8 : 4;
		if ( left ) corners |= isInverted ? isLong ? 8 | 1 | 2 : 1 : isLong ? 4 | 8 | 1 : 8;
		return new( tile, corners, flip || (right && !isInverted) || (left && isInverted) );
	}

	short[] Shorts( int count )
	{
		var bytes = Take( count * 2 );
		var result = new short[count];
		for ( var i = 0; i < count; i++ ) result[i] = BinaryPrimitives.ReadInt16LittleEndian( bytes[(i * 2)..] );
		return result;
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
		Objects.Add( new MapObject( name, x, y, version <= 2 ? 0 : z, angle, flags, version >= 2 ? read.Properties() : new() ) );
	}

	ReadOnlySpan<byte> Take( int count ) => read.Take( count );
	int Int() => read.Int();
	float Real() => read.Real();
	string Text() => read.Text();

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