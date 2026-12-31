/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Radar.cpp, W3DRadar.cpp, ControlBar.cpp and WorldHeightMap.cpp.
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
using SGenerals.Logic;

namespace SGenerals;

/// <summary>The map at the left of the command bar, and the warnings that come with it.</summary>
// shortcut: no water, bridges or fog of war on it, add each with the thing itself
sealed class Radar( GameFiles files, Battle battle, BattleSounds sounds, BattleGame game )
{
	const int Cells = 128, BlipFrames = 6, EventFrames = 4 * IniFile.FramesPerSecond, FadeFrames = IniFile.FramesPerSecond / 2, SmallestEvent = 6;
	const int FramesBetweenWarnings = 10 * IniFile.FramesPerSecond, GlowFrames = 150, GlowTurn = 15;
	const float ShrinkFrames = 1.5f * IniFile.FramesPerSecond, HowDark = 0.6f;
	static readonly string[] priorities = ["STRUCTURE", "UNIT", "LOCAL_UNIT_ONLY"];

	readonly record struct Event( Vector2 Cell, int Frame, Color First, Color Second );
	readonly List<Event> events = new();
	readonly Color32[] blips = new Color32[Cells * Cells];
	Texture ground, overlay;
	int blipFrame = -BlipFrames, attackFrame = -FramesBetweenWarnings;
	float averageHeight;

	public bool IsOn { get; private set; }

	/// <summary>The warning light flashes for a while after an attack.</summary>
	public bool IsGlowing => battle.Frame - attackFrame is var since and < GlowFrames && since / GlowTurn % 2 == 0;

	Vector2 MapSize => new Vector2( files.Map.PlayWidth, files.Map.PlayHeight ) * MapFile.CellSize;

	/// <summary>Notices the radar coming on or going off, with its sound.</summary>
	public void Update()
	{
		var isOn = battle.HasRadar( BattleGame.Player );
		if ( isOn != IsOn ) PlayCommon( isOn ? "RadarNotifyOnlineSound" : "RadarNotifyOfflineSound" );
		IsOn = isOn;
		events.RemoveAll( x => battle.Frame - x.Frame >= EventFrames );
	}

	void PlayCommon( string sound ) => sounds.Play( files.CommonSounds.GetValueOrDefault( sound ), BattleGame.Player, Vector3.Zero );

	public void ShowBuilt( Unit building ) => events.Add( new( CellAt( building.Position ), battle.Frame, Color.FromBytes( 128, 128, 255 ), Color.FromBytes( 128, 255, 255 ) ) );
	public void ShowUpgrade( Unit building ) => events.Add( new( CellAt( building.Position ), battle.Frame, Color.FromBytes( 128, 0, 64 ), Color.FromBytes( 255, 185, 220 ) ) );

	/// <summary>Tells the player about an attack, at most every ten seconds. Works without a radar too.</summary>
	public void Warn( Unit unit )
	{
		// The original means to allow another warning far enough away, but its sum always comes out as near
		if ( PriorityOf( unit ) is null || battle.Frame - attackFrame < FramesBetweenWarnings ) return;
		attackFrame = battle.Frame;
		events.Add( new( CellAt( unit.Position ), battle.Frame, Color.FromBytes( 255, 0, 0 ), Color.FromBytes( 255, 128, 128 ) ) );

		var kinds = unit.Template.KindOf;
		var isMobile = kinds.Contains( "INFANTRY" ) || kinds.Contains( "VEHICLE" );
		var isTruck = isMobile && kinds.Contains( "HARVESTER" );
		game.Tell( files.Words( isTruck ? "RADAR:HarvesterUnderAttack" : isMobile ? "RADAR:UnitUnderAttack" : unit.IsStructure && kinds.Contains( "MP_COUNT_FOR_VICTORY" ) ? "RADAR:StructureUnderAttack" : "RADAR:UnderAttack" ) );
		PlayCommon( isTruck ? "RadarNotifyHarvesterUnderAttackSound" : "RadarNotifyStructureUnderAttackSound" );
	}

	/// <summary>Null for what the radar doesn't show. Higher is drawn later.</summary>
	static int? PriorityOf( Unit unit )
	{
		var priority = unit.Template.RadarPriority == "INVALID" && unit.Template.KindOf.Contains( "CAPTURABLE" ) ? "STRUCTURE" : unit.Template.RadarPriority;
		if ( priority == "LOCAL_UNIT_ONLY" && unit.Team != BattleGame.Player ) return null;
		return Array.IndexOf( priorities, priority ) is var at and >= 0 ? at : null;
	}

	Vector2 CellAt( Vector2 position ) => new( MathF.Truncate( position.x / MapSize.x * Cells ), MathF.Truncate( position.y / MapSize.y * Cells ) );

