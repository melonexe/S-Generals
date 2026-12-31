/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from AIPathfind.cpp.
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
using SGenerals.Data;

namespace SGenerals.Logic;

// Inside the namespace, or s&box's own Vector2 would be used instead
using System.Numerics;

/// <summary>Finds ways around cliffs and buildings, one map cell at a time.</summary>
// shortcut: ignores water, bridges and how wide a unit is, add them when units need to use them
public sealed class PathFinder
{
	readonly int width, height;
	readonly byte[] blocked;
	readonly bool[] cliffs;
	readonly float[] cost;
	readonly int[] from, visit;
	int search;

	public PathFinder( MapFile map )
	{
		width = map.Width - 1 - 2 * map.Border;
		height = map.Height - 1 - 2 * map.Border;
		if ( width <= 0 || height <= 0 ) throw new ArgumentException( "The map has no playable area" );

		blocked = new byte[width * height];
		cliffs = new bool[blocked.Length];
		cost = new float[blocked.Length];
		from = new int[blocked.Length];
		visit = new int[blocked.Length];
		for ( var i = 0; i < blocked.Length; i++ )
		{
			cliffs[i] = map.Cliffs[(i / width + map.Border) * map.Width + i % width + map.Border];
			blocked[i] = (byte)(cliffs[i] ? 1 : 0);
		}
	}

	/// <summary>On the map and not a cliff. Buildings don't count.</summary>
	public bool IsGround( Vector2 at ) => Cell( at ) >= 0 && !IsCliff( at );

	/// <summary>How far the playable area goes.</summary>
	public Vector2 Size => new Vector2( width, height ) * MapFile.CellSize;

	/// <summary>Every cell that can be reached from somewhere, to ask about many places at once.</summary>
	public Func<Vector2, bool> Reach( Vector2 start )
	{
		var reached = new bool[blocked.Length];
		var open = new Stack<int>();
		if ( Cell( start ) is >= 0 and var first ) open.Push( first );
		while ( open.TryPop( out var cell ) )
		{
			if ( reached[cell] ) continue;
			reached[cell] = true;
			int x = cell % width, y = cell / width;
			if ( IsOpen( x - 1, y ) ) open.Push( cell - 1 );
			if ( IsOpen( x + 1, y ) ) open.Push( cell + 1 );
			if ( IsOpen( x, y - 1 ) ) open.Push( cell - width );
			if ( IsOpen( x, y + 1 ) ) open.Push( cell + width );
		}
		return at => Cell( at ) is >= 0 and var cell && reached[cell];
	}

	public void Block( Unit building ) => Mark( building, 1 );
	public void Unblock( Unit building ) => Mark( building, -1 );

	void Mark( Unit building, int change )
	{
		var facing = building.Facing;
		for ( var i = 0; i < blocked.Length; i++ )
		{
			var offset = Center( i ) - building.Position;
			if ( offset.Length() > building.Radius ) continue;
			if ( building.Template.Geometry == "BOX" )
			{
				var along = MathF.Abs( Vector2.Dot( offset, facing ) );
				var across = MathF.Abs( offset.X * facing.Y - offset.Y * facing.X );
				if ( along > building.Template.MajorRadius || across > building.Template.MinorRadius ) continue;
			}
			blocked[i] = (byte)(blocked[i] + change);
		}
	}

	/// <summary>True on ground nothing can stand on, whatever has been built.</summary>
	public bool IsCliff( Vector2 position ) => Cell( position ) is not (>= 0 and var cell) || cliffs[cell];
	public bool IsOpen( Vector2 position ) => Cell( position ) is >= 0 and var cell && blocked[cell] == 0;

	/// <summary>The point itself if it will do, or else the first cell that does, going round it in a widening square.</summary>
	public Vector2? Nearest( Vector2 position, Func<Vector2, bool> fits = null )
	{
		bool Fits( Vector2 at ) => IsOpen( at ) && fits?.Invoke( at ) != false;
		if ( Fits( position ) ) return position;

		int x = (int)MathF.Floor( position.X / MapFile.CellSize ), y = (int)MathF.Floor( position.Y / MapFile.CellSize );
		for ( int side = 1, left = 400; left > 0; side++ )
		{
			// Right and up on odd sides, left and down on even ones
			var way = side % 2 == 1 ? 1 : -1;
			for ( var i = 0; i < side * 2; i++, left-- )
			{
				if ( i < side ) x += way;
				else y += way;
				var at = new Vector2( x + 0.5f, y + 0.5f ) * MapFile.CellSize;
				if ( Fits( at ) ) return at;
			}
		}
		return null;
	}

