/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from View.cpp, W3DView.cpp and LookAtXlat.cpp.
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
using Sandbox;
using SGenerals.Data;

namespace SGenerals;

/// <summary>Looks at the battle from the original's height, slope and angle of view, and scrolls and zooms at its speed.</summary>
// shortcut: no turning the view, and no scrolling by the screen's edge or by dragging the right button, add them with the original's mouse handling
public sealed class BattleCamera( GameRules rules, MapFile map )
{
	const float FieldOfView = 50, StepsPerSecond = 30, ZoomStep = 10, GroundProbe = 40, HighestStart = 120;
	const float ScrollAmount = 100, KeyboardFactor = 0.5f, ScrollPixels = 250;

	Vector2 center;
	float ground, offset, wanted, sinceStep;

	/// <summary>1 is the original's CameraHeight above the ground it started from.</summary>
	public float Zoom { get; private set; } = 1;
	/// <summary>The spot in the middle of the screen.</summary>
	public Vector3 Focus => new( center.x, center.y, map.GroundAt( center.x, center.y ) );

	/// <summary>Starts at the furthest the view goes out.</summary>
	public void Begin( Vector2 at )
	{
		center = at;
		ground = MathF.Min( map.GroundAt( at.x, at.y ), HighestStart );
		offset = ground + rules.CameraHeight;
		wanted = rules.MaxCameraHeight;
		Zoom = (HighestAround( at ) + wanted) / offset;
	}

	public void LookAt( Vector2 at ) => center = at;

	/// <summary>Pan is right and up, from -1 to 1. Wheel is positive to come closer.</summary>
	public void Update( CameraComponent camera, Vector2 pan, float wheel, float seconds )
	{
		wanted = Math.Clamp( wanted - wheel * ZoomStep, rules.MinCameraHeight, rules.MaxCameraHeight );

		var slope = rules.CameraPitch.DegreeToRadian();
		var pixels = new Vector2( pan.x * rules.ScrollAcross, pan.y * rules.ScrollAlong ) * ScrollAmount * KeyboardFactor;
		// A distance on the screen becomes one on a plane a step in front of the camera
		var scale = ScrollPixels * 2 * MathF.Tan( FieldOfView.DegreeToRadian() / 2 ) / Screen.Width * StepsPerSecond * seconds;
		center += new Vector2( pixels.x, pixels.y * MathF.Sin( slope ) ) * scale;

		// While it scrolls the height only follows the ground if the view would get too close to it
		var isLow = offset * Zoom - HighestAround( center ) < rules.MinCameraHeight;
		for ( sinceStep += seconds * StepsPerSecond; sinceStep >= 1; sinceStep-- )
			if ( pixels.Length < rules.ScrollCutoff || isLow ) Zoom += ((HighestAround( center ) + wanted) / offset - Zoom) * rules.CameraAdjustSpeed;

		var height = offset * Zoom - ground;
		KeepInside( height, slope );
		camera.FieldOfView = FieldOfView;
		camera.WorldRotation = Rotation.From( rules.CameraPitch, 90, 0 );
		camera.WorldPosition = new Vector3( center.x, center.y - height / MathF.Tan( slope ), ground + height );
	}

	/// <summary>Keeps the view as far from the map's edges as its middle is from its bottom.</summary>
	void KeepInside( float height, float slope )
	{
		var halfUp = MathF.Atan( MathF.Tan( FieldOfView.DegreeToRadian() / 2 ) * Screen.Height / Screen.Width * 0.9f );
		var margin = height / MathF.Tan( slope ) - height / MathF.Tan( slope + halfUp );
		float Clamp( float at, float size ) => size <= margin * 2 ? size / 2 : Math.Clamp( at, margin, size - margin );
		center.x = Clamp( center.x, (map.Width - 1 - 2 * map.Border) * MapFile.CellSize );
		center.y = Clamp( center.y, (map.Height - 1 - 2 * map.Border) * MapFile.CellSize );
	}

	float HighestAround( Vector2 at )
	{
		var highest = map.GroundAt( at.x, at.y );
		foreach ( var x in new[] { -GroundProbe, GroundProbe } )
			foreach ( var y in new[] { -GroundProbe, GroundProbe } ) highest = MathF.Max( highest, map.GroundAt( at.x + x, at.y + y ) );
		return highest;
	}
}
