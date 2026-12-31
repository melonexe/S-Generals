/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from AI.cpp, AIUpdate.cpp, AIStates.cpp, AIGuard.cpp and AIGroup.cpp.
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

/// <summary>How eager a unit is to fight. Scripts use these numbers.</summary>
public enum Attitude { Sleep = -2, Passive, Normal, Alert, Aggressive }

public sealed partial class Unit
{
	/// <summary>The computer player's team it's in, null for a person's units.</summary>
	public Squad Squad;
	public Attitude Attitude;
	/// <summary>How much it wants to attack each kind of thing, by name. Everything else counts as 1, and null means the nearest will do.</summary>
	public Dictionary<string, int> Priorities;

	internal Duty Duty;
	internal Unit Attacker;
	internal int HurtFrame = -1;

	/// <summary>With nothing to do. Shooting at whatever comes by from where it stands doesn't count.</summary>
	public bool IsIdle => Path.Count == 0 && !Chase && Advance is null && Work is null && !Hauling && Entering is null && Clearing is null && Duty is null;
}

/// <summary>An order that goes on until it's done or replaced.</summary>
sealed class Duty
{
	public enum Kinds { Hunt, Guard, Follow }
	public enum GuardStates { Return, Idle, Inner, Outer, Aggressor }

	public Kinds Kind;
	/// <summary>What to guard, or where to hunt. Null to hunt everywhere.</summary>
	public MapFile.Area Area;
	public GuardStates State;
	public int NextScan, GiveUp, Since;
	public Trail Trail;
	/// <summary>Which of the trail's points it's on its way to, and how far from it on the first one.</summary>
	public int Leg = -1;
	public Vector2 Offset;
}

/// <summary>Units going along a map's path together.</summary>
sealed class Trail
{
	public List<Unit> Units;
	/// <summary>Null at the end of the path.</summary>
	public MapFile.Waypoint Goal;
	public int Leg;
	public float Speed;
}

/// <summary>Orders that the computer player's scripts give: hunting, guarding an area and following a path.</summary>
// shortcut: a guard always looks around its area, the original only does when something has just come in or gone out, which hardly ever makes a difference
public sealed partial class Battle
{
	/// <summary>Set by a computer player.</summary>
	internal AiRules AiRules = new();

	/// <summary>Moves a unit, which fights on the way if it's eager enough.</summary>
	void Send( Unit unit, Vector2 goal )
	{
		if ( unit.Attitude >= Attitude.Alert ) AttackMove( unit, goal );
		else Move( unit, goal );
	}

	/// <summary>Attacks whatever it can find until there is nothing left, on the whole map or in one area.</summary>
	internal void Hunt( Unit unit, MapFile.Area area = null )
	{
		if ( unit.Locomotor is null || unit.Inside is not null ) return;
		Stop( unit );
		unit.Duty = new Duty { Kind = Duty.Kinds.Hunt, Area = area, NextScan = Frame + random.Next( IniFile.FramesPerSecond + 1 ) };
	}

	internal void Guard( Unit unit, MapFile.Area area )
	{
		if ( unit.Locomotor is null || unit.Inside is not null ) return;
		Stop( unit );
		unit.Duty = new Duty { Kind = Duty.Kinds.Guard, Area = area, Since = Frame };
		ReturnToGuard( unit, unit.Duty );
	}

	/// <summary>Follows a path from one of its points, all together or each by itself.</summary>
	internal void Follow( IEnumerable<Unit> units, MapFile.Waypoint start, bool together )
	{
		var group = units.Where( x => x.Locomotor is not null && x.Inside is null ).ToList();
		if ( group.Count == 0 ) return;
		var center = group.Aggregate( Vector2.Zero, ( sum, x ) => sum + x.Position ) / group.Count;
		var shared = new Trail { Units = group, Goal = start, Speed = group.Min( x => x.Locomotor.Speed ) };
		foreach ( var unit in group )
		{
			Stop( unit );
			unit.Duty = new Duty { Kind = Duty.Kinds.Follow, Trail = together ? shared : new Trail { Units = [unit], Goal = start, Speed = unit.Locomotor.Speed }, Offset = unit.Position - center };
		}
	}

	void DoDuty( Unit unit )
	{
		if ( unit.Duty is not { } duty ) return;
		if ( duty.Kind == Duty.Kinds.Hunt ) DoHunt( unit, duty );
		else if ( duty.Kind == Duty.Kinds.Guard ) DoGuard( unit, duty );
		else DoFollow( unit, duty );
	}

	/// <summary>Goes after a target without dropping the order it's part of.</summary>
	static void Engage( Unit unit, Unit target ) => (unit.Target, unit.Chase, unit.NextPathFrame) = (target, true, 0);

	static void Disengage( Unit unit )
	{
		(unit.Target, unit.Chase) = (null, false);
		unit.Path.Clear();
	}

