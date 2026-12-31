/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from AIPlayer.cpp, AISkirmishPlayer.cpp, SidesList.cpp and Player.cpp.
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

public enum Difficulty { Easy, Normal, Hard }

/// <summary>
/// A computer player. Its scripts say what they want, and this part builds the base, makes the units and keeps trucks and dozers busy.
/// It pays the same prices as a person, but like the original's its scripts may give it money.
/// </summary>
// shortcut: doesn't mend bridges, spend generals' points or find a dozer to repair with, add each with its feature
public sealed partial class Opponent
{
	const int Second = IniFile.FramesPerSecond, LongestWait = 3 * Second, ChecksEvery = 2 * Second;
	const float NearSupplies = 20 * MapFile.CellSize;

	/// <summary>A building the player means to have. Those that scripts ask for go to the front of the list.</summary>
	sealed class Slot
	{
		public ObjectTemplate What;
		public Vector2 Position;
		public float Angle;
		/// <summary>How many times it may still be built, or -1 for any number.</summary>
		public int Rebuilds;
		public bool IsAutomatic, IsWanted;
		public Unit Building;
		/// <summary>When it was started or lost, 0 for ready to build.</summary>
		public int Stamp;
		/// <summary>For a supply centre: how many trucks it has, -1 before its free one, and how many it wants.</summary>
		public bool HasTrucks;
		public int Trucks, WantedTrucks;
	}

	sealed class Order
	{
		public ObjectTemplate What;
		public Unit Factory;
		public int Count, Done;
		public bool IsRequired, IsTruck;
		public bool IsWaiting => Done < Count && Factory is null;
	}

	/// <summary>A squad being made. Orders are in the order they are looked at.</summary>
	sealed class Making
	{
		public Squad Squad;
		public List<Order> Orders = new();
		public int Started;
		public bool ComesFirst, IsReinforcement;
		public Unit Reinforcement;
	}

	readonly Battle battle;
	readonly MapFile map;
	readonly AiRules rules;
	readonly AiRules.Side plan;
	readonly Dictionary<string, CommandButton> buttons;
	readonly Random random;
	readonly int team, difficulty;
	readonly string side, sideName;
	readonly Squad everyone;
	readonly Vector2 middle;
	readonly float radius;

	readonly List<Slot> slots = new();
	readonly List<Making> making = new(), ready = new();
	readonly List<(Unit Building, Unit Unit, int Frame)> produced = new();
	readonly List<Unit> gone = new();
	readonly Dictionary<int, int> starts = new();
	readonly ObjectTemplate[] truckKinds, dozerKinds;

	bool canBuild = true, canMakeUnits = true, mayBuild, mayMakeTeam;
	int structureTimer = 2, buildDelay, teamTimer = 2, teamDelay, nextEnemyCheck;
	int flankDefenses, frontDefenses;
	readonly float[] flankAngles = new float[4], frontAngles = new float[2];
	Unit lastWarehouse;

	/// <summary>The player it's fighting now.</summary>
	int? CurrentEnemy;

