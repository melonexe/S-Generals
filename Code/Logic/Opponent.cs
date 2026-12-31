/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from AIPlayer.cpp and AISkirmishPlayer.cpp.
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

/// <summary>A computer player. Plays by the same rules and pays the same prices as a person.</summary>
// shortcut: which building comes next and what each attack is made of are chosen here, the original reads both from its skirmish scripts, use those once scripts can run
public sealed class Opponent
{
	const int ChecksEvery = 2 * IniFile.FramesPerSecond, RegroupsEvery = IniFile.FramesPerSecond;
	const float SearchStep = 20, SearchRange = 400, GatherDistance = 300;

	/// <summary>These need features that aren't in yet, so they would only waste money.</summary>
	static readonly string[] skipped = ["FS_AIRFIELD", "FS_SUPERWEAPON", "FS_INTERNET_CENTER"];

	/// <summary>Attacks to choose from, once everything in one can be made.</summary>
	static readonly (string Name, int Count)[][] attacks =
	[
		[("ChinaInfantryRedguard", 4), ("ChinaInfantryTankHunter", 1)],
		[("ChinaTankBattleMaster", 3)],
		[("ChinaTankBattleMaster", 2), ("ChinaTankGattling", 1), ("ChinaInfantryTankHunter", 2)],
		[("ChinaTankDragon", 1), ("ChinaTankBattleMaster", 3), ("ChinaTankGattling", 1)],
		[("ChinaTankOverlord", 2), ("ChinaTankGattling", 2)]
	];

	sealed class Slot( AiRules.Plan plan, Vector2 position )
	{
		public readonly AiRules.Plan Plan = plan;
		public readonly Vector2 Position = position;
		public Unit Building;
		public int WaitUntil;
	}

	readonly Battle battle;
	readonly int team;
	readonly AiRules rules;
	readonly AiRules.Side side;
	readonly Random random;
	readonly Vector2 home;
	readonly List<Slot> slots = new();
	readonly List<ObjectTemplate> wanted = new();
	readonly List<Unit> forming = new(), attacking = new();
	int nextStructure, nextTeam, expected;

	public Opponent( Battle battle, AiRules rules, Unit commandCenter, int seed = 1 )
	{
		(this.battle, this.rules, team, home) = (battle, rules, commandCenter.Team, commandCenter.Position);
		battle.Computers.Add( team );
		side = rules.Sides[commandCenter.Template.Side];
		random = new Random( seed );

		// The plan is laid out around its own command centre and turned 135 degrees, as in the original
		var center = side.Buildings.First( x => battle.Objects.GetValueOrDefault( x.Name )?.KindOf.Contains( "COMMANDCENTER" ) == true );
		var turn = Matrix3x2.CreateRotation( 3 * MathF.PI / 4 );
		foreach ( var plan in side.Buildings.Where( x => battle.Objects.TryGetValue( x.Name, out var what ) && !skipped.Any( what.KindOf.Contains ) ) )
			slots.Add( new Slot( plan, home + Vector2.Transform( plan.Position - center.Position, turn ) ) );
		slots.First( x => x.Plan == center ).Building = commandCenter;

		battle.Trained += unit =>
		{
			if ( unit.Team == team && !unit.IsDozer && !unit.Template.Economy.IsTruck ) forming.Add( unit );
		};
	}

	IEnumerable<Unit> Mine => battle.Units.Where( x => x.Alive && x.Team == team );
	IEnumerable<Unit> Enemies => battle.Units.Where( x => x.Alive && x.Inside is null && x.Team != team && x.Team != 0 );

	/// <summary>Called once for each step of the battle.</summary>
	public void Step()
	{
		if ( battle.Frame % ChecksEvery == 0 )
		{
			Build();
			TrainWorkers();
			TrainAttack();
			Research();
		}
		if ( battle.Frame % RegroupsEvery == 0 ) Lead();
	}

	// ---- Base

