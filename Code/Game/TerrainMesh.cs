using System;
using System.Collections.Generic;
using Sandbox;
using SGenerals.Data;

namespace SGenerals;

/// <summary>Turns a map's heights and tiles into a model, one mesh for each terrain texture.</summary>
static class TerrainMesh
{
	public static Model Build( MapFile map, Func<string, Texture> findTexture )
	{
		var parts = new Dictionary<MapFile.TileSet, (List<SimpleVertex> Vertices, List<int> Indices)>();
		var plain = new MapFile.TileSet( "", 0, 1, 1 );

		// Each tile covers two cells by two, and its index holds which quarter this cell shows
		var owner = new Dictionary<int, MapFile.TileSet>();
		foreach ( var set in map.TileSets )
			for ( var i = 0; i < set.Count; i++ ) owner[set.FirstTile + i] = set;

		for ( var y = 0; y < map.Height - 1; y++ )
		{
			for ( var x = 0; x < map.Width - 1; x++ )
			{
				var index = map.Tiles[y * map.Width + x];
				var set = owner.GetValueOrDefault( index >> 2, plain );
				if ( !parts.TryGetValue( set, out var part ) ) parts[set] = part = (new(), new());

				var tile = set == plain ? 0 : (index >> 2) - set.FirstTile;
				var step = 0.5f / set.Width;
				var left = (tile % set.Width * 2 + (index & 1)) * step;
				var bottom = 1 - (tile / set.Width * 2 + (index >> 1 & 1)) * step;

				var first = part.Vertices.Count;
				part.Vertices.Add( Vertex( map, x, y, left, bottom ) );
				part.Vertices.Add( Vertex( map, x + 1, y, left + step, bottom ) );
				part.Vertices.Add( Vertex( map, x + 1, y + 1, left + step, bottom - step ) );
				part.Vertices.Add( Vertex( map, x, y + 1, left, bottom - step ) );
				part.Indices.AddRange( [first, first + 1, first + 2, first, first + 2, first + 3] );
			}
		}

		var builder = Model.Builder.WithName( "terrain" );
		foreach ( var (set, (vertices, indices)) in parts )
		{
			var material = Material.Create( $"terrain_{set.Name}", "shaders/complex.shader" );
			material.Set( "g_tColor", (set == plain ? Checker() : findTexture( set.Name )) ?? Texture.White );

			// Anything left unset shows as a checked error texture
			material.Set( "g_tNormal", Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish() );
			material.Set( "g_tRoughness", Texture.White );
			material.Set( "g_tMetalness", Texture.Black );
			material.Set( "g_tAmbientOcclusion", Texture.White );

			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices );
			mesh.Bounds = new BBox( Position( map, 0, 0 ).WithZ( 0 ), Position( map, map.Width - 1, map.Height - 1 ).WithZ( 255 * MapFile.HeightScale ) );
			builder.AddMesh( mesh );
		}
		return builder.Create();
	}

	static SimpleVertex Vertex( MapFile map, int x, int y, float u, float v )
	{
		var slopeX = (map.HeightAt( x + 1, y ) - map.HeightAt( x - 1, y )) / (2 * MapFile.CellSize);
		var slopeY = (map.HeightAt( x, y + 1 ) - map.HeightAt( x, y - 1 )) / (2 * MapFile.CellSize);
		return new( Position( map, x, y ), new Vector3( -slopeX, -slopeY, 1 ).Normal, new Vector3( 1, 0, slopeX ).Normal, new Vector2( u, v ) );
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