	public Opponent( Battle battle, MapFile map, AiRules rules, ScriptFile scripts, Dictionary<string, CommandButton> buttons, Unit commandCenter, Difficulty difficulty = Difficulty.Normal, int seed = 1 )
	{
		(this.battle, this.map, this.rules, this.buttons, team, this.difficulty) = (battle, map, rules, buttons, commandCenter.Team, (int)difficulty);
		random = new Random( seed );
		battle.Computers.Add( team );
		battle.AiRules = rules;
		side = commandCenter.Template.Side;
		sideName = $"Skirmish{side}";
		plan = rules.Sides[side];
		truckKinds = battle.Objects.Values.Where( x => x.KindOf.Contains( "HARVESTER" ) ).ToArray();
		dozerKinds = battle.Objects.Values.Where( x => x.KindOf.Contains( "DOZER" ) ).ToArray();

		// The plan is laid out around its own command centre and turned 135 degrees. The buildings' own angles stay
		var center = plan.Buildings.Last( x => Find( x.Name )?.KindOf.Contains( "COMMANDCENTER" ) == true );
		var turn = Matrix3x2.CreateRotation( 3 * MathF.PI / 4 );
		foreach ( var item in plan.Buildings.Where( x => Find( x.Name ) is not null ) )
		{
			var what = Find( item.Name );
			var isThere = item.IsThere || what.KindOf.Contains( "COMMANDCENTER" );
			slots.Add( new Slot
			{
				What = what, Position = commandCenter.Position + Vector2.Transform( item.Position - center.Position, turn ), Angle = item.Angle, IsAutomatic = item.IsAutomatic,
				// The first time it's built counts as well
				Rebuilds = isThere || item.Rebuilds < 0 ? item.Rebuilds : item.Rebuilds + 1,
				Building = item == center ? commandCenter : null
			} );
		}
		middle = slots.Aggregate( Vector2.Zero, ( sum, x ) => sum + x.Position ) / slots.Count;
		radius = slots.Max( x => (Vector2.Abs( x.Position - middle ) + new Vector2( RadiusOf( x.What ) * 0.4f )).Length() );

		if ( !scripts.Players.TryGetValue( sideName, out var player ) ) throw new ArgumentException( $"The game has no skirmish scripts for {side}" );
		LoadScripts( player );
		if ( !plans.TryGetValue( $"team{sideName}", out var ours ) ) plans[$"team{sideName}"] = ours = new SquadPlan( new() { ["teamName"] = $"team{sideName}", ["teamIsSingleton"] = true }, map.Waypoints );
		everyone = NewSquad( ours );
		(everyone.IsDefault, everyone.IsActive) = (true, true);
		foreach ( var unit in battle.Owned( team ).ToArray() ) everyone.Join( unit );

		battle.Added += unit => { if ( unit.Team == team ) everyone.Join( unit ); };
		battle.Produced += ( building, unit ) => { if ( building.Team == team ) produced.Add( (building, unit, battle.Frame) ); };
		battle.Built += OnBuilt;
		battle.Researched += ( building, upgrade ) => { if ( building.Team == team && !upgrade.IsForOne ) built.Add( upgrade.Name ); };
		battle.Died += ( unit, _ ) => { if ( unit.Squad?.Members.Contains( unit ) == true && unit.Team == team ) gone.Add( unit ); };
		battle.Removed += unit => { if ( unit.Team == team ) unit.Squad?.Members.Remove( unit ); };
	}

	ObjectTemplate Find( string name ) => battle.Objects.GetValueOrDefault( name ?? "" );
	static float RadiusOf( ObjectTemplate what ) => what.Geometry == "BOX" ? new Vector2( what.MajorRadius, what.MinorRadius ).Length() : what.MajorRadius;
	bool IsOurs( Unit unit ) => unit is { Alive: true } && unit.Team == team;

	Squad NewSquad( SquadPlan plan )
	{
		if ( plan.IsSingleton && plan.Squads.FirstOrDefault() is { } only )
		{
			if ( plan.ExecutesActions ) ActFor( null, ActionsOf( plan ) );
			return only;
		}
		var squad = new Squad( plan, difficulty == (int)Difficulty.Easy );
		plan.Squads.Insert( 0, squad );
		if ( plan.ExecutesActions ) ActFor( null, ActionsOf( plan ) );
		return squad;
	}

	List<ScriptFile.Step> ActionsOf( SquadPlan plan ) => scripts.GetValueOrDefault( plan.Condition )?.Source.Actions ?? new();

	/// <summary>Call after every step of the battle.</summary>
	public void Step()
	{
		foreach ( var unit in gone )
		{
			if ( unit.Squad is not { } squad ) continue;
			CallFor( squad, squad.Plan.OnUnitDestroyed );
			squad.Members.Remove( unit );
		}
		gone.Clear();
		RunScripts();

		// A step late, because an order for a supply centre's free truck is only made once the centre is there
		foreach ( var (building, unit, frame) in produced.ToArray() ) if ( frame < battle.Frame && unit.Alive ) OnProduced( building, unit );
		produced.RemoveAll( x => x.Frame < battle.Frame );

		CheckBase();
		CheckReady();
		CheckMaking();
		CheckTeams();
		RunHooks();
	}

	// ---- Enemies

	int? EnemyTeam
	{
		get
		{
			if ( battle.Frame >= nextEnemyCheck )
			{
				nextEnemyCheck = battle.Frame + 5 * Second;
				ChooseEnemy();
			}
			return CurrentEnemy ?? battle.Units.Where( x => x.Team != 0 && x.Team != team && !battle.Computers.Contains( x.Team ) ).Select( x => (int?)x.Team ).FirstOrDefault();
		}
	}

	bool IsInBadShape( int player ) => !battle.Owned( player ).Any( x => !x.IsStructure ) || !battle.Owned( player ).Any( x => x.IsDozer || x.Template.Economy.CreatePoint is not null );

