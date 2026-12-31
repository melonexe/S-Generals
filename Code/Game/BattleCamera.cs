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

/// <summary>
/// Looks at the battle from the original's slope and angle of view, and scrolls at its speed. How it eases, how far out it
/// goes and what the middle mouse button does are the README's intentional differences, so don't port those back.
/// </summary>
// shortcut: no scrolling by the screen's edge or by dragging the right button, add them with the original's mouse handling
public sealed class BattleCamera( GameRules rules, MapFile map )
{
	const float FieldOfView = 50, StepsPerSecond = 30, ZoomStep = 10, GroundProbe = 40, HighestStart = 120;
	const float ScrollAmount = 100, KeyboardFactor = 0.5f, ScrollPixels = 250;
	/// <summary>Roughly how long each movement takes to catch up. After three times this it is 95% there.</summary>
	const float ScrollSeconds = 0.08f, DragSeconds = 0.04f, ZoomSeconds = 0.1f, GroundSeconds = 0.25f;

	Vector2 center;
	float ground, offset, wanted;
	/// <summary>What the view shows now, on its way to what is wanted.</summary>
	float height, groundSeen, angle;
	/// <summary>How fast the keys move the view, and how far dragging still has to move and turn it.</summary>
	Vector2 scrolling, dragLeft;
	float turnLeft;
	Vector3 held;

	/// <summary>1 is the original's CameraHeight above the ground it started from.</summary>
	public float Zoom => (groundSeen + height) / offset;
	/// <summary>The spot in the middle of the screen.</summary>
	public Vector3 Focus => new( center.x, center.y, map.GroundAt( center.x, center.y ) );

	/// <summary>Starts at the original's furthest height, which is also where it goes back to.</summary>
	public void Begin( Vector2 at )
	{
		ground = MathF.Min( map.GroundAt( at.x, at.y ), HighestStart );
		offset = ground + rules.CameraHeight;
		height = wanted = rules.MaxCameraHeight;
		LookAt( at );
	}

	public void LookAt( Vector2 at )
	{
		center = at;
		groundSeen = HighestAround( at );
		dragLeft = default;
	}

	/// <summary>Takes hold of a point on the ground, for Drag to keep under the mouse.</summary>
	public void Hold( Vector3 point ) => held = point;

	public void Drag( CameraComponent camera, Vector2 mouse )
	{
		var ray = camera.ScreenPixelToRay( mouse );
		if ( ray.Forward.z >= 0 ) return;
		var under = ray.Position + ray.Forward * ((held.z - ray.Position.z) / ray.Forward.z);
		dragLeft = new Vector2( held.x - under.x, held.y - under.y );
	}

	/// <summary>Turns the view around the spot in the middle of the screen, in radians.</summary>
	public void Turn( float by ) => turnLeft += by;

	/// <summary>Goes back to the original's angle and height.</summary>
	public void Reset()
	{
		turnLeft = -MathF.IEEERemainder( angle, MathF.Tau );
		wanted = rules.MaxCameraHeight;
	}

	/// <summary>Pan is right and up, from -1 to 1. Wheel is positive to come closer. Furthest is how many times the original's furthest height it may go out to.</summary>
	public void Update( CameraComponent camera, Vector2 pan, float wheel, float furthest, float seconds )
	{
		// The furthest height takes as many turns of the wheel to reach as the original's
		var highest = rules.MaxCameraHeight * MathF.Max( furthest, 1 );
		var step = ZoomStep * (highest - rules.MinCameraHeight) / (rules.MaxCameraHeight - rules.MinCameraHeight);
		wanted = Math.Clamp( wanted - wheel * step, rules.MinCameraHeight, highest );
		height += (wanted - height) * Share( seconds, ZoomSeconds );

		var turned = turnLeft * Share( seconds, DragSeconds );
		(angle, turnLeft) = (angle + turned, turnLeft - turned);

		var slope = rules.CameraPitch.DegreeToRadian();
		var pixels = new Vector2( pan.x * rules.ScrollAcross, pan.y * rules.ScrollAlong ) * ScrollAmount * KeyboardFactor;
		// A distance on the screen becomes one on a plane a step in front of the camera
		var scale = ScrollPixels * 2 * MathF.Tan( FieldOfView.DegreeToRadian() / 2 ) / Screen.Width * StepsPerSecond;
		var speed = Turned( new Vector2( pixels.x, pixels.y * MathF.Sin( slope ) ) * scale );
		var catchUp = Share( seconds, ScrollSeconds );
		center += speed * seconds + (scrolling - speed) * ScrollSeconds * catchUp;
		scrolling += (speed - scrolling) * catchUp;

		var dragged = dragLeft * Share( seconds, DragSeconds );
		center += dragged;
		dragLeft -= dragged;

		groundSeen += (HighestAround( center ) - groundSeen) * Share( seconds, GroundSeconds );
		var above = groundSeen + height - ground;
		KeepInside( above, slope );
		var back = Turned( new Vector2( 0, -above / MathF.Tan( slope ) ) );
		camera.FieldOfView = FieldOfView;
		camera.WorldRotation = Rotation.From( rules.CameraPitch, 90 + angle.RadianToDegree(), 0 );
		camera.WorldPosition = new Vector3( center.x + back.x, center.y + back.y, ground + above );
	}

	/// <summary>How much of what is left to go happens in this time, the same whatever the frame rate.</summary>
	static float Share( float seconds, float catchUp ) => 1 - MathF.Exp( -seconds / catchUp );

	Vector2 Turned( Vector2 by )
	{
		var (sin, cos) = MathF.SinCos( angle );
		return new( by.x * cos - by.y * sin, by.x * sin + by.y * cos );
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