	void Build()
	{
		foreach ( var slot in slots.Where( x => x.Building is { Alive: false } ) )
		{
			slot.Building = null;
			slot.WaitUntil = battle.Frame + (int)(rules.RebuildSeconds * IniFile.FramesPerSecond);
		}

		var idle = Mine.Where( x => x.IsDozer && x.Work is null ).ToList();
		foreach ( var building in Mine.Where( x => x.IsUnderConstruction ).ToArray() )
			if ( idle.FirstOrDefault( x => battle.Help( x, building ) ) is { } dozer ) idle.Remove( dozer );
		if ( idle.Count == 0 || battle.Frame < nextStructure ) return;

		if ( !battle.HasPower( team ) || battle.PowerOf( team ).Made == 0 )
		{
			// Everything else is slow without power, so nothing goes first
			TryBuild( idle, x => x.KindOf.Contains( "FS_POWER" ) );
			return;
		}
		if ( Mine.All( x => !x.Template.Economy.IsSupplyCenter ) )
		{
			BuildBySupplies( idle[0] );
			return;
		}
		// Spare power plants wait until they are needed
		if ( TryBuild( idle, x => x.KindOf.Contains( "FS_BARRACKS" ) || x.KindOf.Contains( "FS_WARFACTORY" ) ) ) return;
		TryBuild( idle, x => !x.KindOf.Contains( "FS_POWER" ) );
	}

	bool TryBuild( List<Unit> dozers, Func<ObjectTemplate, bool> fits )
	{
		foreach ( var slot in slots.Where( x => x.Building is null && battle.Frame >= x.WaitUntil && fits( battle.Objects[x.Plan.Name] ) ) )
		{
			var what = battle.Objects[slot.Plan.Name];
			var dozer = dozers.MinBy( x => Vector2.Distance( x.Position, slot.Position ) );
			if ( battle.CanMake( dozer, what ) != MakeAnswer.Ok ) continue;
			if ( PlaceNear( dozer, what, slot.Position, slot.Plan.Angle ) is not { } building ) continue;
			slot.Building = building;
			return true;
		}
		return false;
	}

	void BuildBySupplies( Unit dozer )
	{
		var what = battle.Objects.Values.FirstOrDefault( x => x.Economy.IsSupplyCenter && battle.CanMake( dozer, x ) == MakeAnswer.Ok );
		var source = battle.Units.Where( x => x.Alive && x.Template.Economy.IsSupplySource && x.Boxes > 0 ).MinBy( x => Vector2.Distance( x.Position, home ) );
		if ( what is null || source is null ) return;
		var towards = home - source.Position;
		PlaceNear( dozer, what, source.Position + (towards.LengthSquared() > 1 ? Vector2.Normalize( towards ) : Vector2.UnitX) * 3 * MapFile.CellSize, what.PlacementAngle );
	}

	/// <summary>Builds at the nearest place to a point where the building fits.</summary>
	Unit PlaceNear( Unit dozer, ObjectTemplate what, Vector2 near, float angle )
	{
		for ( var range = 0f; range <= SearchRange; range += SearchStep )
		{
			var steps = range == 0 ? 1 : (int)(range * MathF.Tau / SearchStep);
			for ( var i = 0; i < steps; i++ )
			{
				var at = near + new Vector2( MathF.Cos( i * MathF.Tau / steps ), MathF.Sin( i * MathF.Tau / steps ) ) * range;
				if ( battle.CanPlace( what, at, angle, team ) != PlaceAnswer.Ok || battle.Construct( dozer, what, at, angle ) != PlaceAnswer.Ok ) continue;
				nextStructure = battle.Frame + Wait( rules.StructureSeconds, rules.StructuresPoor, rules.StructuresWealthy );
				return dozer.Work;
			}
		}
		return null;
	}

	/// <summary>A poor player waits longer, a wealthy one less.</summary>
	int Wait( float seconds, float poor, float wealthy )
	{
		var money = battle.MoneyOf( team );
		return (int)(seconds * IniFile.FramesPerSecond / (money < rules.Poor ? poor : money > rules.Wealthy ? wealthy : 1));
	}

	void TrainWorkers()
	{
		bool Queued( Func<ObjectTemplate, bool> fits ) => Mine.Any( x => x.Queue.Any( job => job.Template is not null && fits( job.Template ) ) );
		if ( !Mine.Any( x => x.IsDozer ) && !Queued( x => x.KindOf.Contains( "DOZER" ) ) ) TrainAny( x => x.KindOf.Contains( "DOZER" ) );

		var centers = Mine.Count( x => x.Template.Economy.IsSupplyCenter && x.IsReady );
		if ( Mine.Count( x => x.Template.Economy.IsTruck ) < centers * side.Trucks[1] && !Queued( x => x.Economy.IsTruck ) ) TrainAny( x => x.Economy.IsTruck );
	}