	// shortcut: doesn't spread several computer players over several enemies, add it when more than two can play
	void ChooseEnemy()
	{
		if ( CurrentEnemy is { } now && !IsInBadShape( now ) ) return;
		const float huge = 1e10f;
		var best = battle.Units.Where( x => x.Alive && x.Team != 0 && x.Team != team ).Select( x => x.Team ).Distinct().Order()
			.Select( x => (Team: x, Distance: IsInBadShape( x ) ? huge / 2 : Vector2.DistanceSquared( MiddleOf( x ), middle )) ).OrderBy( x => x.Distance ).ToArray();
		if ( best.Length > 0 ) CurrentEnemy = best[0].Team;
	}

	/// <summary>The middle of the ground a player's buildings cover.</summary>
	Vector2 MiddleOf( int player )
	{
		var places = battle.Owned( player ).Where( x => x.IsStructure ).Select( x => x.Position ).ToArray();
		return places.Length == 0 ? Vector2.Zero : (places.Aggregate( Vector2.Min ) + places.Aggregate( Vector2.Max )) / 2;
	}

	/// <summary>The number of the start position a player has, as in the names of a map's paths and areas.</summary>
	int StartOf( int? player )
	{
		if ( player is not { } who ) return 0;
		if ( starts.TryGetValue( who, out var start ) ) return start;
		if ( battle.Owned( who ).FirstOrDefault( x => x.Template.KindOf.Contains( "COMMANDCENTER" ) ) is not { } center ) return 0;
		const string before = "Player_", after = "_Start";
		var nearest = map.Waypoints.Where( x => x.Name.StartsWith( before ) && x.Name.EndsWith( after ) ).MinBy( x => Vector2.DistanceSquared( new( x.X, x.Y ), center.Position ) );
		return starts[who] = nearest is not null && int.TryParse( nearest.Name[before.Length..^after.Length], out var number ) ? number : 0;
	}

	// ---- The base

	void CheckBase()
	{
		if ( !canBuild ) return;
		if ( !mayBuild )
		{
			if ( --structureTimer <= 0 ) (mayBuild, buildDelay) = (true, 0);
			structureTimer = Math.Min( structureTimer, LongestWait );
		}
		if ( --buildDelay >= 1 ) return;
		if ( mayBuild ) BuildBase();
		if ( buildDelay < 1 ) buildDelay = ChecksEvery;
	}

	void BuildBase()
	{
		Slot next = null, power = null;
		var isShort = !battle.HasPower( team );
		var isPowerComing = false;
		foreach ( var slot in slots.ToArray() )
		{
			var isPower = slot.What.KindOf.Contains( "FS_POWER" ) && !slot.What.KindOf.Contains( "CASH_GENERATOR" );
			if ( slot.Building is { } building )
			{
				if ( !IsOurs( building ) )
				{
					(slot.Building, slot.Stamp) = (null, battle.Frame + 1);
					// Taken by someone else, and still there
					if ( building.Alive ) continue;
				}
				else if ( building.IsUnderConstruction )
				{
					isPowerComing |= isPower;
					if ( !battle.Units.Any( x => IsOurs( x ) && x.Work == building ) )
					{
						OrderDozer();
						if ( FindDozer( building.Position ) is { } helper ) battle.Help( helper, building );
						continue;
					}
				}
			}

			if ( slot.Building is null && slot.Stamp > 0 )
			{
				if ( slot.Stamp + rules.RebuildSeconds * Second > battle.Frame ) continue;
				slot.Stamp = 0;
			}
			if ( slot.Building is not null || !IsSafe( slot.Position, slot.What ) ) continue;

			if ( slot.IsWanted && next is not { IsWanted: true } ) next = slot;
			if ( isPower && power is null && (isShort || slot.IsAutomatic) ) power = slot;
			if ( !slot.IsAutomatic ) continue;

			if ( FindDozer( slot.Position ) is not { } dozer )
			{
				if ( isShort ) OrderDozer();
				continue;
			}
			// The original asks about the building it has picked so far, so nothing is built automatically unless something else is wanted
			if ( next is null || battle.CanMake( dozer, next.What ) != MakeAnswer.Ok ) continue;
		}

		if ( power is not null && power.What != next?.What && !isPowerComing ) next = power;
		if ( next is null || Build( next ) is not { } started ) return;

		(next.Building, next.Stamp) = (started, battle.Frame + 1);
		if ( next.Rebuilds > 0 ) next.Rebuilds--;
		mayBuild = false;
		structureTimer = Wait( rules.StructureSeconds, rules.StructuresPoor, rules.StructuresWealthy );
	}

