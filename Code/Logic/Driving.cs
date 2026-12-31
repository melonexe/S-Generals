/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Locomotor.cpp, PhysicsUpdate.cpp, AIUpdate.cpp, AIPathfind.cpp and ActiveBody.cpp.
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
using SGenerals.Data;

namespace SGenerals.Logic;

// Inside the namespace, or s&box's own Vector2 would be used instead
using System.Numerics;

public sealed partial class Unit
{
	internal GameRules Rules;
	/// <summary>How far it moves in a step, sideways included.</summary>
	public Vector2 Velocity;
	public float Speed => Velocity.Length();

	/// <summary>Where the part of its path that it's on began.</summary>
	internal Vector2 PathFrom;
	/// <summary>Where it slides to after stopping, to stand exactly there.</summary>
	internal Vector2? Final;
	internal bool IsBraking, WasBraking, IsReversing;
	internal float BrakingFactor = 1;
	internal int CircleFrame;

	/// <summary>How badly hurt it is, which decides how it looks and how well it drives.</summary>
	public Damage Damage
	{
		get
		{
			var health = Health / Template.MaxHealth;
			return health > Rules.DamagedBelow ? Damage.None : health > Rules.ReallyDamagedBelow ? Damage.Damaged : health > 0 ? Damage.ReallyDamaged : Damage.Rubble;
		}
	}

	bool IsSlowed => Damage >= Rules.SlowedWhen;
	internal float TopSpeed => IsSlowed ? Locomotor.SpeedDamaged : Locomotor.Speed;
	internal float TurnRate => IsSlowed ? Locomotor.TurnRateDamaged : Locomotor.TurnRate;
	internal float Acceleration => IsSlowed ? Locomotor.AccelerationDamaged : Locomotor.Acceleration;

	/// <summary>
	/// Speed as the original measures it, negative when going backwards. It reads low for anyone not going straight along the map's axes,
	/// so everything is up to 1.4 times faster on a diagonal.
	/// </summary>
	internal float ForwardSpeed
	{
		get
		{
			var along = Velocity * Facing;
			return along.X + along.Y >= 0 ? along.Length() : -along.Length();
		}
	}
}

/// <summary>How units drive: legs turn on the spot, treads slow down to turn, and wheels need to roll and can back up.</summary>
// shortcut: hovering and climbing go by the rules for legs, and nobody wanders from side to side, add those with the units that do
public sealed partial class Battle
{
	const float SidewaysFriction = 0.15f, MaxBraking = 5, MinSlide = MapFile.CellSize / IniFile.FramesPerSecond;
	const float CircleDistance = 4 * MapFile.CellSize;
	const int CircleFrames = (int)(2.5f * IniFile.FramesPerSecond);

	static void SetPath( Unit unit, List<Vector2> path )
	{
		(unit.Path, unit.PathFrom, unit.Final) = (path, unit.Position, null);
	}

	/// <summary>Finds new ways for units that something was just built in front of.</summary>
	void Reroute()
	{
		foreach ( var unit in Units.Where( x => x.Alive && x.Path.Count > 0 && x.Exit is null && x.Inside is null ).ToArray() )
		{
			var from = unit.Position;
			foreach ( var next in unit.Path )
			{
				if ( !Paths.IsClear( from, next ) )
				{
					Go( unit, unit.Path[^1] );
					break;
				}
				from = next;
			}
		}
	}

	void Drive( Unit unit )
	{
		if ( unit.Locomotor is not { } locomotor || unit.Inside is not null ) return;
		if ( unit.Path.Count > 0 )
		{
			var (goal, left) = PointOnPath( unit );
			if ( left < locomotor.CloseEnough && Vector2.Distance( unit.Position, unit.Path[^1] ) <= 4 * MapFile.CellSize )
			{
				unit.Final = unit.Path[^1];
				unit.Path.Clear();
			}
			else
			{
				Steer( unit, goal, left, MathF.Min( unit.TopSpeed, unit.Duty?.Trail?.Speed ?? float.MaxValue ) );
				if ( Paths.IsOpen( unit.Position ) ) unit.Exit = null;
				return;
			}
		}

		(unit.Velocity, unit.IsBraking, unit.WasBraking) = (default, false, false);
		if ( unit.Final is not { } final ) return;
		var offset = final - unit.Position;
		if ( offset.LengthSquared() < 0.25f ) (unit.Position, unit.Final) = (final, null);
		else unit.Position += 2 * MinSlide * offset / MathF.Max( offset.Length(), 1 );
	}

