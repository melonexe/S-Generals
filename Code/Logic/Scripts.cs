/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ScriptEngine.cpp, ScriptConditions.cpp, ScriptActions.cpp and Team.cpp.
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

/// <summary>Runs the original's skirmish scripts, which decide what the computer player builds, makes and attacks.</summary>
// shortcut: anything about special powers, aircraft, capturing, hacking and things put on tanks does nothing, add each with its feature
public sealed partial class Opponent
{
	const string ThisPlayer = "<This Player>", EnemyPlayer = "<This Player's Enemy>", ThisSquad = "<This Team>";
	const int MaxSpins = 20;

	/// <summary>A script and what has become of it in this battle.</summary>
	sealed class Script( ScriptFile.Script source )
	{
		public readonly ScriptFile.Script Source = source;
		public bool IsActive = source.IsActive;
		public int NextFrame;
		/// <summary>It runs once for each squad of this kind.</summary>
		public SquadPlan Plan;
	}

	sealed class Group( ScriptFile.Group source )
	{
		public readonly ScriptFile.Group Source = source;
		public bool IsActive = source.IsActive;
		public readonly Script[] Scripts = source.Scripts.Select( x => new Script( x ) ).ToArray();
	}

	/// <summary>A script whose actions a squad takes one after another, each when it's done with the last.</summary>
	sealed class Sequence( Squad squad, Script script )
	{
		public readonly Squad Squad = squad;
		public readonly Script Script = script;
		public int Step = -1;
		public readonly Queue<Script> Next = new();
	}

	Script[] loose = [];
	Group[] groups = [];
	readonly Dictionary<string, Script> scripts = new();
	readonly Dictionary<string, SquadPlan> plans = new();
	readonly Dictionary<string, (int Value, bool IsTimer)> counters = new();
	readonly Dictionary<string, bool> flags = new();
	readonly Dictionary<string, List<string>> lists = new();
	readonly Dictionary<string, Dictionary<string, int>> prioritySets = new();
	readonly Dictionary<ScriptFile.Step, (int Frame, bool Answer)> remembered = new( ReferenceEqualityComparer.Instance );
	readonly HashSet<string> built = new();
	readonly List<Sequence> sequences = new();
	Squad calling, condition;

	/// <summary>Scripts asked for these, but they aren't in yet.</summary>
	public readonly HashSet<string> Ignored = new();
	/// <summary>A script's conditions came true. For checks and for finding out what the computer player is up to.</summary>
	public event Action<string> Ran;

	void LoadScripts( ScriptFile.Player player )
	{
		loose = player.Scripts.Select( x => new Script( x ) ).ToArray();
		groups = player.Groups.Select( x => new Group( x ) ).ToArray();
		foreach ( var properties in player.Teams )
		{
			var plan = new SquadPlan( properties, map.Waypoints );
			plans.TryAdd( plan.Name, plan );
		}
		foreach ( var script in loose.Concat( groups.SelectMany( x => x.Scripts ) ) )
		{
			scripts.TryAdd( script.Source.Name, script );
			if ( script.Source.Delay > 0 ) script.NextFrame = random.Next( 2 * IniFile.FramesPerSecond + 1 );

			const int squadName = 3;
			SquadPlan several = null, single = null;
			foreach ( var parameter in script.Source.Conditions.SelectMany( x => x ).SelectMany( x => x.Parameters ).Where( x => x.Type == squadName ) )
			{
				if ( !plans.TryGetValue( parameter.Text, out var plan ) ) continue;
				if ( plan.IsSingleton || plan.MaxInstances < 2 ) single = plan;
				else several ??= plan;
			}
			script.Plan = several ?? single;
		}
	}

	// ---- Running

	void RunScripts()
	{
		foreach ( var (name, counter) in counters.ToArray() ) if ( counter.IsTimer && counter.Value >= 0 ) counters[name] = (counter.Value - 1, true);

		(calling, condition) = (null, null);
		foreach ( var script in loose ) if ( !script.Source.IsSubroutine ) Run( script );
		foreach ( var group in groups ) if ( group.IsActive && !group.Source.IsSubroutine ) RunAll( group );
		foreach ( var plan in plans.Values ) UpdateSquads( plan );
		RunSequences();
	}