	/// <summary>Frames to the next one, longer when poor and shorter when rich.</summary>
	int Wait( float seconds, float poor, float wealthy )
	{
		var money = battle.MoneyOf( team );
		var frames = (int)(seconds * Second);
		return money < rules.Poor ? (int)(frames / poor) : money > rules.Wealthy ? (int)(frames / wealthy) : frames;
	}

	/// <summary>No enemy in sight of a place, other than trucks, dozers and the like.</summary>
	bool IsSafe( Vector2 position, ObjectTemplate what )
	{
		var reach = rules.SafeDistance + RadiusOf( what );
		return !battle.Units.Any( x => x.Alive && x.Inside is null && x.Team != 0 && x.Team != team && !x.Template.KindOf.Contains( "HARVESTER" ) && !x.IsDozer
			&& Vector2.Distance( position, x.Position ) - x.Radius <= reach );
	}

	bool IsSupplySafe( int cash ) => FindSupplies( cash ) is not { } source || IsSafe( source.Position, source.Template );

	Unit Build( Slot slot )
	{
		var what = slot.What;
		if ( FindDozer( slot.Position ) is not { } dozer || battle.MoneyOf( team ) < what.BuildCost ) return null;
		if ( battle.CanMake( dozer, what ) is not MakeAnswer.Ok || battle.IsEnemyInWay( what, slot.Position, slot.Angle, team ) ) return null;

		var reach = battle.Paths.Reach( dozer.Position );
		bool Fits( Vector2 at ) => battle.CanPlace( what, at, slot.Angle, team ) == PlaceAnswer.Ok && reach( at );
		var place = Fits( slot.Position ) ? slot.Position : Around( slot.Position, 120 * MapFile.CellSize, 4 * MapFile.CellSize, 2 * MapFile.CellSize, false, Fits ) ?? slot.Position;
		// The original cheats here too
		if ( !reach( place ) ) dozer.Position = place;
		return battle.StartBuilding( dozer, what, place, slot.Angle );
	}

	/// <summary>
	/// The first place that will do on ever larger squares around one: along the bottom and top, then up the left and right.
	/// When building, the original misses that a place on the top or right was good, unless it's the last one on its side.
	/// </summary>
	static Vector2? Around( Vector2 center, float limit, float grow, float step, bool stopsAtOnce, Func<Vector2, bool> fits )
	{
		for ( var size = stopsAtOnce ? 0 : grow / 2; stopsAtOnce ? size < limit : size - grow / 2 < limit; size += grow )
		{
			var half = size / 2;
			for ( var isUp = false; ; isUp = true )
			{
				Vector2? found = null;
				for ( var along = -half + (stopsAtOnce ? 0 : step / 2); along <= half + (stopsAtOnce ? 0 : step / 2); along += step )
				{
					var near = center + (isUp ? new Vector2( -half, along ) : new Vector2( along, -half ));
					if ( fits( near ) ) return near;
					var far = near + (isUp ? new Vector2( size, 0 ) : new Vector2( 0, size ));
					found = fits( far ) ? far : null;
					if ( stopsAtOnce && found is not null ) return found;
				}
				if ( found is not null ) return found;
				if ( isUp ) break;
			}
		}
		return null;
	}

	/// <summary>A script wants one of the buildings in the plan.</summary>
	void AskFor( string name )
	{
		if ( slots.FirstOrDefault( x => x.What == Find( name ) && x.Building is not { Alive: true } && !x.IsWanted ) is not { } slot ) return;
		slot.IsWanted = true;
		buildDelay = 0;
	}

	void AddWanted( ObjectTemplate what, Vector2 position ) => slots.Insert( 0, new Slot { What = what, Position = position, Angle = what.PlacementAngle, Rebuilds = 1, IsAutomatic = true, IsWanted = true } );

