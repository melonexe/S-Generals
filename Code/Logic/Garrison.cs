/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from GarrisonContain.cpp, OpenContain.cpp, ActionManager.cpp and Player.cpp.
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
	/// <summary>The building it's inside, and the one it's walking to so it can go in.</summary>
	public Unit Inside, Entering;
	/// <summary>Who is inside, first in first.</summary>
	public readonly List<Unit> Garrison = new();
	internal int TeamWhenEmpty;
	/// <summary>True for a building that has stopped because its side is short of power.</summary>
	public bool IsUnpowered;
}

/// <summary>Soldiers inside buildings, and buildings that stop without power.</summary>
// shortcut: soldiers shoot from the edge of the building, the original gives each a place at a window
public sealed partial class Battle
{
	const float EnterReach = MapFile.CellSize * 1.5f;

	/// <summary>Soldier, building.</summary>
	public event Action<Unit, Unit> Entered, Left;
	/// <summary>A building stopped or started again.</summary>
	public event Action<Unit> PowerChanged;

	/// <summary>Soldiers can go into their own side's buildings and into empty ones that belong to nobody.</summary>
	public static bool CanEnter( Unit unit, Unit building ) => unit.IsReady && unit.Inside is null && building.IsReady
		&& building.Garrison.Count < building.Template.GarrisonMax && (building.Team == unit.Team || building.Team == 0)
		&& unit.Template.KindOf.Contains( "INFANTRY" ) && !unit.Template.KindOf.Contains( "NO_GARRISON" ) && !IsTooDamaged( building );

	static bool IsTooDamaged( Unit building ) => building.Health <= building.Template.MaxHealth * 0.1f && !building.Template.KindOf.Contains( "GARRISONABLE_UNTIL_DESTROYED" );

	public bool Enter( Unit unit, Unit building )
	{
		if ( !CanEnter( unit, building ) ) return false;
		Stop( unit );
		unit.Entering = building;
		Go( unit, building.Position );
		return true;
	}

	void DoEnter( Unit unit )
	{
		if ( unit.Entering is not { } building ) return;
		var isThere = building.DistanceTo( unit.Position ) <= unit.Radius + EnterReach;
		if ( !isThere && unit.Path.Count > 0 && CanEnter( unit, building ) ) return;
		unit.Entering = null;
		if ( !isThere || !CanEnter( unit, building ) ) return;

		Stop( unit );
		(unit.Inside, unit.Position, unit.Speed) = (building, building.Position, 0);
		if ( building.Garrison.Count == 0 ) (building.TeamWhenEmpty, building.Team) = (building.Team, unit.Team);
		building.Garrison.Add( unit );
		Entered?.Invoke( unit, building );
	}

	/// <summary>Sends a soldier out, from the back of the building if there's room.</summary>
	public void Leave( Unit unit )
	{
		if ( unit.Inside is not { } building ) return;
		Stop( unit );
		building.Garrison.Remove( unit );
		unit.Inside = null;
		if ( building.Garrison.Count == 0 ) building.Team = building.TeamWhenEmpty;

		var away = building.Radius + unit.Radius;
		// So that they don't all come out in one spot
		var first = building.Angle + MathF.PI + (unit.Id % 5 - 2) * 0.3f;
		unit.Position = Enumerable.Range( 0, 12 ).Select( x => first + x * MathF.Tau / 12 )
			.Select( x => building.Position + new Vector2( MathF.Cos( x ), MathF.Sin( x ) ) * away ).Where( Paths.IsOpen ).FirstOrDefault( building.Position );
		Left?.Invoke( unit, building );
	}

	public void Evacuate( Unit building )
	{
		foreach ( var unit in building.Garrison.ToArray() ) Leave( unit );
	}

	/// <summary>Defences and the like do nothing while their side is short of power.</summary>
	void CheckPower()
	{
		foreach ( var side in Units.Where( x => x.Alive && x.Template.KindOf.Contains( "POWERED" ) ).GroupBy( x => x.Team ).ToArray() )
		{
			var isShort = !HasPower( side.Key );
			foreach ( var unit in side.Where( x => x.IsUnpowered != (isShort && !x.IsUnderConstruction) ) )
			{
				unit.IsUnpowered = !unit.IsUnpowered;
				PowerChanged?.Invoke( unit );
			}
		}
	}

	/// <summary>From where it shoots: a soldier inside a building does so from its walls.</summary>
	static float GapFrom( Unit unit, Unit target ) => unit.Inside is { } building ? MathF.Max( 0, building.DistanceTo( target.Position ) - target.Radius ) : Gap( unit, target );
	float RangeOf( Unit unit, WeaponTemplate weapon ) => weapon.AttackRange * BonusOf( weapon, unit.WeaponConditions().ToArray(), "RANGE" );
}