	void RunAll( Group group )
	{
		foreach ( var script in group.Scripts ) if ( !script.Source.IsSubroutine ) Run( script );
	}

	void Run( Script script )
	{
		if ( !script.IsActive || !script.Source.Difficulties[difficulty] || battle.Frame < script.NextFrame ) return;
		if ( script.Source.Delay > 0 ) script.NextFrame = battle.Frame + script.Source.Delay * IniFile.FramesPerSecond;

		var saved = condition;
		if ( script.Plan is { Squads.Count: > 0 } plan )
		{
			foreach ( var squad in plan.Squads.ToArray() )
			{
				condition = squad;
				if ( IsTrue( script.Source, calling ) )
				{
					Ran?.Invoke( script.Source.Name );
					Act( script.Source.Actions );
					if ( script.Source.IsOneShot ) script.IsActive = false;
				}
				else Act( script.Source.Otherwise );
			}
		}
		else
		{
			condition = null;
			var isTrue = IsTrue( script.Source, calling );
			if ( isTrue ) Ran?.Invoke( script.Source.Name );
			Act( isTrue ? script.Source.Actions : script.Source.Otherwise );
			if ( script.Source.IsOneShot && (isTrue || script.Source.Otherwise.Count > 0) ) script.IsActive = false;
		}
		condition = saved;
	}

	/// <summary>Runs a subroutine, which is a group or a script of that name.</summary>
	void Call( string name )
	{
		if ( groups.FirstOrDefault( x => x.Source.Name == name ) is { } group )
		{
			if ( group.IsActive && group.Source.IsSubroutine ) RunAll( group );
		}
		else if ( scripts.TryGetValue( name, out var script ) && script.Source.IsSubroutine ) Run( script );
	}

	/// <summary>Runs one of the scripts in a squad's plan for that squad.</summary>
	void CallFor( Squad squad, string name )
	{
		if ( name is "" or "<none>" ) return;
		var saved = calling;
		(calling, condition) = (squad, null);
		Call( name );
		calling = saved;
	}

	void Act( IEnumerable<ScriptFile.Step> steps )
	{
		foreach ( var step in steps ) Act( step );
	}

	void ActFor( Squad squad, IEnumerable<ScriptFile.Step> steps )
	{
		var saved = calling;
		calling = squad;
		Act( steps );
		calling = saved;
	}

	bool IsTrue( ScriptFile.Script script, Squad squad )
	{
		var saved = calling;
		calling = squad;
		var isTrue = script.Conditions.Any( row => row.Length > 0 && row.All( IsTrue ) );
		calling = saved;
		return isTrue;
	}

	void Start( Squad squad, Script script )
	{
		if ( sequences.FirstOrDefault( x => x.Squad == squad ) is { } running ) running.Next.Enqueue( script );
		else sequences.Add( new Sequence( squad, script ) );
	}

	void RunSequences()
	{
		foreach ( var first in sequences.ToArray() )
		{
			var sequence = first;
			for ( var spin = 0; spin <= MaxSpins && sequences.Contains( sequence ) && sequence.Squad.IsIdle; spin++ )
			{
				sequence.Step++;
				if ( sequence.Step < sequence.Script.Source.Actions.Count )
				{
					condition = sequence.Squad;
					Act( sequence.Script.Source.Actions[sequence.Step] );
					if ( !sequence.Squad.Members.Any( x => x.Alive ) ) sequences.Remove( sequence );
					continue;
				}

				var place = sequences.IndexOf( sequence );
				if ( sequence.Next.TryDequeue( out var script ) )
				{
					var next = new Sequence( sequence.Squad, script );
					foreach ( var later in sequence.Next ) next.Next.Enqueue( later );
					sequences[place] = sequence = next;
				}
				else sequences.RemoveAt( place );
			}
		}
		condition = null;
	}

	// ---- Squads