	/// <summary>
	/// Defences go on a circle around the base. In front, the first faces the way the enemy comes and the others go left and right of it in turn.
	/// On the flanks they alternate between the two other ways in.
	/// </summary>
	void BuildDefense( string name, bool isFlank )
	{
		if ( Find( name ) is not { } what ) return;
		while ( true )
		{
			var isLeft = (flankDefenses & 1) != 0;
			var path = isFlank ? isLeft ? "Flank" : "Backdoor" : "Center";
			Vector2 goal;
			if ( NearestOnPath( middle, $"{path}{StartOf( team )}" ) is { } waypoint ) goal = new( waypoint.X, waypoint.Y );
			else if ( isFlank ) return;
			else goal = MiddleOf( EnemyTeam ?? 0 );

			var distance = radius + rules.DefenseDistance;
			var offset = Vector2.Normalize( goal - middle ) * distance;
			var step = MathF.Tau * (RadiusOf( what ) * 4 / (MathF.Tau * distance));
			var (angles, first, turn) = isFlank ? (flankAngles, isLeft ? 0 : 2, flankDefenses >> 1) : (frontAngles, 0, frontDefenses);
			float angle;
			if ( (turn & 1) != 0 ) angle = angles[first + 1] -= step;
			else
			{
				angle = angles[first];
				angles[first] += step;
			}
			if ( angle > MathF.PI / 3 ) return;

			var place = middle + Vector2.Transform( offset, Matrix3x2.CreateRotation( angle ) );
			if ( isFlank ) flankDefenses++;
			else frontDefenses++;
			if ( battle.CanPlace( what, place, what.PlacementAngle, team ) != PlaceAnswer.Ok ) continue;
			AddWanted( what, place );
			return;
		}
	}

	/// <summary>A pile of supplies with no centre of ours by it, not too near the enemy.</summary>
	Unit FindSupplies( int cash )
	{
		Vector2? enemy = EnemyTeam is { } who ? MiddleOf( who ) : null;
		do
		{
			var best = battle.Units.Where( x => x.Alive && x.IsStructure && x.Template.Economy.IsSupplySource && x.Boxes * battle.Rules.BoxValue >= cash && (x.Team == 0 || x.Team == team)
				&& !battle.Owned( team ).Any( y => y.Template.KindOf.Contains( "CASH_GENERATOR" ) && Vector2.Distance( x.Position, y.Position ) - y.Radius <= NearSupplies + x.Radius )
				&& (enemy is not { } at || Vector2.DistanceSquared( x.Position, middle ) * 0.4f <= Vector2.DistanceSquared( x.Position, at ) * 0.6f) )
				.MinBy( x => Vector2.DistanceSquared( x.Position, middle ) );
			if ( best is not null ) return best;
			cash /= 2;
		} while ( cash > 100 );
		return null;
	}

	/// <summary>Puts a supply centre by some supplies, or a defence on the enemy's side of the last ones.</summary>
	void BuildBySupplies( int cash, string name )
	{
		if ( Find( name ) is not { } what ) return;
		var source = FindSupplies( cash );
		var isCenter = what.KindOf.Contains( "CASH_GENERATOR" );
		if ( !isCenter && lastWarehouse is { Alive: true } ) source = lastWarehouse;
		if ( source is null ) return;

		var from = isCenter ? middle : MiddleOf( EnemyTeam ?? 0 );
		var place = source.Position - Vector2.Normalize( source.Position - from ) * (isCenter ? 3 * MapFile.CellSize : source.Radius);
		if ( battle.CanPlace( what, place, what.PlacementAngle, team ) is PlaceAnswer.InTheWay or PlaceAnswer.NearSupplies )
			place = Around( place, 2 * NearSupplies, 2 * MapFile.CellSize, MapFile.CellSize, true, at => battle.CanPlace( what, at, what.PlacementAngle, team ) == PlaceAnswer.Ok ) ?? place;
		AddWanted( what, place );
		lastWarehouse = source;
	}

	void OnBuilt( Unit building, Unit dozer )
	{
		if ( building.Team != team ) return;
		(teamDelay, buildDelay) = (0, 0);
		if ( slots.FirstOrDefault( x => x.Building == building ) is { } slot ) CheckSupplyCenter( slot );
	}

	void CheckSupplyCenter( Slot slot )
	{
		if ( !slot.What.Economy.IsSupplyCenter ) return;
		// One more, for the free truck
		(slot.HasTrucks, slot.Trucks, slot.WantedTrucks) = (true, -1, plan.Trucks[difficulty] + 1);
	}

	/// <summary>Buys an upgrade for the whole side.</summary>
	void Research( string name )
	{
		if ( !battle.Upgrades.TryGetValue( name, out var upgrade ) || upgrade.IsForOne ) return;
		foreach ( var slot in slots ) if ( IsOurs( slot.Building ) && battle.Research( slot.Building, upgrade ) == MakeAnswer.Ok ) return;
	}

	// ---- Dozers and trucks

	Unit FindDozer( Vector2 near )
	{
		var dozers = battle.Owned( team ).Where( x => x.IsDozer ).ToArray();
		if ( dozers.Length == 0 ) OrderDozer();
		var free = dozers.Where( x => x.Work is not { IsUnderConstruction: true } ).ToArray();
		return free.Where( x => x.Work is null && x.Clearing is null ).MinBy( x => Vector2.DistanceSquared( x.Position, near ) ) ?? free.FirstOrDefault();
	}

