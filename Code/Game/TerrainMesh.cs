/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from WorldHeightMap.cpp.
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
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using SGenerals.Data;

namespace SGenerals;

/// <summary>Turns a map's heights and tiles into a model, one mesh for each mix of terrain textures.</summary>
static class TerrainMesh
{
	// shortcut: cliffs without their own coordinates in the map look stretched, the original works some out from the slope, port that when cliffs need to look right
	const float TilePixels = 64;

	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord( 0 )] public Vector2 TexCoord;
		/// <summary>The first blend's texture coordinates, how much of it shows, and how much of the second.</summary>
		[VertexLayout.TexCoord( 4 )] public Vector4 First;
		[VertexLayout.TexCoord( 5 )] public Vector4 Second;
	}

	readonly record struct Mix( MapFile.TileSet Base, MapFile.TileSet First, MapFile.TileSet Second );

	public static Model Build( MapFile map, Func<string, Texture> findTexture )
	{
		var parts = new Dictionary<Mix, (List<Vertex> Vertices, List<int> Indices)>();
		var plain = new MapFile.TileSet( "", 0, 1, 1 );

		// Each tile covers two cells by two, and its index holds which quarter this cell shows
		var owner = new Dictionary<int, MapFile.TileSet>();
		foreach ( var set in map.TileSets )
			for ( var i = 0; i < set.Count; i++ ) owner[set.FirstTile + i] = set;

		var points = new Vector2[3][];
		for ( var y = 0; y < map.Height - 1; y++ )
		{
			for ( var x = 0; x < map.Width - 1; x++ )
			{
				var cell = y * map.Width + x;
				var (first, second) = (map.Blends.ElementAtOrDefault( map.BlendIndices[cell] ), map.Blends.ElementAtOrDefault( map.ExtraBlendIndices[cell] ));
				var cliff = map.CliffTextures.ElementAtOrDefault( map.CliffTextureIndices[cell] );
				var set = owner.GetValueOrDefault( map.Tiles[cell] >> 2, plain );
				// A cell without a blend can join any mix, so it uses its own texture again
				var mix = new Mix( set, first.Corners == 0 ? set : owner.GetValueOrDefault( first.Tile >> 2, set ), second.Corners == 0 ? set : owner.GetValueOrDefault( second.Tile >> 2, set ) );
				if ( !parts.TryGetValue( mix, out var part ) ) parts[mix] = part = (new(), new());

				var flip = first.Flip || second.Flip;
				points[0] = Coordinates( map.Tiles[cell], mix.Base, plain, cliff, owner, ref flip, map, x, y );
				points[1] = first.Corners == 0 ? points[0] : Coordinates( first.Tile, mix.First, plain, cliff, owner, ref flip, map, x, y );
				points[2] = second.Corners == 0 ? points[0] : Coordinates( second.Tile, mix.Second, plain, cliff, owner, ref flip, map, x, y );

				var start = part.Vertices.Count;
				for ( var i = 0; i < 4; i++ )
				{
					var (px, py) = (x + (i is 1 or 2 ? 1 : 0), y + (i >= 2 ? 1 : 0));
					var slopeX = (map.HeightAt( px + 1, py ) - map.HeightAt( px - 1, py )) / (2 * MapFile.CellSize);
					var slopeY = (map.HeightAt( px, py + 1 ) - map.HeightAt( px, py - 1 )) / (2 * MapFile.CellSize);
					part.Vertices.Add( new Vertex
					{
						Position = Position( map, px, py ),
						Normal = new Vector3( -slopeX, -slopeY, 1 ).Normal,
						Tangent = new Vector4( new Vector3( 1, 0, slopeX ).Normal, 1 ),
						TexCoord = points[0][i],
						First = new Vector4( points[1][i].x, points[1][i].y, first.Corners >> i & 1, second.Corners >> i & 1 ),
						Second = new Vector4( points[2][i].x, points[2][i].y, 0, 0 )
					} );
				}
				// Which way a cell is split decides how a blend fades across it
				if ( flip ) part.Indices.AddRange( [start, start + 1, start + 3, start + 1, start + 2, start + 3] );
				else part.Indices.AddRange( [start, start + 1, start + 2, start, start + 2, start + 3] );
			}
		}

		var builder = Model.Builder.WithName( "terrain" );
		foreach ( var (mix, (vertices, indices)) in parts )
		{
			Texture TextureOf( MapFile.TileSet set ) => (set == plain ? Checker() : findTexture( set.Name )) ?? Texture.White;
			var material = Material.Create( $"terrain_{mix.Base.Name}_{mix.First.Name}_{mix.Second.Name}", "shaders/ground.shader" );
			material.Set( "g_tColor", TextureOf( mix.Base ) );
			material.Set( "g_tColorB", TextureOf( mix.First ) );
			material.Set( "g_tColorC", TextureOf( mix.Second ) );

			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices );
			mesh.Bounds = new BBox( Position( map, 0, 0 ).WithZ( 0 ), Position( map, map.Width - 1, map.Height - 1 ).WithZ( 255 * MapFile.HeightScale ) );
			builder.AddMesh( mesh );
		}
		return builder.Create();
	}

	/// <summary>Where each corner of a cell is in its texture. The corners go round from the cell's own point.</summary>
	static Vector2[] Coordinates( int index, MapFile.TileSet set, MapFile.TileSet plain, MapFile.CliffTexture cliff, Dictionary<int, MapFile.TileSet> owner, ref bool flip, MapFile map, int x, int y )
	{
		// On a cliff the map says itself, but only for the texture it was made with
		if ( cliff is not null && set != plain && owner.GetValueOrDefault( cliff.Tile >> 2 ) == set )
		{
			if ( cliff.Flip ) flip = MathF.Abs( map.HeightAt( x, y ) - map.HeightAt( x + 1, y + 1 ) ) > MathF.Abs( map.HeightAt( x + 1, y ) - map.HeightAt( x, y + 1 ) );
			var size = set.Width * TilePixels;
			return Enumerable.Range( 0, 4 ).Select( i => new Vector2( cliff.Coordinates[i * 2] / size, 1 + cliff.Coordinates[i * 2 + 1] / size ) ).ToArray();
		}

		var tile = set == plain ? 0 : (index >> 2) - set.FirstTile;
		var step = 0.5f / set.Width;
		var left = (tile % set.Width * 2 + (index & 1)) * step;
		var bottom = 1 - (tile / set.Width * 2 + (index >> 1 & 1)) * step;
		return [new( left, bottom ), new( left + step, bottom ), new( left + step, bottom - step ), new( left, bottom - step )];
	}

	static Vector3 Position( MapFile map, int x, int y )
		=> new( (x - map.Border) * MapFile.CellSize, (y - map.Border) * MapFile.CellSize, map.HeightAt( x, y ) );

	/// <summary>Squares, so slopes and movement can be seen without the game's textures.</summary>
	static Texture Checker()
	{
		var pixels = new byte[64 * 64 * 4];
		for ( var i = 0; i < 64 * 64; i++ )
		{
			var edge = i % 64 < 2 || i / 64 < 2;
			(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = edge ? ((byte)70, (byte)85, (byte)55, (byte)255) : ((byte)95, (byte)115, (byte)75, (byte)255);
		}
		return Texture.Create( 64, 64 ).WithData( pixels ).Finish();
	}
}