	/// <summary>The point a unit steers for, and how far it still has to go. It heads for the next corner, or past it when it can cut it.</summary>
	(Vector2 Goal, float Left) PointOnPath( Unit unit )
	{
		var position = unit.Position;
		Vector2 NodeAt( int i ) => i == 0 ? unit.PathFrom : unit.Path[i - 1];
		float total = 0, travelled = 0, nearest = float.MaxValue;
		var close = 0;
		for ( var i = 0; i < unit.Path.Count; i++ )
		{
			var (a, b) = (NodeAt( i ), NodeAt( i + 1 ));
			var size = Vector2.Distance( a, b );
			var way = size > 0 ? (b - a) / size : Vector2.Zero;
			var reached = Vector2.Dot( way, position - a );
			if ( reached > size && i + 1 < unit.Path.Count )
			{
				total += size;
				continue;
			}
			reached = Math.Clamp( reached, 0, size );
			var distance = Vector2.DistanceSquared( position, a + way * reached );
			if ( distance < nearest ) (nearest, close, travelled) = (distance, i, total + reached);
			total += size;
		}

		var from = NodeAt( close );
		var next = NodeAt( close + 1 );
		var length = Vector2.Distance( from, next );
		var direction = length > 0 ? (next - from) / length : Vector2.Zero;
		var along = MathF.Max( 0, Vector2.Dot( direction, position - from ) );
		var aside = MathF.Sqrt( MathF.Max( 0, Vector2.DistanceSquared( position, from ) - along * along ) );
		var astray = MathF.Min( 1, aside / (3 * MapFile.CellSize) );

		Vector2? goal = null;
		if ( Paths.IsClear( position, next ) )
		{
			goal = next;
			var isVeryClose = length - along < 1;
			if ( (along > length * 0.5f || isVeryClose) && close + 2 <= unit.Path.Count )
			{
				var ahead = (next + NodeAt( close + 2 )) / 2;
				if ( isVeryClose || Paths.IsClear( position, ahead ) ) goal = ahead;
			}
		}
		else if ( astray > 0.5f )
		{
			var halfway = from + direction * (along + 0.5f * (length - along));
			if ( Paths.IsClear( position, halfway ) ) goal = halfway;
		}
		if ( goal is null )
		{
			along += (1 - astray) * (length - along);
			goal = along > length ? next : from + direction * along;
			var off = Vector2.Abs( position - goal.Value );
			if ( off.X < 1 && off.Y < 1 && close + 2 <= unit.Path.Count ) goal = NodeAt( close + 2 );
		}

		var left = total - travelled;
		var straight = Vector2.Distance( goal.Value, position );
		if ( straight > left && left > 1 ) left = straight;

		if ( close > 0 )
		{
			unit.PathFrom = from;
			unit.Path.RemoveRange( 0, close );
		}
		return (goal.Value, left);
	}