	void OrderDozer()
	{
		if ( making.Any( x => x.Orders.Any( order => order.What.KindOf.Contains( "DOZER" ) ) ) ) return;
		if ( dozerKinds.FirstOrDefault( x => FindFactory( x, true ) is not null ) is not { } what ) return;
		var order = new Order { What = what, Count = 1, IsRequired = true };
		making.Insert( 0, new Making { Squad = everyone, Orders = [order], Started = battle.Frame, ComesFirst = true } );
		teamDelay = 0;
		StartTraining( order, true );
	}

	void OrderTruck()
	{
		if ( making.Any( x => x.Orders.Any( order => order.IsTruck ) ) ) return;
		var trucks = battle.Owned( team ).Where( x => x.Template.Economy.IsTruck ).ToArray();
		foreach ( var slot in slots )
		{
			if ( !slot.HasTrucks ) continue;
			var center = IsOurs( slot.Building ) ? slot.Building : null;
			if ( slot.Trucks >= slot.WantedTrucks )
			{
				if ( center is null || !battle.Units.Any( x => x.Alive && x.Template.Economy.IsSupplySource && x.Boxes > 0 && x.Team == 0 && Vector2.Distance( x.Position, center.Position ) - x.Radius <= NearSupplies + center.Radius ) ) continue;
				CheckSupplyCenter( slot );
				var own = trucks.Where( x => x.PreferredDock == center ).ToArray();
				foreach ( var truck in own ) if ( !truck.Hauling ) battle.Haul( truck, center );
				slot.Trucks = own.Length;
				continue;
			}

			if ( center is not null && trucks.FirstOrDefault( x => x.PreferredDock is not { Alive: true } && x.Hauling ) is { } loose )
			{
				slot.Trucks++;
				battle.Haul( loose, center );
				return;
			}
			if ( trucks.Length >= slot.WantedTrucks * 3 ) continue;
			if ( truckKinds.Select( x => (What: x, Factory: FindFactory( x, false )) ).FirstOrDefault( x => x.Factory is not null ) is not (not null, not null) found ) continue;

			var order = new Order { What = found.What, Count = 1, IsRequired = true, IsTruck = true };
			making.Insert( 0, new Making { Squad = everyone, Orders = [order], Started = battle.Frame, ComesFirst = true } );
			teamDelay = 0;
			if ( slot.Trucks == -1 ) (order.Factory, slot.Trucks) = (found.Factory, 0);
			else StartTraining( order, true );
			return;
		}
	}

	// ---- Making units

	Unit FindFactory( ObjectTemplate what, bool busyWillDo )
	{
		Unit busy = null;
		foreach ( var slot in slots )
		{
			if ( slot.Building is not { Alive: true } factory ) continue;
			if ( factory.Team != team )
			{
				slot.Building = null;
				continue;
			}
			if ( !factory.IsReady || battle.CanMake( factory, what ) is MakeAnswer.NotFromHere or MakeAnswer.Missing or MakeAnswer.TooMany ) continue;
			if ( factory.Queue.Count == 0 ) return factory;
			busy = factory;
		}
		return busyWillDo ? busy : null;
	}

	bool StartTraining( Order order, bool busyWillDo )
	{
		if ( FindFactory( order.What, busyWillDo ) is not { } factory || battle.Train( factory, order.What ) != MakeAnswer.Ok ) return false;
		order.Factory = factory;
		return true;
	}

	void OnProduced( Unit factory, Unit unit )
	{
		var isTruck = false;
		foreach ( var item in making )
		{
			if ( item.Orders.FirstOrDefault( x => x.Factory == factory && x.Done < x.Count && x.What == unit.Template ) is not { } order ) continue;
			order.Done++;
			order.Factory = null;
			item.Squad.Join( unit );
			if ( item.IsReinforcement ) item.Reinforcement = unit;
			if ( item.Squad.Plan.Home is { } home ) battle.Move( unit, home );
			if ( unit.Template.Economy.IsTruck )
			{
				isTruck = order.IsTruck;
				if ( !isTruck ) battle.Stop( unit );
				else foreach ( var slot in slots )
				{
					if ( !slot.HasTrucks || slot.WantedTrucks <= slot.Trucks || !IsOurs( slot.Building ) ) continue;
					slot.Trucks++;
					battle.Haul( unit, slot.Building );
				}
			}
			break;
		}
		if ( !isTruck && unit.IsDozer ) (buildDelay, structureTimer) = (0, 1);
		teamDelay = 0;
	}