	void UpdateSquads( SquadPlan plan )
	{
		foreach ( var squad in plan.Squads.ToArray() ) if ( squad.IsActive ) Update( squad );
		foreach ( var squad in plan.Squads.Where( x => x.Members.Count == 0 && x.IsActive && !x.IsDefault && !plan.IsSingleton ).ToArray() ) Delete( squad );
	}

	void Delete( Squad squad )
	{
		squad.Plan.Squads.Remove( squad );
		sequences.RemoveAll( x => x.Squad == squad );
		if ( calling == squad ) calling = null;
		if ( condition == squad ) condition = null;
	}

	void Update( Squad squad )
	{
		var plan = squad.Plan;
		if ( squad.IsNew )
		{
			squad.IsNew = false;
			CallFor( squad, plan.OnCreate );
			if ( plan.OnDestroyed != "" )
			{
				squad.Count = squad.Members.Count;
				squad.DestroyThreshold = Math.Max( Math.Min( (int)(squad.Count - squad.Count * plan.DestroyedThreshold), squad.Count - 1 ), 0 );
			}
		}

		if ( (plan.EnemySighted != "" || plan.AllClear != "") && squad.Members.Any( x => x.Alive ) )
		{
			var sees = squad.Members.Any( x => x.Alive && battle.Units.Any( y => y.Alive && y.Team != 0 && y.Team != team && Vector2.Distance( x.Position, y.Position ) <= x.Template.VisionRange ) );
			if ( sees != squad.SeesEnemy )
			{
				squad.SeesEnemy = sees;
				CallFor( squad, sees ? plan.EnemySighted : plan.AllClear );
			}
		}

		if ( plan.OnDestroyed != "" )
		{
			var before = squad.Count;
			squad.Count = squad.Members.Count( x => x.Alive );
			if ( squad.Count != before && squad.Count <= squad.DestroyThreshold )
			{
				CallFor( squad, plan.OnDestroyed );
				squad.DestroyThreshold = -1;
			}
		}

		if ( plan.OnIdle != "" )
		{
			var isIdle = squad.IsIdle;
			if ( isIdle && squad.WasIdle && squad.Members.Any( x => x.Alive && !x.IsStructure ) ) CallFor( squad, plan.OnIdle );
			squad.WasIdle = isIdle;
		}
	}

	/// <summary>Each squad tries up to 16 scripts of its own every step.</summary>
	void RunHooks()
	{
		foreach ( var plan in plans.Values )
		{
			foreach ( var squad in plan.Squads.ToArray() )
			{
				for ( var i = 0; i < plan.Hooks.Length; i++ )
				{
					if ( plan.Hooks[i] == "" || squad.UsedHooks.Contains( i ) || !scripts.TryGetValue( plan.Hooks[i], out var script ) || !IsTrue( script.Source, squad ) ) continue;
					if ( script.Source.IsOneShot ) squad.UsedHooks.Add( i );
					Ran?.Invoke( script.Source.Name );
					ActFor( squad, script.Source.Actions );
				}
			}
		}
	}

	// ---- Names

	int PlayerNamed( string name ) => name switch { ThisPlayer => team, EnemyPlayer => EnemyTeam ?? -1, _ => name == sideName ? team : 0 };

	Squad SquadNamed( string name )
	{
		if ( name == ThisSquad ) return calling ?? condition;
		if ( calling?.Plan.Name == name ) return calling;
		if ( condition?.Plan.Name == name ) return condition;
		var first = plans.GetValueOrDefault( name )?.Squads.FirstOrDefault();
		return first is { Plan.IsSingleton: true, IsActive: false } ? null : first;
	}

	/// <summary>One kind of thing, or a list of them that the scripts made.</summary>
	List<string> Kinds( string name ) => lists.TryGetValue( name, out var list ) ? list : [name];

	MapFile.Area AreaNamed( string name )
	{
		var full = name switch
		{
			"[Skirmish]MyInnerPerimeter" => $"InnerPerimeter{StartOf( team )}",
			"[Skirmish]MyOuterPerimeter" => $"OuterPerimeter{StartOf( team )}",
			"[Skirmish]EnemyInnerPerimeter" => $"InnerPerimeter{StartOf( EnemyTeam )}",
			"[Skirmish]EnemyOuterPerimeter" => $"OuterPerimeter{StartOf( EnemyTeam )}",
			_ => name
		};
		return map.Areas.FirstOrDefault( x => x.Name == full );
	}