	/// <summary>One step towards a point. As in the original, only the path keeps a unit off buildings and cliffs, so it may clip a corner.</summary>
	void Steer( Unit unit, Vector2 goal, float left, float speed )
	{
		var braking = unit.Locomotor.Braking;
		var top = unit.TopSpeed;
		if ( left > MapFile.CellSize && left > top / braking * top / 2 ) (unit.IsBraking, unit.BrakingFactor) = (false, 1);

		var offset = goal - unit.Position;
		var distance = offset.Length();
		if ( distance > left )
		{
			if ( distance > 2 * left ) unit.IsBraking = true;
			left = distance;
		}

		var push = unit.Locomotor.Appearance switch
		{
			"TREADS" => DriveTreads( unit, goal, left, speed ),
			"FOUR_WHEELS" or "MOTORCYCLE" => DriveWheels( unit, goal, left, speed ),
			_ => WalkLegs( unit, goal, left, speed )
		};

		var wasBraking = unit.WasBraking;
		unit.WasBraking = unit.IsBraking;
		// Once it brakes it goes straight for the spot, however it is turned
		if ( wasBraking && distance > 0.001f ) unit.Position += offset / distance * MathF.Min( MathF.Max( MathF.Abs( unit.ForwardSpeed ), MinSlide ), distance );

		var facing = unit.Facing;
		var side = new Vector2( -facing.Y, facing.X );
		var velocity = unit.Velocity + facing * push - side * Vector2.Dot( unit.Velocity, side ) * Math.Clamp( SidewaysFriction + unit.Locomotor.ExtraFriction, 0.01f, 0.99f );
		unit.Velocity = new( MathF.Abs( velocity.X ) < 0.001f ? 0 : velocity.X, MathF.Abs( velocity.Y ) < 0.001f ? 0 : velocity.Y );
		if ( !unit.IsBraking ) unit.Position += unit.Velocity;
	}

	/// <summary>Changes speed by no more than it can.</summary>
	static float Push( float change, float acceleration, float braking ) => change > 0 ? MathF.Min( change, acceleration ) : MathF.Max( change, -braking );

	static float WalkLegs( Unit unit, Vector2 goal, float left, float speed )
	{
		var actual = unit.ForwardSpeed;
		var offset = goal - unit.Position;
		var bearing = MathF.Atan2( offset.Y, offset.X );
		var turn = AngleBetween( unit.Angle, bearing );
		TurnTo( unit, bearing );

		var locomotor = unit.Locomotor;
		var wanted = (1 - MathF.Min( 1, MathF.Abs( turn ) / (MathF.PI / 4) )) * speed;
		var excess = actual - locomotor.MinSpeed;
		if ( excess > 0 && left < excess * excess / locomotor.Braking * 0.5f * 1.05f ) wanted = locomotor.MinSpeed;
		return Push( wanted - actual, unit.Acceleration, locomotor.Braking );
	}

	static float DriveTreads( Unit unit, Vector2 goal, float left, float speed )
	{
		var braking = unit.Locomotor.Braking;
		var turn = MathF.Min( 1, MathF.Abs( Turn( unit, goal, unit.TurnRate ) ) / (MathF.PI / 4) );
		var wanted = (1 - turn) * speed;
		var actual = unit.ForwardSpeed;
		var stopping = actual / 1.5f * (actual / braking);
		if ( Vector2.Distance( unit.Position, goal ) < 2 * MapFile.CellSize && turn > 0.05f ) wanted = actual * 0.6f;

		if ( left < stopping && !unit.IsBraking ) (unit.IsBraking, unit.BrakingFactor) = (true, 1.1f);
		if ( left > MapFile.CellSize && left > 2 * stopping ) unit.IsBraking = false;
		if ( unit.IsBraking )
		{
			unit.BrakingFactor = MathF.Min( MaxBraking, stopping / left * (stopping / left) );
			wanted = Brake( actual, stopping, left, braking );
		}
		return Push( wanted - actual, unit.Acceleration, unit.BrakingFactor * braking );
	}

	static float Brake( float speed, float stopping, float left, float braking )
		=> stopping > left ? MathF.Max( 0, speed - braking ) : stopping > left * 0.75f ? MathF.Max( 0, speed - braking / 2 ) : speed;

