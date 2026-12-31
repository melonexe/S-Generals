/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Team.cpp.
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

/// <summary>What the scripts say about a kind of attack team: who is in it, when to make it and what it runs.</summary>
public sealed class SquadPlan
{
	public readonly string Name;
	public readonly List<(string Name, int Min, int Max)> Units = new();
	public int Priority;
	public readonly int SuccessIncrease, FailureDecrease, MaxInstances, InitialIdleFrames;
	public readonly bool ExecutesActions, SharesTarget, IsRecruitable, Reinforces, IsSingleton;
	public readonly float DestroyedThreshold;
	public readonly Attitude Attitude;
	public readonly string Condition, OnCreate, OnIdle, OnDestroyed, OnUnitDestroyed, EnemySighted, AllClear;
	public readonly string[] Hooks;
	public readonly Vector2? Home;
	internal bool WasTried;
	internal int NextTry;

	/// <summary>Every squad there is of this kind, newest first.</summary>
	public readonly List<Squad> Squads = new();
	/// <summary>The priorities given to everyone who joins.</summary>
	public Dictionary<string, int> Priorities;

	public SquadPlan( Dictionary<string, object> properties, List<MapFile.Waypoint> waypoints )
	{
		T Get<T>( string key, T otherwise ) => properties.GetValueOrDefault( key ) is T value ? value : otherwise;
		string Script( string key ) => Get( key, "" );

		Name = Get( "teamName", "" );
		for ( var i = 1; i <= 7; i++ )
		{
			var max = Get( $"teamUnitMaxCount{i}", 0 );
			var unit = Get( $"teamUnitType{i}", "" );
			if ( max > 0 && unit != "" ) Units.Add( (unit, Get( $"teamUnitMinCount{i}", 0 ), max) );
		}
		Priority = Get( "teamProductionPriority", 0 );
		SuccessIncrease = Get( "teamProductionPrioritySuccessIncrease", 0 );
		FailureDecrease = Get( "teamProductionPriorityFailureDecrease", 0 );
		MaxInstances = Get( "teamMaxInstances", 0 );
		InitialIdleFrames = Get( "teamInitialIdleFrames", 0 );
		ExecutesActions = Get( "teamExecutesActionsOnCreate", false );
		SharesTarget = Get( "teamAttackCommonTarget", false );
		IsRecruitable = Get( "teamIsAIRecruitable", false );
		Reinforces = Get( "teamAutoReinforce", false );
		IsSingleton = Get( "teamIsSingleton", false );
		DestroyedThreshold = Get( "teamDestroyedThreshold", 0f );
		Attitude = (Attitude)Get( "teamAggressiveness", 0 );
		Condition = Script( "teamProductionCondition" );
		OnCreate = Script( "teamOnCreateScript" );
		OnIdle = Script( "teamOnIdleScript" );
		OnDestroyed = Script( "teamOnDestroyedScript" );
		OnUnitDestroyed = Script( "teamOnUnitDestroyedScript" );
		EnemySighted = Script( "teamEnemySightedScript" );
		AllClear = Script( "teamAllClearScript" );
		Hooks = Enumerable.Range( 0, 16 ).Select( i => Script( $"teamGenericScriptHook{i}" ) ).ToArray();
		var home = Script( "teamHome" );
		Home = home != "" && waypoints.FirstOrDefault( x => x.Name == home ) is { } waypoint ? new( waypoint.X, waypoint.Y ) : null;
	}
}

/// <summary>Units that the computer player makes and orders around together. The original calls it a team, which here is a player's number.</summary>
public sealed class Squad( SquadPlan plan, bool isEasy = false )
{
	public readonly SquadPlan Plan = plan;
	/// <summary>Newest first.</summary>
	public readonly List<Unit> Members = new();
	/// <summary>False while it's still being made.</summary>
	public bool IsActive;
	/// <summary>Set when a script says so, otherwise its plan decides.</summary>
	public bool? IsRecruitable;
	/// <summary>True for the one that everyone without a squad is in.</summary>
	public bool IsDefault;
	public Unit Target { get; private set; }
	public bool SharesTarget => Plan.SharesTarget;

	internal bool IsNew, WasIdle, SeesEnemy;
	internal int Count, DestroyThreshold;
	internal readonly HashSet<int> UsedHooks = new();

	public bool HasUnits => Members.Any( x => x.Alive && !x.IsStructure );
	public bool IsIdle => Members.All( x => !x.Alive || x.IsStructure || x.IsIdle );

	/// <summary>Easy opponents don't aim together.</summary>
	internal void Aim( Unit target )
	{
		if ( target is null || !isEasy ) Target = target;
	}

	public void Activate()
	{
		if ( IsActive ) return;
		(IsActive, IsNew) = (true, true);
		Plan.Priority += Plan.SuccessIncrease;
	}

	public void Join( Unit unit )
	{
		unit.Squad?.Members.Remove( unit );
		unit.Squad = this;
		Members.Insert( 0, unit );
		unit.Attitude = Plan.Attitude;
		if ( Plan.Priorities is not null ) unit.Priorities = Plan.Priorities;
	}
}