	/// <summary>Points to go through, ending as near the goal as the unit can get. Empty if it can't move.</summary>
	public List<Vector2> Find( Vector2 start, Vector2 goal )
	{
		goal = Vector2.Clamp( goal, Vector2.Zero, new Vector2( width, height ) * MapFile.CellSize - Vector2.One );
		int first = Cell( start ), last = Cell( goal );
		if ( first < 0 ) return new();

		search++;
		var open = new PriorityQueue<int, float>();
		open.Enqueue( first, 0 );
		(cost[first], from[first], visit[first]) = (0, -1, search);
		int best = first;
		var nearest = Distance( first, last );

		while ( open.TryDequeue( out var cell, out var priority ) )
		{
			if ( priority > cost[cell] + Distance( cell, last ) + 0.01f ) continue;
			if ( Distance( cell, last ) < nearest ) (best, nearest) = (cell, Distance( cell, last ));
			if ( cell == last ) break;

			int x = cell % width, y = cell / width;
			for ( var dy = -1; dy <= 1; dy++ )
			{
				for ( var dx = -1; dx <= 1; dx++ )
				{
					if ( (dx == 0 && dy == 0) || !IsOpen( x + dx, y + dy ) ) continue;
					// Don't cut across a blocked corner
					if ( dx != 0 && dy != 0 && (!IsOpen( x + dx, y ) || !IsOpen( x, y + dy )) ) continue;

					var next = cell + dy * width + dx;
					var total = cost[cell] + (dx != 0 && dy != 0 ? 1.41421f : 1);
					if ( visit[next] == search && cost[next] <= total ) continue;
					(cost[next], from[next], visit[next]) = (total, cell, search);
					open.Enqueue( next, total + Distance( next, last ) );
				}
			}
		}

		var points = new List<Vector2>();
		for ( var cell = best; cell != -1; cell = from[cell] ) points.Add( Center( cell ) );
		points.Reverse();
		// A unit pushed up against a corner first goes back to the middle of its cell, which is always clear
		if ( points.Count > 1 && IsOpen( start ) && !IsClear( start, points[1] ) ) points.Insert( 0, start );
		else points[0] = start;
		if ( best == last ) points[^1] = goal;
		return Straighten( points );
	}

	/// <summary>Drops the points a unit can skip by going straight to a later one.</summary>
	List<Vector2> Straighten( List<Vector2> points )
	{
		var result = new List<Vector2>();
		var at = 0;
		while ( at < points.Count - 1 )
		{
			var next = at + 1;
			while ( next + 1 < points.Count && IsClear( points[at], points[next + 1] ) ) next++;
			result.Add( points[next] );
			at = next;
		}
		return result;
	}

	public bool IsClear( Vector2 a, Vector2 b )
	{
		// Checks a strip half a cell to each side, so the unit's sides stay off the cliff too
		var steps = (int)(Vector2.Distance( a, b ) / (MapFile.CellSize / 4)) + 1;
		var side = b == a ? Vector2.Zero : Vector2.Normalize( new Vector2( a.Y - b.Y, b.X - a.X ) ) * (MapFile.CellSize / 2);
		for ( var i = 1; i <= steps; i++ )
		{
			var point = Vector2.Lerp( a, b, i / (float)steps );
			if ( !IsOpen( point ) || !IsOpen( point + side ) || !IsOpen( point - side ) ) return false;
		}
		return true;
	}

	bool IsOpen( int x, int y ) => x >= 0 && y >= 0 && x < width && y < height && blocked[y * width + x] == 0;
	Vector2 Center( int cell ) => new Vector2( cell % width + 0.5f, cell / width + 0.5f ) * MapFile.CellSize;

	int Cell( Vector2 position )
	{
		int x = (int)MathF.Floor( position.X / MapFile.CellSize ), y = (int)MathF.Floor( position.Y / MapFile.CellSize );
		return x >= 0 && y >= 0 && x < width && y < height ? y * width + x : -1;
	}

	float Distance( int a, int b )
	{
		int dx = Math.Abs( a % width - b % width ), dy = Math.Abs( a / width - b / width );
		return MathF.Max( dx, dy ) + 0.41421f * MathF.Min( dx, dy );
	}
}