	float DriveWheels( Unit unit, Vector2 goal, float left, float speed )
	{
		var locomotor = unit.Locomotor;
		var turnSpeed = MathF.Max( locomotor.MinTurnSpeed, unit.TopSpeed / 4 );
		var bearing = MathF.Atan2( goal.Y - unit.Position.Y, goal.X - unit.Position.X );
		var turn = AngleBetween( unit.Angle, bearing );
		var actual = unit.ForwardSpeed;

		// Backs up to somewhere close behind, and to turn round with a three point turn when it's further
		var isThreePoint = false;
		if ( actual == 0 ) unit.IsReversing = locomotor.CanReverse && MathF.Abs( turn ) > MathF.PI / 2;
		if ( unit.IsReversing )
		{
			if ( MathF.Abs( turn ) < MathF.PI / 2 ) unit.IsReversing = false;
			else
			{
				isThreePoint = left > 5 * unit.Template.MajorRadius;
				if ( !isThreePoint ) turn = AngleBetween( unit.Angle, AngleBetween( MathF.PI, bearing ) );
			}
		}

		if ( MathF.Abs( turn ) > MathF.PI / 20 ) speed = MathF.Min( speed, turnSpeed );
		var wanted = speed;
		if ( unit.IsReversing ) actual = -actual;
		var stopping = actual / 1.5f * (actual / locomotor.Braking + 1) + actual;

		if ( MathF.Abs( turn ) > MathF.PI / 12 )
		{
			// Turns on the spot when half a second of driving would take it off the ground it can use
			const int ahead = IniFile.FramesPerSecond / 2;
			var average = (wanted + actual) / 2;
			var angle = unit.Angle + MathF.Sign( turn ) * ahead * MathF.Min( 1, average / turnSpeed ) * unit.TurnRate / 4;
			var offset = new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) * ahead * average;
			if ( !Paths.IsGround( unit.Position + offset / 2 ) || !Paths.IsGround( unit.Position + offset ) )
			{
				Turn( unit, goal, unit.TurnRate );
				return 0;
			}
		}

		if ( left < MathF.Max( stopping, MapFile.CellSize ) && !unit.IsBraking ) unit.IsBraking = true;
		if ( left > MapFile.CellSize && left > 2 * stopping ) unit.IsBraking = false;
		// Going round and round near the spot
		if ( left > CircleDistance ) unit.CircleFrame = Frame + CircleFrames;
		else if ( unit.CircleFrame < Frame ) unit.IsBraking = true;
		if ( unit.IsBraking )
		{
			unit.BrakingFactor = 1;
			wanted = Brake( actual, stopping, left, locomotor.Braking );
		}

		var rate = MathF.Min( 1, MathF.Abs( actual / turnSpeed ) ) * unit.TurnRate;
		Turn( unit, unit.IsReversing && !isThreePoint ? 2 * unit.Position - goal : goal, rate );
		var push = Push( wanted - actual, unit.Acceleration, unit.BrakingFactor * locomotor.Braking );
		return unit.IsReversing ? -push : push;
	}

	static void TurnTo( Unit unit, float angle ) => Turn( unit, unit.Position + new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) * 1000, unit.TurnRate );

	/// <summary>Turns towards a point, around the spot on its body that the unit turns about. Returns how far it had to turn.</summary>
	static float Turn( Unit unit, Vector2 goal, float rate )
	{
		// Braking goes for the exact spot instead
		var pivot = unit.Position + (unit.IsBraking ? Vector2.Zero : unit.Facing * unit.Locomotor.TurnPivot * unit.Radius);
		var offset = goal - pivot;
		if ( pivot != unit.Position && MathF.Abs( offset.X ) < 0.1f && MathF.Abs( offset.Y ) < 0.1f ) return 0;

		var turn = AngleBetween( unit.Angle, MathF.Atan2( offset.Y, offset.X ) );
		var amount = Math.Clamp( turn, -rate, rate );
		unit.Angle = Normalize( unit.Angle + amount );
		if ( pivot != unit.Position ) unit.Position = Vector2.Transform( unit.Position, Matrix3x2.CreateRotation( amount, pivot ) );
		return turn;
	}
}