	/// <summary>The target its team shares, if it has one that this unit can hurt.</summary>
	Unit SharedTarget( Unit unit ) => unit.Squad is { SharesTarget: true, Target: { Alive: true, Inside: null } target } && BestGun( unit, target ) is not null ? target : null;

	void DoHunt( Unit unit, Duty duty )
	{
		if ( Frame < duty.NextScan ) return;
		duty.NextScan = Frame + IniFile.FramesPerSecond;

		var shared = SharedTarget( unit );
		var victim = shared is not null && unit.Priorities is null ? shared
			: FindEnemy( unit, unit.Position, float.MaxValue, duty.Area );
		if ( shared is not null && unit.Priorities is not null && (victim is null || PriorityOf( unit, shared ) >= PriorityOf( unit, victim )) ) victim = shared;
		if ( unit.Squad is { SharesTarget: true } squad ) squad.Aim( victim );

		if ( unit.Target is not null ) return;
		if ( victim is null ) unit.Duty = null;
		else Engage( unit, victim );
	}

	/// <summary>Joins in with what another unit of its squad is doing.</summary>
	internal void Catch( Unit unit, Unit other )
	{
		if ( unit.Locomotor is null || unit.Inside is not null ) return;
		if ( other.IsIdle ) Send( unit, other.Position );
		else if ( other.Duty is { Kind: Duty.Kinds.Hunt } hunt ) Hunt( unit, hunt.Area );
		else if ( other.Duty is { Kind: Duty.Kinds.Guard } guard ) Guard( unit, guard.Area );
		else if ( other.Duty?.Trail is { Goal: { } goal } ) Follow( [unit], goal, false );
		else if ( other is { Chase: true, Target: { } target } ) Attack( unit, target );
		else Send( unit, other.Advance ?? other.Path.LastOrDefault( other.Position ) );
	}

	// ---- Guarding

	static float SightFor( Unit unit, AiRules rules ) => unit.Attitude switch
	{
		Attitude.Aggressive => rules.AggressiveSight,
		Attitude.Alert => rules.AlertSight,
		Attitude.Sleep => 0,
		_ => 1
	};
	float GuardRange( Unit unit ) => unit.Template.VisionRange * AiRules.GuardInner * SightFor( unit, AiRules );

	void ReturnToGuard( Unit unit, Duty duty )
	{
		Disengage( unit );
		(duty.State, duty.NextScan) = (Duty.GuardStates.Return, Frame + random.Next( AiRules.GuardReturnLook + 1 ));
		Go( unit, FreeSpot( unit, Middle( duty.Area ), Others( unit ) ) );
	}

	static Vector2 Middle( MapFile.Area area ) => new( area.Center.X, area.Center.Y );

	/// <summary>Where the other units are, or are going.</summary>
	List<(Vector2 Position, float Radius)> Others( Unit unit ) => Units.Where( x => x.Alive && x != unit && x.Locomotor is not null && x.Inside is null )
		.Select( x => (x.Path.LastOrDefault( x.Position ), x.Radius) ).ToList();

	/// <summary>Someone inside the area to attack.</summary>
	Unit Intruder( Unit unit, Duty duty ) => SharedTarget( unit ) ?? FindEnemy( unit, Middle( duty.Area ), duty.Area.Radius, duty.Area );

	void DoGuard( Unit unit, Duty duty )
	{
		var middle = Middle( duty.Area );
		if ( duty.State is Duty.GuardStates.Return or Duty.GuardStates.Idle or Duty.GuardStates.Inner && unit.HurtFrame > duty.Since )
		{
			duty.Since = Frame;
			if ( unit.Attacker is { Alive: true, Inside: null } attacker && IsEnemy( unit, attacker ) && BestGun( unit, attacker ) is not null )
			{
				(duty.State, duty.GiveUp) = (Duty.GuardStates.Aggressor, Frame + AiRules.GuardChase);
				Engage( unit, attacker );
				return;
			}
		}

		switch ( duty.State )
		{
			case Duty.GuardStates.Return or Duty.GuardStates.Idle:
				if ( Frame >= duty.NextScan )
				{
					duty.NextScan = Frame + (duty.State == Duty.GuardStates.Return ? AiRules.GuardReturnLook : AiRules.GuardLook);
					if ( Intruder( unit, duty ) is { } intruder )
					{
						duty.State = Duty.GuardStates.Inner;
						Engage( unit, intruder );
						return;
					}
				}
				if ( duty.State == Duty.GuardStates.Return && unit.Path.Count == 0 ) (duty.State, duty.NextScan) = (Duty.GuardStates.Idle, Frame + random.Next( AiRules.GuardLook + 1 ));
				break;

			case Duty.GuardStates.Inner:
				if ( unit.Target is { } inner && Vector2.Distance( inner.Position, middle ) <= GuardRange( unit ) ) return;
				unit.Squad?.Aim( null );
				LookFurther( unit, duty );
				break;

			case Duty.GuardStates.Outer:
				if ( unit.Target is not { } outer || Frame >= duty.GiveUp ) ReturnToGuard( unit, duty );
				else if ( Vector2.Distance( outer.Position, middle ) <= GuardRange( unit ) ) duty.GiveUp = Frame + AiRules.GuardChase;
				break;

			case Duty.GuardStates.Aggressor:
				if ( unit.Target is { } aggressor && Frame < duty.GiveUp && Vector2.Distance( aggressor.Position, middle ) <= GuardRange( unit ) ) return;
				if ( Intruder( unit, duty ) is { } next )
				{
					duty.State = Duty.GuardStates.Inner;
					Engage( unit, next );
				}
				else LookFurther( unit, duty );
				break;
		}
	}