	void CheckTeams()
	{
		if ( !canMakeUnits ) return;
		if ( !mayMakeTeam )
		{
			if ( --teamTimer <= 0 ) (mayMakeTeam, teamDelay) = (true, 0);
			teamTimer = Math.Min( teamTimer, LongestWait );
		}
		if ( --teamDelay >= 1 ) return;
		TrainQueued();
		if ( mayMakeTeam && ChooseTeam() ) TrainQueued();
		teamDelay = ChecksEvery;
	}

	void TrainQueued()
	{
		OrderTruck();
		foreach ( var item in making.ToArray() )
		{
			foreach ( var order in item.Orders )
			{
				var home = item.Squad.Plan.Home ?? middle;
				while ( order.IsWaiting && Recruit( item.Squad, order.What, home, rules.RecruitDistance ) is { } recruit )
				{
					order.Done++;
					item.Squad.Join( recruit );
					battle.Move( recruit, home );
				}
				if ( order.IsWaiting ) StartTraining( order, item.ComesFirst );
				else if ( !IsOurs( order.Factory ) ) order.Factory = null;
			}
		}
	}

	/// <summary>Someone from a less important squad to join another.</summary>
	Unit Recruit( Squad squad, ObjectTemplate what, Vector2 home, float reach )
	{
		Unit recruit = null;
		var nearest = reach * reach;
		foreach ( var unit in battle.Owned( team ) )
		{
			if ( unit.Template != what || unit.Inside is not null || unit.Squad is not { IsActive: true } from || from.Plan.Priority >= squad.Plan.Priority ) continue;
			if ( !(from.IsRecruitable ?? (from.IsDefault || from.Plan.IsRecruitable)) ) continue;
			var distance = Vector2.DistanceSquared( home, unit.Position );
			if ( distance > nearest && !(from.IsDefault && recruit is null) ) continue;
			(recruit, nearest) = (unit, distance);
		}
		return recruit;
	}

	(bool IsPossible, bool NeedsMoney) CanMake( SquadPlan squad, bool needsIdleFactory )
	{
		var isAnyIdle = false;
		var cost = 0;
		foreach ( var (name, min, max) in squad.Units )
		{
			if ( Find( name ) is not { } what ) continue;
			if ( FindFactory( what, true ) is null ) return (false, false);
			isAnyIdle |= FindFactory( what, false ) is not null;
			cost += (int)(what.BuildCost * ((max + min) / 2f));
		}
		if ( battle.MoneyOf( team ) < (int)(cost * rules.TeamMoneyShare) ) return (false, true);
		return (isAnyIdle || !needsIdleFactory, false);
	}

	/// <summary>When a kind of squad is wanted is up to one of the scripts, tried again after its delay.</summary>
	bool IsWanted( SquadPlan squad )
	{
		if ( !scripts.TryGetValue( squad.Condition, out var script ) || !script.Source.Difficulties[difficulty] ) return false;
		if ( squad.WasTried && battle.Frame < squad.NextTry ) return false;
		if ( squad.WasTried && script.Source.Delay > 0 ) squad.NextTry = battle.Frame + script.Source.Delay * Second;
		squad.WasTried = true;
		return IsTrue( script.Source, null );
	}

	bool ChooseTeam()
	{
		var good = plans.Values.Where( x => IsWanted( x ) && x.Squads.Count < x.MaxInstances && making.All( y => y.Squad.Plan != x ) && CanMake( x, true ).IsPossible ).ToArray();
		var highest = good.Length > 0 ? good.Max( x => x.Priority ) : -99999;
		if ( Reinforce( highest ) ) return true;
		if ( good.Length == 0 ) return false;

		var best = good.Where( x => x.Priority == highest ).ToArray();
		Make( best[random.Next( best.Length )], false );
		mayMakeTeam = false;
		teamTimer = Wait( rules.TeamSeconds, rules.TeamsPoor, rules.TeamsWealthy );
		return true;
	}