	static bool IsIn( MapFile.Area area, Unit unit ) => area.Contains( unit.Position.X, unit.Position.Y );

	/// <summary>The point of a path that is nearest to somewhere.</summary>
	MapFile.Waypoint NearestOnPath( Vector2 from, string path ) => map.Waypoints.Where( x => x.Paths.Any( y => y.Equals( path, StringComparison.OrdinalIgnoreCase ) ) )
		.MinBy( x => Vector2.DistanceSquared( from, new( x.X, x.Y ) ) );

	MapFile.Waypoint Approach( Squad squad, string path )
	{
		if ( squad is null || squad.Members.Count == 0 || EnemyTeam is null ) return null;
		return NearestOnPath( MiddleOf( squad ), $"{path}{StartOf( EnemyTeam )}" );
	}

	static Vector2 MiddleOf( Squad squad ) => squad.Members.Aggregate( Vector2.Zero, ( sum, x ) => sum + x.Position ) / squad.Members.Count;

	static bool Compare( float value, int how, float with ) => how switch
	{
		0 => value < with,
		1 => value <= with,
		2 => value == with,
		3 => value >= with,
		4 => value > with,
		_ => value != with
	};

	// ---- Conditions

	bool IsTrue( ScriptFile.Step step )
	{
		var p = step.Parameters;
		switch ( step.Name )
		{
			case "CONDITION_TRUE": return true;
			case "CONDITION_FALSE": return false;
			case "FLAG": return flags.GetValueOrDefault( p[0].Text ) == (p[1].Integer != 0);
			case "COUNTER": return Compare( counters.GetValueOrDefault( p[0].Text ).Value, p[1].Integer, p[2].Integer );
			case "TIMER_EXPIRED": return counters.TryGetValue( p[0].Text, out var timer ) && timer.IsTimer && timer.Value < 1;

			// The amount comes before the money, so "less" is true for someone who has more
			case "PLAYER_HAS_CREDITS": return Compare( p[0].Integer, p[1].Integer, battle.MoneyOf( PlayerNamed( p[2].Text ) ) );
			case "PLAYER_HAS_OBJECT_COMPARISON": return Compare( Kinds( p[3].Text ).Sum( x => battle.Count( x, PlayerNamed( p[0].Text ) ) ), p[1].Integer, p[2].Integer );
			case "BUILT_BY_PLAYER": return battle.Count( p[0].Text, PlayerNamed( p[1].Text ) ) != 0;
			case "PLAYER_ALL_DESTROYED": return !battle.Owned( PlayerNamed( p[0].Text ) ).Any();
			case "PLAYER_BUILT_UPGRADE": return PlayerNamed( p[0].Text ) == team && built.Remove( p[1].Text );
			case "PLAYER_HAS_POWER": return battle.HasPower( PlayerNamed( p[0].Text ) );
			case "PLAYER_HAS_NO_POWER": return !battle.HasPower( PlayerNamed( p[0].Text ) );
			case "PLAYER_POWER_COMPARE_PERCENT":
				var (made, used) = battle.PowerOf( PlayerNamed( p[0].Text ) );
				return Compare( used == 0 ? made : made / (float)used, p[1].Integer, p[2].Integer / 100f );

			case "START_POSITION_IS": return StartOf( PlayerNamed( p[0].Text ) ) == p[1].Integer;
			case "SKIRMISH_PLAYER_FACTION": return PlayerNamed( p[0].Text ) == team && p[1].Text == side;
			case "SKIRMISH_VALUE_IN_AREA":
				return AreaNamed( p[3].Text ) is { } valued && Compare( battle.Owned( PlayerNamed( p[0].Text ) ).Where( x => IsIn( valued, x ) ).Sum( x => x.Template.BuildCost ), p[1].Integer, p[2].Integer );
			case "PLAYER_HAS_COMPARISON_UNIT_TYPE_IN_TRIGGER_AREA":
				var kinds = Kinds( p[3].Text );
				return AreaNamed( p[4].Text ) is { } counted && Compare( battle.Owned( PlayerNamed( p[0].Text ) ).Count( x => IsIn( counted, x ) && kinds.Contains( x.Template.Name, StringComparer.OrdinalIgnoreCase ) ), p[1].Integer, p[2].Integer );
			case "SKIRMISH_TECH_BUILDING_WITHIN_DISTANCE":
				return Remember( step, int.MaxValue, () => AreaNamed( p[2].Text ) is { } area && battle.Units.Any( x => x.Alive && x.Team != team && x.Template.KindOf.Contains( "TECH_BUILDING" )
					&& Vector2.Distance( x.Position, new( area.Center.X, area.Center.Y ) ) <= area.Radius + p[1].Real ) );
			case "SUPPLY_SOURCE_SAFE": return Remember( step, 2 * IniFile.FramesPerSecond, () => IsSupplySafe( p[1].Integer ) );

			case "TEAM_HAS_UNITS": return SquadNamed( p[0].Text )?.HasUnits == true || plans.GetValueOrDefault( p[0].Text )?.Squads.Any( x => x.HasUnits ) == true;
			case "TEAM_DESTROYED": return SquadNamed( p[0].Text ) is { } gone && !gone.Members.Any( x => x.Alive );
			case "TEAM_INSIDE_AREA_PARTIALLY": return SomeInside( p );
			case "TEAM_OUTSIDE_AREA_ENTIRELY": return SquadNamed( p[0].Text ) is not null && AreaNamed( p[1].Text ) is not null && !SomeInside( p );
			// No script here gives anything a name, no unit can be left without a crew for long, and there are no special powers yet
			case "NAMED_NOT_DESTROYED" or "SKIRMISH_SPECIAL_POWER_READY": return false;
			case "SKIRMISH_UNOWNED_FACTION_UNIT_EXISTS":
				return Compare( battle.Units.Count( x => x.Alive && x.Team == 0 && x.Template.KindOf.Contains( "VEHICLE" ) && x.Locomotor is not null ), p[1].Integer, p[2].Integer );
			default:
				Ignored.Add( step.Name );
				return false;
		}
	}