	/// <summary>Nobody is left inside, so chases someone just outside for a while.</summary>
	void LookFurther( Unit unit, Duty duty )
	{
		var range = MathF.Max( unit.Template.VisionRange * AiRules.GuardOuter * SightFor( unit, AiRules ), duty.Area.Radius );
		if ( FindEnemy( unit, Middle( duty.Area ), range ) is not { } target )
		{
			ReturnToGuard( unit, duty );
			return;
		}
		(duty.State, duty.GiveUp) = (Duty.GuardStates.Outer, Frame + AiRules.GuardChase);
		Engage( unit, target );
	}

	// ---- Paths

	void DoFollow( Unit unit, Duty duty )
	{
		var trail = duty.Trail;
		if ( trail.Goal is not { } waypoint )
		{
			Stop( unit );
			return;
		}

		var goal = new Vector2( waypoint.X, waypoint.Y ) + (trail.Leg == 0 ? duty.Offset : Vector2.Zero);
		goal = Vector2.Clamp( goal, new Vector2( MapFile.CellSize ), Paths.Size - new Vector2( MapFile.CellSize ) );
		if ( duty.Leg != trail.Leg )
		{
			duty.Leg = trail.Leg;
			if ( unit.Attitude >= Attitude.Alert ) unit.Advance = goal;
			if ( !unit.Chase ) Go( unit, goal );
			return;
		}

		trail.Units.RemoveAll( x => !x.Alive || x.Duty?.Trail != trail );
		var center = trail.Units.Aggregate( Vector2.Zero, ( sum, x ) => sum + x.Position ) / trail.Units.Count;
		var isThere = unit.Path.Count == 0 && unit.Advance is null && !unit.Chase;
		if ( !isThere && Vector2.Distance( center, new( waypoint.X, waypoint.Y ) ) > trail.Units.Count * AiRules.GroupSlack ) return;

		// The original may pick the way it came from as well
		trail.Goal = waypoint.Next.Count == 0 ? null : waypoint.Next[random.Next( waypoint.Next.Count )];
		trail.Leg++;
	}

	// ---- Choosing

	bool IsEnemy( Unit unit, Unit other ) => unit.Team != 0 && other.Team != 0 && other.Team != unit.Team;

	/// <summary>How much a unit wants to attack something, taking the most wanted of those inside.</summary>
	static int PriorityOf( Unit unit, Unit target )
	{
		var priority = unit.Priorities?.GetValueOrDefault( target.Template.Name, 1 ) ?? 1;
		foreach ( var soldier in target.Garrison ) priority = Math.Max( priority, PriorityOf( unit, soldier ) );
		return priority;
	}

	/// <summary>The enemy a unit would most like to attack: the nearest, or else what its priorities say, less for every bit further away.</summary>
	Unit FindEnemy( Unit unit, Vector2 from, float range, MapFile.Area inside = null )
	{
		var near = Units.Where( x => x.Alive && x.Inside is null && IsEnemy( unit, x ) && inside?.Contains( x.Position.X, x.Position.Y ) != false )
			.Select( x => (Unit: x, Distance: from == unit.Position ? Gap( unit, x ) : MathF.Max( 0, Vector2.Distance( from, x.Position ) - x.Radius )) )
			.Where( x => x.Distance <= range && BestGun( unit, x.Unit ) is not null ).OrderBy( x => x.Distance );
		return Preferred( unit, near );
	}

	/// <summary>Out of enemies sorted by distance.</summary>
	Unit Preferred( Unit unit, IEnumerable<(Unit Unit, float Distance)> near )
	{
		if ( unit.Priorities is null ) return near.FirstOrDefault().Unit;
		Unit best = null;
		int most = 0, mostWanted = 0;
		foreach ( var (target, distance) in near )
		{
			var wanted = PriorityOf( unit, target );
			if ( wanted == 0 ) continue;
			var priority = Math.Max( 1, wanted - (int)(distance / AiRules.PriorityDistance) );
			if ( priority > most || (priority == most && wanted > mostWanted) ) (best, most, mostWanted) = (target, priority, wanted);
		}
		return best;
	}
}
