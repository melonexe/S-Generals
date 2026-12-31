/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from AI.cpp, INIAiData.cpp and SidesList.cpp.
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
	/// <summary>Angle is in radians. Rebuilds is how often it is built again once lost, or -1 for always. Automatic ones are built without a script asking for them.</summary>
	public sealed record Plan( string Name, Vector2 Position, float Angle, int Rebuilds, bool IsAutomatic, bool IsThere );
	/// <summary>Trucks for each supply centre on easy, normal and hard.</summary>
	public sealed class Side
	{
		public readonly int[] Trucks = [2, 2, 2];
		public string Defense;
		public List<Plan> Buildings = new();
	}

	public float StructureSeconds, TeamSeconds = 10, RebuildSeconds = 30, TeamMoneyShare = 0.1f;
	public int Poor = 2000, Wealthy = 7000;
	public float StructuresPoor = 0.6f, StructuresWealthy = 2, TeamsPoor = 0.6f, TeamsWealthy = 2;
	/// <summary>How much further than their sight units guard, and how much further ones on alert or eager to fight look.</summary>
	public float GuardInner = 1.1f, GuardOuter = 1.333f, AlertSight = 1.1f, AggressiveSight = 1.5f;
	/// <summary>In frames: how long a guard chases, and how often it looks around on guard and on its way back.</summary>
	public int GuardChase = 300, GuardLook = 15, GuardReturnLook = 30;
	/// <summary>An enemy this much further away counts for one less.</summary>
	public float PriorityDistance = 100;
	public float RecruitDistance = 500, DefenseDistance = 150, GroupSlack = 5, SafeDistance = 300;
	public Dictionary<string, Side> Sides = new( StringComparer.OrdinalIgnoreCase );

	public static AiRules Read( string text )
	{
		var rules = new AiRules();
		Side SideOf( string name ) => rules.Sides.TryGetValue( name, out var side ) ? side : rules.Sides[name] = new();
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
					case "guardinnermodifierai": rules.GuardInner = field.Number; break;
					case "guardoutermodifierai": rules.GuardOuter = field.Number; break;
					case "guardchaseunitsduration": rules.GuardChase = field.Frames; break;
					case "guardenemyscanrate": rules.GuardLook = field.Frames; break;
					case "guardenemyreturnscanrate": rules.GuardReturnLook = field.Frames; break;
					case "alertrangemodifier": rules.AlertSight = field.Number; break;
					case "aggressiverangemodifier": rules.AggressiveSight = field.Number; break;
					case "attackprioritydistancemodifier": rules.PriorityDistance = field.Number; break;
					case "maxrecruitradius": rules.RecruitDistance = field.Number; break;
					case "skirmishbasedefenseextradistance": rules.DefenseDistance = field.Number; break;
					case "skirmishgroupfudgedistance": rules.GroupSlack = field.Number; break;
					case "supplycentersaferadius": rules.SafeDistance = field.Number; break;
				}
			}
			foreach ( var side in block.Children )
			{
				if ( side.Type.Equals( "SideInfo", StringComparison.OrdinalIgnoreCase ) )
				{
					var info = SideOf( side.Name );
					foreach ( var field in side.Fields )
					{
						switch ( field.Name.ToLowerInvariant() )
						{
							case "resourcegathererseasy": info.Trucks[0] = field.Integer; break;
							case "resourcegatherersnormal": info.Trucks[1] = field.Integer; break;
							case "resourcegatherershard": info.Trucks[2] = field.Integer; break;
							case "basedefensestructure1": info.Defense = field.Text; break;
						}
					}
				}
				else if ( side.Type.Equals( "SkirmishBuildList", StringComparison.OrdinalIgnoreCase ) )
				{
					SideOf( side.Name ).Buildings = side.Children.Select( ReadPlan ).ToList();
				}
			}
		}
		return rules;
	}

	static Plan ReadPlan( IniFile.Block block )
	{
		var (position, angle, rebuilds, isAutomatic, isThere) = (Vector2.Zero, 0f, 0, true, false);
		foreach ( var field in block.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "location": position = Economy.Point( field ); break;
				case "angle": angle = field.Radians; break;
				case "rebuilds": rebuilds = field.Integer; break;
				case "automaticallybuild": isAutomatic = field.Flag; break;
				case "initiallybuilt": isThere = field.Flag; break;
			}
		}
		return new( block.Name, position, angle, rebuilds, isAutomatic, isThere );
	}
}