	/// <summary>Where the map goes in the window, keeping its shape.</summary>
	Rect MapArea( Rect window )
	{
		var scale = MathF.Min( window.Width / MapSize.x, window.Height / MapSize.y );
		var gap = new Vector2( MathF.Floor( (window.Width - MapSize.x * scale) / 2 ), MathF.Floor( (window.Height - MapSize.y * scale) / 2 ) );
		return new Rect( window.Position + gap, window.Size - gap * 2 );
	}

	/// <summary>The place on the ground under the mouse, or null when there's no map there.</summary>
	public Vector2? PlaceAt( Rect window, Vector2 mouse )
	{
		var area = MapArea( window );
		if ( !IsOn || !area.IsInside( mouse ) ) return null;
		return new Vector2( (mouse.x - area.Left) / area.Width, (area.Bottom - mouse.y) / area.Height ) * MapSize;
	}

	public void Draw( Painter ui, Rect window, CameraComponent camera, float viewHeight )
	{
		if ( !IsOn ) return;
		var area = MapArea( window );
		using var scope = ui.Scope();
		ui.Clip( window );

		ui.Fill = Color.Black;
		ui.Rect( window );
		ui.Fill = Color.FromBytes( 50, 50, 50 );
		if ( area.Height < window.Height )
		{
			ui.Rect( new Rect( window.Left, area.Top - 1, window.Width, 1 ) );
			ui.Rect( new Rect( window.Left, area.Bottom, window.Width, 1 ) );
		}
		else
		{
			ui.Rect( new Rect( area.Left - 1, window.Top, 1, window.Height ) );
			ui.Rect( new Rect( area.Right, window.Top, 1, window.Height ) );
		}

		ground ??= PaintGround();
		ui.Texture( ground, area );
		if ( overlay is null || battle.Frame - blipFrame >= BlipFrames ) PaintBlips();
		ui.Texture( overlay, area );

		if ( files.Picture( "HeroReticle" ) is { } reticle )
			foreach ( var hero in battle.Units.Where( x => x.Alive && x.Team == BattleGame.Player && x.Template.KindOf.Contains( "HERO" ) ) )
				ui.Texture( reticle, new Rect( PixelAt( area, CellAt( hero.Position ) ) - new Vector2( MathF.Floor( reticle.Width / 2 ) - 1, MathF.Floor( reticle.Height / 2 ) ), reticle.Size ) );

		foreach ( var item in events ) DrawEvent( ui, area, item );
		DrawView( ui, area, camera, viewHeight );
	}

	static Vector2 PixelAt( Rect area, Vector2 cell )
		=> new( area.Left + MathF.Truncate( cell.x * area.Width / Cells ), area.Top + MathF.Truncate( (Cells - 1 - cell.y) * area.Height / Cells ) );

	static void DrawLine( Painter ui, Vector2 from, Vector2 to, Color start, Color end )
	{
		if ( from == to ) return;
		ui.Stroke = Stroke.Solid( start == end ? start : Fill.LinearGradient( from, to, start, end ), 1 );
		ui.Line( from + 0.5f, to + 0.5f );
	}

	/// <summary>What the camera sees of the ground, at the map's average height.</summary>
	void DrawView( Painter ui, Rect area, CameraComponent camera, float viewHeight )
	{
		var corners = new Vector2[4];
		foreach ( var (corner, i) in new[] { new Vector2( 0, 0 ), new( Screen.Width, 0 ), new( Screen.Width, viewHeight ), new( 0, viewHeight ) }.Select( ( x, i ) => (x, i) ) )
		{
			var ray = camera.ScreenPixelToRay( corner );
			if ( ray.Forward.z >= 0 ) return;
			var at = ray.Position + ray.Forward * ((averageHeight - ray.Position.z) / ray.Forward.z);
			corners[i] = PixelAt( area, CellAt( new Vector2( at.x, at.y ) ) );
		}
		Color top = Color.FromBytes( 225, 225, 0 ), bottom = Color.FromBytes( 158, 158, 0 );
		DrawLine( ui, corners[0], corners[1], top, top );
		DrawLine( ui, corners[1], corners[2], top, bottom );
		DrawLine( ui, corners[2], corners[3], bottom, bottom );
		DrawLine( ui, corners[3], corners[0], bottom, top );
	}