	bool SomeInside( ScriptFile.Parameter[] p ) => SquadNamed( p[0].Text ) is { } squad && AreaNamed( p[1].Text ) is { } area && squad.Members.Any( x => x.Alive && IsIn( area, x ) );

	/// <summary>The answer to a question that takes a while to work out, which holds for some frames.</summary>
	bool Remember( ScriptFile.Step step, int frames, Func<bool> ask )
	{
		if ( remembered.TryGetValue( step, out var last ) && battle.Frame - last.Frame < frames ) return last.Answer;
		var answer = ask();
		remembered[step] = (battle.Frame, answer);
		return answer;
	}

	// ---- Actions

	void Act( ScriptFile.Step step )
	{
		var p = step.Parameters;
		var squad = p.Length > 0 && step.Name.StartsWith( "TEAM_" ) || step.Name.EndsWith( "_APPROACH_PATH" ) ? SquadNamed( p[0].Text ) : null;
		// A copy, because orders can change who is in it
		var members = squad?.Members.Where( x => x.Alive ).ToArray() ?? [];
		switch ( step.Name )
		{
			case "NO_OP": break;
			case "SET_FLAG": flags[p[0].Text] = p[1].Integer != 0; break;
			case "SET_COUNTER": counters[p[0].Text] = (p[1].Integer, counters.GetValueOrDefault( p[0].Text ).IsTimer); break;
			case "INCREMENT_COUNTER": counters[p[1].Text] = (counters.GetValueOrDefault( p[1].Text ).Value + p[0].Integer, counters.GetValueOrDefault( p[1].Text ).IsTimer); break;
			case "SET_TIMER": counters[p[0].Text] = (p[1].Integer, true); break;
			case "SET_MILLISECOND_TIMER": counters[p[0].Text] = ((int)MathF.Ceiling( p[1].Real * IniFile.FramesPerSecond ), true); break;
			case "ENABLE_SCRIPT": Enable( p[0].Text, true ); break;
			case "DISABLE_SCRIPT": Enable( p[0].Text, false ); break;
			case "CALL_SUBROUTINE": Call( p[0].Text ); break;
			case "OBJECTLIST_ADDOBJECTTYPE":
				if ( !lists.TryGetValue( p[0].Text, out var list ) ) list = lists[p[0].Text] = new();
				if ( !list.Contains( p[1].Text ) ) list.Add( p[1].Text );
				break;
			case "SET_ATTACK_PRIORITY_THING":
				if ( !prioritySets.TryGetValue( p[0].Text, out var set ) ) set = prioritySets[p[0].Text] = new( StringComparer.OrdinalIgnoreCase );
				foreach ( var kind in Kinds( p[1].Text ).TakeWhile( battle.Objects.ContainsKey ) ) set[kind] = p[2].Integer;
				break;

			case "PLAYER_GIVE_MONEY": battle.Pay( PlayerNamed( p[0].Text ), p[1].Integer ); break;
			case "PLAYER_SELL_EVERYTHING": foreach ( var building in battle.Owned( PlayerNamed( p[0].Text ) ).Where( x => x.IsStructure ).ToArray() ) battle.Sell( building ); break;
			case "PLAYER_ENABLE_UNIT_CONSTRUCTION": canMakeUnits = true; break;
			case "PLAYER_ENABLE_BASE_CONSTRUCTION": canBuild = true; break;

			case "SKIRMISH_BUILD_BUILDING": AskFor( p[0].Text ); break;
			case "AI_PLAYER_BUILD_SUPPLY_CENTER": BuildBySupplies( p[2].Integer, p[1].Text ); break;
			case "AI_PLAYER_BUILD_UPGRADE": Research( p[1].Text ); break;
			case "SKIRMISH_BUILD_STRUCTURE_FRONT": BuildDefense( p[0].Text, false ); break;
			case "SKIRMISH_BUILD_STRUCTURE_FLANK": BuildDefense( p[0].Text, true ); break;
			case "SKIRMISH_BUILD_BASE_DEFENSE_FRONT": BuildDefense( plan.Defense, false ); break;
			case "SKIRMISH_BUILD_BASE_DEFENSE_FLANK": BuildDefense( plan.Defense, true ); break;
			case "BUILD_TEAM": if ( plans.TryGetValue( p[0].Text, out var wanted ) ) Make( wanted, true ); break;

			case "TEAM_HUNT": foreach ( var unit in members ) battle.Hunt( unit ); break;
			case "TEAM_ATTACK_AREA": if ( AreaNamed( p[1].Text ) is { } target ) foreach ( var unit in members ) battle.Hunt( unit, target ); break;
			case "TEAM_GUARD_AREA": if ( AreaNamed( p[1].Text ) is { } guarded ) foreach ( var unit in members ) battle.Guard( unit, guarded ); break;
			case "TEAM_STOP": foreach ( var unit in members ) battle.Stop( unit ); break;
			case "TEAM_STOP_AND_DISBAND":
				foreach ( var unit in members ) battle.Stop( unit );
				if ( squad is not null ) Merge( squad, everyone );
				break;
			case "TEAM_MERGE_INTO_TEAM":
				if ( squad is not null && plans.TryGetValue( p[1].Text, out var into ) ) Merge( squad, SquadNamed( p[1].Text ) ?? NewSquad( into ) );
				break;
			case "TEAM_SET_ATTITUDE": foreach ( var unit in members ) unit.Attitude = (Attitude)p[1].Integer; break;
			case "TEAM_APPLY_ATTACK_PRIORITY_SET":
				if ( squad is null ) break;
				squad.Plan.Priorities = prioritySets.GetValueOrDefault( p[1].Text );
				foreach ( var unit in members ) unit.Priorities = squad.Plan.Priorities;
				break;
			case "TEAM_AVAILABLE_FOR_RECRUITMENT": if ( squad is not null ) squad.IsRecruitable = p[1].Integer != 0; break;
			case "TEAM_DECREASE_PRIORITY": if ( squad is not null ) squad.Plan.Priority -= squad.Plan.FailureDecrease; break;
			case "TEAM_EXECUTE_SEQUENTIAL_SCRIPT":
				if ( squad is null || !scripts.TryGetValue( p[1].Text, out var script ) ) break;
				foreach ( var unit in members ) battle.Stop( unit );
				Start( squad, script );
				break;
			case "TEAM_GARRISON_NEAREST_BUILDING": GarrisonNearest( squad ); break;
			case "TEAM_MOVE_TOWARDS_NEAREST_OBJECT_TYPE": MoveTowardsNearest( squad, p[1].Text, AreaNamed( p[2].Text ) ); break;
			case "SKIRMISH_MOVE_TO_APPROACH_PATH": if ( Approach( squad, p[1].Text ) is { } near ) battle.MoveGroup( members, new( near.X, near.Y ) ); break;
			case "SKIRMISH_FOLLOW_APPROACH_PATH": if ( Approach( squad, p[1].Text ) is { } start ) battle.Follow( members, start, p[2].Integer != 0 ); break;
			case "TEAM_USE_COMMANDBUTTON_ABILITY": UseButton( members, p[1].Text, 1 ); break;
			case "TEAM_PARTIAL_USE_COMMANDBUTTON": UseButton( SquadNamed( p[1].Text )?.Members.Where( x => x.Alive ).ToArray() ?? [], p[2].Text, p[0].Real / 100 ); break;
			default: Ignored.Add( step.Name ); break;
		}
	}