	void TrainAny( Func<ObjectTemplate, bool> fits )
	{
		foreach ( var building in Mine.Where( x => x.IsStructure && x.IsReady ).ToArray() )
			foreach ( var name in battle.Makes.GetValueOrDefault( battle.CommandSetOf( building ) ) ?? [] )
				if ( battle.Objects.TryGetValue( name, out var what ) && fits( what ) && battle.Train( building, what ) == MakeAnswer.Ok ) return;
	}

	// ---- Attacks

	void TrainAttack()
	{
		var factories = Mine.Where( x => x.IsStructure && x.IsReady ).ToArray();
		bool Possible( string name ) => battle.Objects.TryGetValue( name, out var what ) && factories.Any( x => battle.CanMake( x, what ) is MakeAnswer.Ok or MakeAnswer.NoMoney or MakeAnswer.QueueFull );

		// An attack goes without what it can no longer get, such as tanks after losing the war factory
		wanted.RemoveAll( x => !Possible( x.Name ) );
		if ( wanted.Count == 0 )
		{
			if ( expected > 0 || battle.Frame < nextTeam ) return;
			var choices = attacks.Where( x => x.All( unit => Possible( unit.Name ) ) )
				.Where( x => battle.MoneyOf( team ) >= x.Sum( unit => battle.Objects[unit.Name].BuildCost * unit.Count ) * rules.TeamMoneyShare ).ToArray();
			if ( choices.Length == 0 ) return;
			wanted.AddRange( choices[random.Next( choices.Length )].SelectMany( x => Enumerable.Repeat( battle.Objects[x.Name], x.Count ) ) );
		}

		foreach ( var what in wanted.ToArray() )
		{
			var factory = Mine.Where( x => x.IsStructure && battle.CanMake( x, what ) == MakeAnswer.Ok ).MinBy( x => x.Queue.Count );
			if ( factory is null || factory.Queue.Count > 1 || battle.Train( factory, what ) != MakeAnswer.Ok ) continue;
			wanted.Remove( what );
			// They gather on the side of the base facing the enemy
			if ( Enemies.MinBy( x => Vector2.Distance( x.Position, home ) ) is { } enemy ) factory.Rally ??= home + Vector2.Normalize( enemy.Position - home ) * GatherDistance;
			expected += factory.Template.Economy.Quantities.GetValueOrDefault( what.Name, 1 );
		}
	}

	/// <summary>Only spends what an attack wouldn't miss.</summary>
	void Research()
	{
		foreach ( var building in Mine.Where( x => x.IsReady && x.Queue.Count == 0 ).ToArray() )
			foreach ( var name in battle.Researches.GetValueOrDefault( battle.CommandSetOf( building ) ) ?? [] )
				if ( battle.Upgrades.TryGetValue( name, out var upgrade ) && battle.MoneyOf( team ) >= upgrade.Cost * (upgrade.IsForOne ? 6 : 2) && battle.Research( building, upgrade ) == MakeAnswer.Ok ) return;
	}

	void Lead()
	{
		forming.RemoveAll( x => !x.Alive );
		attacking.RemoveAll( x => !x.Alive );

		// Units lost while waiting, or with their factory, aren't waited for
		if ( expected > 0 && wanted.Count == 0 && !Mine.Any( x => x.Queue.Any( job => job.Template is not null && !job.Template.KindOf.Contains( "DOZER" ) && !job.Template.Economy.IsTruck ) ) )
		{
			attacking.AddRange( forming );
			forming.Clear();
			expected = 0;
			nextTeam = battle.Frame + Wait( rules.TeamSeconds, rules.TeamsPoor, rules.TeamsWealthy );
		}

		foreach ( var unit in attacking.Where( x => x.Advance is null && x.Target is null ) )
		{
			var target = Enemies.OrderBy( x => x.IsStructure ? 0 : 1 ).ThenBy( x => Vector2.Distance( x.Position, unit.Position ) ).FirstOrDefault();
			if ( target is not null ) battle.AttackMove( unit, target.Position );
		}
	}
}