	/// <summary>A triangle that spins as it shrinks, then fades away.</summary>
	void DrawEvent( Painter ui, Rect area, Event item )
	{
		var age = battle.Frame - item.Frame;
		var size = MathF.Max( MathF.Truncate( area.Width / 2 * (1 - age / ShrinkFrames) ), SmallestEvent );
		var fade = MathF.Min( 1, (EventFrames - age) / (float)FadeFrames );
		var points = Enumerable.Range( 0, 3 ).Select( i => i * MathF.Tau / 3 - MathF.Tau * age / ShrinkFrames )
			.Select( x => PixelAt( area, new Vector2( MathF.Truncate( item.Cell.x + MathF.Cos( x ) * size ), MathF.Truncate( item.Cell.y + MathF.Sin( x ) * size ) ) ) ).ToArray();
		using var scope = ui.Scope();
		ui.Clip( area );
		for ( var i = 0; i < 3; i++ ) DrawLine( ui, points[i], points[(i + 1) % 3], item.First.WithAlpha( fade ), item.Second.WithAlpha( fade ) );
	}

	void PaintBlips()
	{
		blipFrame = battle.Frame;
		Array.Clear( blips );
		// The player's own go on top
		foreach ( var unit in battle.Units.Where( x => x.Alive && x.Inside is null && PriorityOf( x ) is not null ).OrderBy( x => x.Team == BattleGame.Player ).ThenBy( PriorityOf ) )
		{
			Color32 color = unit.Team == 0 ? Color.White : game.TeamColor( unit.Team );
			var cell = CellAt( unit.Position );
			for ( var i = 0; i < 4; i++ )
			{
				int x = (int)cell.x + i % 2, y = (int)cell.y + i / 2;
				if ( x is >= 0 and < Cells && y is >= 0 and < Cells ) blips[(Cells - 1 - y) * Cells + x] = color;
			}
		}
		overlay ??= Texture.Create( Cells, Cells ).WithDynamicUsage().Finish();
		overlay.Update( blips, 0, 0, Cells, Cells );
	}

	/// <summary>The ground's own colors, darker the lower it is.</summary>
	Texture PaintGround()
	{
		var map = files.Map;
		var tiles = TileColors();
		float low = map.Heights.Min() * MapFile.HeightScale, high = map.Heights.Max() * MapFile.HeightScale;
		var colors = new Vector3[Cells, Cells];
		for ( var y = 0; y < Cells; y++ )
		{
			for ( var x = 0; x < Cells; x++ )
			{
				var place = new Vector2( x, y ) / Cells * MapSize;
				var height = map.GroundAt( place.x, place.y );
				averageHeight += height / (Cells * Cells);
				var cell = Math.Clamp( (int)(place.y / MapFile.CellSize) + map.Border, 0, map.Height - 1 ) * map.Width + Math.Clamp( (int)(place.x / MapFile.CellSize) + map.Border, 0, map.Width - 1 );
				colors[x, y] = tiles.GetValueOrDefault( map.Tiles[cell] >> 2 ) * (1 - HowDark * (high - height) / MathF.Max( high - low, 0.1f ));
			}
		}

		// Each point is the average of itself and those around it
		var pixels = new byte[Cells * Cells * 4];
		for ( var y = 0; y < Cells; y++ )
		{
			for ( var x = 0; x < Cells; x++ )
			{
				var sum = Vector3.Zero;
				var count = 0;
				for ( var j = Math.Max( y - 1, 0 ); j <= Math.Min( y + 1, Cells - 1 ); j++ )
					for ( var i = Math.Max( x - 1, 0 ); i <= Math.Min( x + 1, Cells - 1 ); i++, count++ ) sum += colors[i, j];
				var at = ((Cells - 1 - y) * Cells + x) * 4;
				(pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = ((byte)(sum.x / count), (byte)(sum.y / count), (byte)(sum.z / count), 255);
			}
		}
		return Texture.Create( Cells, Cells ).WithData( pixels ).Finish();
	}

	/// <summary>The average color of each tile, from 0 to 255.</summary>
	Dictionary<int, Vector3> TileColors()
	{
		var colors = new Dictionary<int, Vector3>();
		foreach ( var set in files.Map.TileSets )
		{
			if ( files.TerrainTexture( set.Name ) is not { } texture ) continue;
			var pixels = texture.GetPixels();
			var size = texture.Width / set.Width;
			for ( var tile = 0; tile < set.Count; tile++ )
			{
				// Tiles count up from the bottom left
				int left = tile % set.Width * size, top = texture.Height - (tile / set.Width + 1) * size;
				if ( top < 0 ) break;
				var sum = Vector3.Zero;
				for ( var i = 0; i < size * size; i++ )
				{
					var pixel = pixels[(top + i / size) * texture.Width + left + i % size];
					sum += new Vector3( pixel.r, pixel.g, pixel.b );
				}
				colors[set.FirstTile + tile] = sum / (size * size);
			}
		}
		return colors;
	}
}