	void Enable( string name, bool isOn )
	{
		if ( groups.FirstOrDefault( x => x.Source.Name == name ) is { } group ) group.IsActive = isOn;
		if ( scripts.TryGetValue( name, out var script ) ) script.IsActive = isOn;
	}

	void Merge( Squad from, Squad into )
	{
		if ( from == into ) return;
		foreach ( var unit in from.Members.ToArray() ) into.Join( unit );
		Delete( from );
		into.Activate();
	}

	/// <summary>Buys an upgrade that only counts for the unit that has it, or one for its whole side.</summary>
	void UseButton( Unit[] units, string name, float share )
	{
		if ( !buttons.TryGetValue( name, out var button ) || !battle.Upgrades.TryGetValue( button.Upgrade ?? "", out var upgrade ) )
		{
			Ignored.Add( name );
			return;
		}
		var able = units.Where( x => battle.CanResearch( x, upgrade ) is not (MakeAnswer.NotFromHere or MakeAnswer.AlreadyDone or MakeAnswer.Underway) ).ToArray();
		foreach ( var unit in able.Take( (int)(able.Length * share) ) ) battle.Research( unit, upgrade );
	}

	void GarrisonNearest( Squad squad )
	{
		if ( squad?.Members.FirstOrDefault() is not { } leader ) return;
		var soldiers = new Queue<Unit>( squad.Members.Where( x => x.Alive && x.Template.KindOf.Contains( "INFANTRY" ) && !x.Template.KindOf.Contains( "NO_GARRISON" ) ) );
		foreach ( var building in battle.Units.Where( x => x.IsReady && x.Template.GarrisonMax > 0 && (x.Team == team || x.Team == 0) ).OrderBy( x => Vector2.DistanceSquared( x.Position, leader.Position ) ).ToArray() )
			for ( var free = building.Template.GarrisonMax - building.Garrison.Count; free > 0; free-- )
			{
				if ( !soldiers.TryDequeue( out var soldier ) ) return;
				battle.Enter( soldier, building );
			}
	}

	void MoveTowardsNearest( Squad squad, string kind, MapFile.Area area )
	{
		if ( squad is null || area is null || squad.Members.Count == 0 ) return;
		var from = squad.Members[0].Position;
		var kinds = Kinds( kind );
		var nearest = battle.Units.Where( x => x.Alive && kinds.Contains( x.Template.Name, StringComparer.OrdinalIgnoreCase ) && IsIn( area, x ) ).MinBy( x => Vector2.DistanceSquared( x.Position, from ) );
		if ( nearest is not null ) battle.MoveGroup( squad.Members, nearest.Position );
	}
}
