/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from AI.cpp and SidesList.cpp.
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

namespace SGenerals.Data;

// Inside the namespace, or s&box's own Vector2 would be used instead
using System.Numerics;

/// <summary>What aidata.ini says about how a computer player runs its base.</summary>
public sealed class AiRules
{
	/// <summary>Angle is in radians.</summary>
	public sealed record Plan( string Name, Vector2 Position, float Angle );
	public sealed record Side( int Trucks, List<Plan> Buildings );

	public float StructureSeconds, TeamSeconds = 10, RebuildSeconds = 30, TeamMoneyShare = 0.1f;
	public int Poor = 2000, Wealthy = 7000;
	public float StructuresPoor = 0.6f, StructuresWealthy = 2, TeamsPoor = 0.6f, TeamsWealthy = 2;
	public Dictionary<string, Side> Sides = new( StringComparer.OrdinalIgnoreCase );

	public static AiRules Read( string text )
	{
		var rules = new AiRules();
		var trucks = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		foreach ( var block in IniFile.Read( text ) )
		{
			foreach ( var field in block.Fields )
			{
				switch ( field.Name.ToLowerInvariant() )
				{
					case "structureseconds": rules.StructureSeconds = field.Number; break;
					case "teamseconds": rules.TeamSeconds = field.Number; break;
					case "rebuilddelaytimeseconds": rules.RebuildSeconds = field.Number; break;
					case "teamresourcestostart": rules.TeamMoneyShare = field.Number; break;
					case "poor": rules.Poor = field.Integer; break;
					case "wealthy": rules.Wealthy = field.Integer; break;
					case "structurespoorrate": rules.StructuresPoor = field.Number; break;
					case "structureswealthyrate": rules.StructuresWealthy = field.Number; break;
					case "teamspoorrate": rules.TeamsPoor = field.Number; break;
					case "teamswealthyrate": rules.TeamsWealthy = field.Number; break;
				}
			}
			foreach ( var side in block.Children )
			{
				if ( side.Type.Equals( "SideInfo", StringComparison.OrdinalIgnoreCase ) )
				{
					foreach ( var field in side.Fields.Where( x => x.Name.Equals( "ResourceGatherersNormal", StringComparison.OrdinalIgnoreCase ) ) ) trucks[side.Name] = field.Integer;
				}
				else if ( side.Type.Equals( "SkirmishBuildList", StringComparison.OrdinalIgnoreCase ) )
				{
					rules.Sides[side.Name] = new( trucks.GetValueOrDefault( side.Name, 2 ), side.Children.Select( ReadPlan ).ToList() );
				}
			}
		}
		return rules;
	}

	static Plan ReadPlan( IniFile.Block block )
	{
		var (position, angle) = (Vector2.Zero, 0f);
		foreach ( var field in block.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "location": position = Economy.Point( field ); break;
				case "angle": angle = field.Radians; break;
			}
		}
		return new( block.Name, position, angle );
	}
}