	/// <summary>Makes one more for the most important squad that is short of something, if that matters more than a new squad.</summary>
	bool Reinforce( int priority )
	{
		Squad best = null;
		ObjectTemplate missing = null;
		foreach ( var squadPlan in plans.Values.Where( x => x.Reinforces && making.All( y => y.Squad.Plan != x ) ) )
		{
			// Later ones of the same plan have to matter more as well, which they can't
			if ( squadPlan.Priority <= priority ) continue;
			foreach ( var squad in squadPlan.Squads.Where( x => x.HasUnits ) )
				foreach ( var (name, _, max) in squadPlan.Units )
					if ( Find( name ) is { } what && squad.Members.Count( x => x.Template == what ) < max && FindFactory( what, false ) is not null )
						(best, missing, priority) = (squad, what, squadPlan.Priority);
		}
		if ( best is null ) return false;

		var order = new Order { What = missing, Count = 1, IsRequired = true };
		var item = new Making { Squad = best, Orders = [order], Started = battle.Frame, IsReinforcement = true };
		making.Insert( 0, item );
		if ( Recruit( best, missing, best.Members.FirstOrDefault()?.Position ?? middle, rules.RecruitDistance ) is { } recruit )
		{
			order.Done = 1;
			best.Join( recruit );
			item.Reinforcement = recruit;
			battle.Stop( recruit );
		}
		else StartTraining( order, false );
		teamDelay = 0;
		return true;
	}

	void Make( SquadPlan squad, bool comesFirst )
	{
		if ( !canMakeUnits || (comesFirst && squad.IsSingleton && squad.Squads.Any( x => x.Members.Count > 0 )) ) return;
		if ( CanMake( squad, false ) is (false, false) ) return;

		var orders = new List<Order>();
		foreach ( var (name, min, max) in squad.Units ) if ( Find( name ) is { } what && max > min ) orders.Insert( 0, new Order { What = what, Count = max - min } );
		foreach ( var (name, min, _) in squad.Units ) if ( Find( name ) is { } what ) orders.Insert( 0, new Order { What = what, Count = min, IsRequired = true } );
		if ( orders.Count == 0 ) return;

		var item = new Making { Orders = orders, Started = battle.Frame, ComesFirst = comesFirst };
		if ( comesFirst ) making.Insert( 0, item );
		else making.Add( item );
		item.Squad = NewSquad( squad );
		teamDelay = 0;
		if ( squad.ExecutesActions ) ActFor( item.Squad, ActionsOf( squad ) );
	}

	void CheckMaking()
	{
		foreach ( var item in making.ToArray() )
		{
			var wait = item.Squad.Plan.InitialIdleFrames;
			if ( wait < 1 || battle.Frame <= item.Started + wait ) continue;
			if ( item.Orders.Any( x => x.IsRequired && x.Done < x.Count ) )
			{
				making.Remove( item );
				foreach ( var unit in item.IsReinforcement || item.Squad.IsDefault ? [] : item.Squad.Members.ToArray() ) everyone.Join( unit );
				if ( !item.IsReinforcement && !item.Squad.IsDefault && !item.Squad.Plan.IsSingleton ) Delete( item.Squad );
				ClearFlags();
			}
			else if ( item.Orders.All( x => x.Factory is null ) )
			{
				making.Remove( item );
				ready.Insert( 0, item );
			}
		}

		foreach ( var item in making.ToArray() )
		{
			if ( item.Orders.All( x => x.Done >= x.Count ) )
			{
				making.Remove( item );
				ready.Insert( 0, item );
			}
			else if ( item.Squad.Plan.ExecutesActions && item.Squad.Members.Any( x => x.Alive && !x.IsStructure && x.IsIdle ) ) ActFor( item.Squad, ActionsOf( item.Squad.Plan ) );
		}
	}

	/// <summary>A squad starts once everyone in it has arrived, or after a minute.</summary>
	void CheckReady()
	{
		foreach ( var item in ready.ToArray() )
		{
			var squad = item.Squad;
			var isExpired = item.Started + 60 * Second < battle.Frame;
			var isIdle = item.IsReinforcement ? item.Reinforcement is not { Alive: true } one || one.IsIdle : squad.IsIdle;
			var isReady = isIdle || (squad.Plan.ExecutesActions && ActionsOf( squad.Plan ).Count > 0 && squad.Members.Any( x => x.Alive && !x.IsStructure && x.IsIdle ));
			if ( !isReady && !isExpired ) continue;

			ready.Remove( item );
			if ( !item.IsReinforcement )
			{
				squad.Activate();
				ClearFlags();
			}
			else if ( item.Reinforcement is { Alive: true } unit && squad.Members.FirstOrDefault( x => x != unit && x.Alive ) is { } other ) battle.Catch( unit, other );
		}
	}

	/// <summary>The scripts wait for these before asking for another team.</summary>
	void ClearFlags()
	{
		foreach ( var name in new[] { "USA Team is Building", "USA Air Team Is Building", "USA Inf Team Is Building", "China Team is Building", "China Air Team Is Building", "China Inf Team Is Building", "GLA Team is Building", "GLA Inf Team is Building" } ) flags[name] = false;
	}
}
