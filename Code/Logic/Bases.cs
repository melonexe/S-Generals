/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from BuildAssistant.cpp, ThingTemplate.cpp, Energy.cpp, ProductionPrerequisite.cpp, ProductionUpdate.cpp, DozerAIUpdate.cpp, SupplyTruckAIUpdate.cpp and ResourceGatheringManager.cpp.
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

public enum MakeAnswer { Ok, NotFromHere, Missing, NoMoney, QueueFull, TooMany, AlreadyDone, Underway }
public enum PlaceAnswer { Ok, BadGround, NotFlat, InTheWay, NearSupplies, NoWay }

public sealed partial class Unit
{
	public sealed class Job
	{
		/// <summary>One of these is null.</summary>
		public ObjectTemplate Template;
		public UpgradeTemplate Upgrade;
		public int Cost => Upgrade?.Cost ?? Template.BuildCost;
		public int Left, Frames;
		/// <summary>From 0 to 1.</summary>
		public float Done;
	}

	/// <summary>Percent built. Goes back down, and below 0, while a building is sold.</summary>
	public float Construction = 100;
	public int SoldFrame = -1;
	public bool IsSold => SoldFrame >= 0;
	public bool IsUnderConstruction => !IsSold && Construction < 100;
	public bool IsReady => Alive && !IsSold && Construction >= 100;
	public bool IsStructure => Template.KindOf.Contains( "STRUCTURE" );
	public bool IsDozer => Template.KindOf.Contains( "DOZER" );

	/// <summary>What a dozer is building or repairing, and whether it has got there.</summary>
	public Unit Work;
	public bool IsWorking;
	/// <summary>Where a dozer stands to do it, and goes back to when it's done.</summary>
	public Vector2 WorkPlace;

	/// <summary>What a building is training, in order.</summary>
	public readonly List<Job> Queue = new();
	public Vector2? Rally;
	internal int NextExitFrame, DoorOpened = -1, DoorWaiting = -1, DoorClosed = -1, LastMadeFrame = -1;

	/// <summary>Supply boxes in a truck or left at a source.</summary>
	public int Boxes;
	/// <summary>True while a truck fetches supplies by itself.</summary>
	public bool Hauling;
	internal Unit Dock, PreferredDock, Docker;
	/// <summary>Just outside the door of the building it was made in.</summary>
	internal Vector2? Exit;
	internal int NextDockFrame;

	public Vector2 ToWorld( Vector2 local ) => Position + Facing * local.X + new Vector2( -Facing.Y, Facing.X ) * local.Y;

	/// <summary>Distance from a point to the edge of what the unit stands on, or 0 inside it.</summary>
	public float DistanceTo( Vector2 point )
	{
		var offset = point - Position;
		if ( Template.Geometry != "BOX" ) return MathF.Max( 0, offset.Length() - Template.MajorRadius );
		var along = MathF.Abs( Vector2.Dot( offset, Facing ) ) - Template.MajorRadius;
		var across = MathF.Abs( offset.X * Facing.Y - offset.Y * Facing.X ) - Template.MinorRadius;
		return new Vector2( MathF.Max( along, 0 ), MathF.Max( across, 0 ) ).Length();
	}

	IEnumerable<string> BaseConditions( int frame )
	{
		if ( IsSold && Construction <= 0 ) yield return "SOLD";
		else if ( IsUnderConstruction && Construction <= 0 ) yield return "AWAITING_CONSTRUCTION";
		else if ( Construction < 100 )
		{
			yield return "PARTIALLY_CONSTRUCTED";
			yield return "ACTIVELY_BEING_CONSTRUCTED";
		}
		if ( Garrison.Count > 0 ) yield return "GARRISONED";
		if ( IsWorking ) yield return "ACTIVELY_CONSTRUCTING";
		if ( DoorOpened >= 0 ) yield return "DOOR_1_OPENING";
		if ( DoorWaiting >= 0 ) yield return "DOOR_1_WAITING_OPEN";
		if ( DoorClosed >= 0 ) yield return "DOOR_1_CLOSING";
		if ( LastMadeFrame >= 0 && frame - LastMadeFrame <= Template.Economy.CompleteFrames ) yield return "CONSTRUCTION_COMPLETE";
	}
}

// shortcut: nothing flattens the ground under a building or keeps factory exits clear of each other, add both when bases get crowded
public sealed partial class Battle
{
	const int FramesBeforeSelling = 45, FramesToSell = 90;
	const float DockReach = 2, WorkReach = 70, WorkSlop = 15;

	public GameRules Rules { get; init; } = new();
	public Dictionary<string, ObjectTemplate> Objects { get; init; } = new();
	/// <summary>Command set name to what its buttons can make.</summary>
	public Dictionary<string, HashSet<string>> Makes { get; init; } = new();

	public event Action<Unit> Added;
	/// <summary>Gone without dying: sold, cancelled or used up.</summary>
	public event Action<Unit> Removed;
	/// <summary>Building, dozer.</summary>
	public event Action<Unit, Unit> Built;
	public event Action<Unit> Trained;
	/// <summary>Building, unit. Every unit that comes out of a building, the free ones too.</summary>
	public event Action<Unit, Unit> Produced;
	/// <summary>Truck, amount.</summary>
	public event Action<Unit, int> Earned;

	readonly Dictionary<int, int> money = new();
	public int MoneyOf( int team ) => money.GetValueOrDefault( team, Rules.StartingCash );
	internal void Pay( int team, int amount ) => money[team] = MoneyOf( team ) + amount;

	internal IEnumerable<Unit> Owned( int team ) => Units.Where( x => x.Alive && x.Team == team );
	public int Count( string name, int team ) => Owned( team ).Count( x => !x.IsUnderConstruction && x.Template.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );

	public (int Made, int Used) PowerOf( int team )
	{
		int made = 0, used = 0;
		foreach ( var unit in Owned( team ).Where( x => !x.IsUnderConstruction ) )
		{
			made += Math.Max( unit.Template.EnergyProduction, 0 );
			used += Math.Max( -unit.Template.EnergyProduction, 0 );
		}
		return (made, used);
	}

	public bool HasPower( int team ) => PowerOf( team ) is var (made, used) && made >= used;

	/// <summary>How long something takes to make, which is longer when power is short.</summary>
	public int FramesToMake( ObjectTemplate what, int team )
	{
		var (made, used) = PowerOf( team );
		var share = MathF.Min( used == 0 ? made : made / (float)used, 1 );
		var rate = MathF.Max( 1 - (1 - share) * Rules.LowPowerPenalty, Rules.LowPowerSlowest );
		if ( share < 1 ) rate = MathF.Min( rate, Rules.LowPowerFastest );
		return Math.Max( (int)(what.BuildFrames / MathF.Max( rate, 0.01f )), 1 );
	}

	/// <summary>The rows of prerequisites the player has none of.</summary>
	public IEnumerable<string[]> Missing( ObjectTemplate what, int team ) => what.Prerequisites.Where( row => row.All( x => Count( x, team ) == 0 ) );

	public MakeAnswer CanMake( Unit maker, ObjectTemplate what )
	{
		if ( !maker.IsReady || Makes.GetValueOrDefault( CommandSetOf( maker ) )?.Contains( what.Name ) != true ) return MakeAnswer.NotFromHere;
		if ( !maker.IsDozer && maker.Template.Economy.CreatePoint is null ) return MakeAnswer.NotFromHere;
		if ( what.MaxCount > 0 )
		{
			var have = Owned( maker.Team ).Sum( x => (x.Template.Name == what.Name ? 1 : 0) + x.Queue.Count( job => job.Template?.Name == what.Name ) );
			if ( have >= what.MaxCount ) return MakeAnswer.TooMany;
		}
		if ( what.NeedsScience || Missing( what, maker.Team ).Any() ) return MakeAnswer.Missing;
		if ( !maker.IsDozer && maker.Queue.Count >= maker.Template.Economy.MaxQueue ) return MakeAnswer.QueueFull;
		return what.BuildCost > MoneyOf( maker.Team ) ? MakeAnswer.NoMoney : MakeAnswer.Ok;
	}

	// ---- Buildings

	/// <summary>Whether a building may stand here. Doesn't check that a dozer can get to it.</summary>
	public PlaceAnswer CanPlace( ObjectTemplate what, Vector2 position, float angle, int team )
	{
		var building = new Unit { Template = what, Position = position, Angle = angle };
		var size = new Vector2( map.Width - 1 - 2 * map.Border, map.Height - 1 - 2 * map.Border ) * MapFile.CellSize;
		float low = float.MaxValue, high = float.MinValue;
		foreach ( var point in Footprint( building ) )
		{
			var edge = Vector2.Min( point, size - point );
			if ( MathF.Min( edge.X, edge.Y ) < Rules.EdgeDistance || Paths.IsCliff( point ) ) return PlaceAnswer.BadGround;
			var height = map.GroundAt( point.X, point.Y );
			(low, high) = (MathF.Min( low, height ), MathF.Max( high, height ));
		}
		if ( high - low > Rules.HeightVariation ) return PlaceAnswer.NotFlat;

		foreach ( var other in Units.Where( x => x.Alive && x.Inside is null ) )
		{
			if ( (other.Locomotor is null || (other.Team != team && other.Team != 0)) && Overlap( building, other ) ) return PlaceAnswer.InTheWay;
			if ( other.Template.Economy.IsSupplySource && what.KindOf.Contains( "CANNOT_BUILD_NEAR_SUPPLIES" ) && Overlap( building, other, Rules.SupplyBorder ) ) return PlaceAnswer.NearSupplies;
		}
		return PlaceAnswer.Ok;
	}

	/// <summary>Pays for a building and sends the dozer to build it.</summary>
	public PlaceAnswer Construct( Unit dozer, ObjectTemplate what, Vector2 position, float angle )
	{
		if ( !dozer.IsDozer || CanMake( dozer, what ) != MakeAnswer.Ok ) return PlaceAnswer.NoWay;
		if ( CanPlace( what, position, angle, dozer.Team ) is not PlaceAnswer.Ok and var problem ) return problem;

		// The place isn't blocked until the building is there, so a way ends at its middle
		var reach = MathF.Max( WorkReach, dozer.Radius + WorkSlop );
		var way = Paths.Find( dozer.Position, position );
		if ( Vector2.Distance( way.LastOrDefault( dozer.Position ), position ) > reach ) return PlaceAnswer.NoWay;

		StartBuilding( dozer, what, position, angle );
		return PlaceAnswer.Ok;
	}

	internal Unit StartBuilding( Unit dozer, ObjectTemplate what, Vector2 position, float angle )
	{
		Pay( dozer.Team, -what.BuildCost );
		var building = Create( what, dozer.Team, position, angle, 0 );
		foreach ( var other in Units.Where( x => x.Alive && x != dozer && x.Locomotor is not null && building.DistanceTo( x.Position ) < x.Radius ).ToArray() )
		{
			var away = other.Position - position;
			Go( other, position + (away.LengthSquared() > 0.01f ? Vector2.Normalize( away ) : Vector2.UnitX) * (building.Radius + other.Radius * 2) );
		}
		Help( dozer, building );
		return building;
	}

	/// <summary>Whether an enemy, or something of an enemy's, is where a building would go.</summary>
	internal bool IsEnemyInWay( ObjectTemplate what, Vector2 position, float angle, int team )
	{
		var building = new Unit { Template = what, Position = position, Angle = angle };
		return Units.Any( x => x.Alive && x.Inside is null && x.Team != team && x.Team != 0 && Overlap( building, x ) );
	}

	/// <summary>Sends a dozer to finish or repair one of its side's buildings.</summary>
	public bool Help( Unit dozer, Unit building )
	{
		if ( !dozer.IsDozer || !building.IsStructure || building.Team != dozer.Team || building.IsSold || !building.Alive ) return false;
		if ( building.IsReady && building.Health >= building.Template.MaxHealth ) return false;
		if ( Units.Any( x => x != dozer && x.Work == building ) ) return false;

		Stop( dozer );
		dozer.Work = building;
		var offset = dozer.Position - building.Position;
		var near = building.Position + (offset.LengthSquared() > 0.01f ? Vector2.Normalize( offset ) : Vector2.UnitX) * building.Template.MajorRadius / 2;
		dozer.WorkPlace = Paths.Nearest( near ) ?? near;
		Go( dozer, dozer.WorkPlace );
		return true;
	}

	void DoWork( Unit dozer )
	{
		if ( dozer.Work is not { } building ) return;
		var max = building.Template.MaxHealth;
		if ( !building.Alive || building.IsSold || (building.IsReady && building.Health >= max) )
		{
			(dozer.Work, dozer.IsWorking) = (null, false);
			return;
		}
		if ( dozer.Path.Count > 0 ) return;
		if ( !dozer.IsWorking && Vector2.Distance( dozer.WorkPlace, dozer.Position ) - dozer.Radius > MathF.Max( WorkReach, dozer.Radius + WorkSlop ) )
		{
			dozer.Work = null;
			return;
		}

		dozer.IsWorking = true;
		if ( building.IsReady )
		{
			building.Health = MathF.Min( max, building.Health + max * dozer.Template.Economy.RepairRate );
			return;
		}

		var frames = FramesToMake( building.Template, dozer.Team );
		building.Construction += 100f / frames;
		building.Health = MathF.Min( max, building.Health + max / frames );
		// A hundred small steps can add up to just under 100
		if ( building.Construction < 99.999f ) return;

		building.Construction = 100;
		(dozer.Work, dozer.IsWorking) = (null, false);
		Go( dozer, dozer.WorkPlace );
		Built?.Invoke( building, dozer );
		if ( building.Template.Economy is { FreeUnit: { } free, CreatePoint: not null } && Objects.TryGetValue( free, out var unit ) ) Release( building, unit );
	}

	/// <summary>Stops building something and gives all the money back.</summary>
	public void Cancel( Unit building )
	{
		if ( !building.Alive || !building.IsUnderConstruction ) return;
		Pay( building.Team, building.Template.BuildCost );
		Remove( building );
	}

	public void Sell( Unit building )
	{
		if ( !building.IsReady || !building.IsStructure || building.Team == 0 ) return;
		Evacuate( building );
		(building.SoldFrame, building.Construction) = (Frame, 99.9f);
	}

	void DoSell( Unit building )
	{
		if ( !building.IsSold || Frame - building.SoldFrame < FramesBeforeSelling ) return;
		building.Construction -= 100f / FramesToSell;
		if ( building.Construction > -50 ) return;

		Pay( building.Team, building.Template.RefundValue != 0 ? building.Template.RefundValue : (int)(building.Template.BuildCost * Rules.SellShare) );
		foreach ( var job in building.Queue ) Pay( building.Team, job.Cost );
		Remove( building );
	}

	void Remove( Unit unit )
	{
		Evacuate( unit );
		unit.Health = 0;
		if ( unit.Locomotor is null ) Paths.Unblock( unit );
		Removed?.Invoke( unit );
	}

	// ---- Training

	public MakeAnswer Train( Unit building, ObjectTemplate what )
	{
		if ( building.IsDozer ) return MakeAnswer.NotFromHere;
		var answer = CanMake( building, what );
		if ( answer != MakeAnswer.Ok ) return answer;
		Pay( building.Team, -what.BuildCost );
		building.Queue.Add( new Unit.Job { Template = what, Left = building.Template.Economy.Quantities.GetValueOrDefault( what.Name, 1 ) } );
		return answer;
	}

	public void CancelTraining( Unit building, Unit.Job job )
	{
		if ( building.Alive && !building.IsSold && building.Queue.Remove( job ) ) Pay( building.Team, job.Cost );
	}

	void DoTrain( Unit building )
	{
		var economy = building.Template.Economy;
		if ( economy.HasDoor ) MoveDoor( building );
		if ( !building.IsReady || building.Queue.FirstOrDefault() is not { } job ) return;
		if ( job.Upgrade is not null )
		{
			DoResearch( building, job );
			return;
		}

		// Losing what unlocked a unit gives the money back, except for a dozer
		if ( Missing( job.Template, building.Team ).Any() && !job.Template.KindOf.Contains( "DOZER" ) )
		{
			CancelTraining( building, job );
			return;
		}

		job.Frames++;
		job.Done = MathF.Min( 1, job.Frames / (float)FramesToMake( job.Template, building.Team ) );
		if ( job.Done < 1 ) return;

		if ( building.LastMadeFrame < 0 || Frame - building.LastMadeFrame > economy.CompleteFrames ) building.LastMadeFrame = Frame;
		if ( economy.HasDoor )
		{
			if ( building.DoorClosed >= 0 ) (building.DoorClosed, building.DoorWaiting) = (-1, Frame);
			else if ( building.DoorWaiting >= 0 ) building.DoorWaiting = Frame;
			else if ( building.DoorOpened < 0 ) building.DoorOpened = Frame;
			if ( building.DoorWaiting < 0 ) return;
		}

		while ( job.Left > 0 && Frame >= building.NextExitFrame )
		{
			building.NextExitFrame = Frame + economy.ExitDelay;
			job.Left--;
			Trained?.Invoke( Release( building, job.Template ) );
		}
		if ( job.Left == 0 ) building.Queue.Remove( job );
	}

	void MoveDoor( Unit building )
	{
		var economy = building.Template.Economy;
		if ( building.DoorOpened >= 0 && Frame - building.DoorOpened > economy.DoorOpening ) (building.DoorOpened, building.DoorWaiting) = (-1, Frame);
		else if ( building.DoorWaiting >= 0 && Frame - building.DoorWaiting > economy.DoorWait ) (building.DoorWaiting, building.DoorClosed) = (-1, Frame);
		else if ( building.DoorClosed >= 0 && Frame - building.DoorClosed > economy.DoorClosing ) building.DoorClosed = -1;
	}

	/// <summary>Puts a new unit in the building and drives it out.</summary>
	Unit Release( Unit building, ObjectTemplate what )
	{
		var economy = building.Template.Economy;
		var unit = Create( what, building.Team, building.ToWorld( economy.CreatePoint ?? Vector2.Zero ), building.Angle, 100 );
		if ( unit.Locomotor is null ) return unit;
		Produced?.Invoke( building, unit );

		// The natural rally point is at the building's edge, so go on until the ground is open
		var local = economy.RallyPoint;
		var direction = local - (economy.CreatePoint ?? Vector2.Zero);
		direction = direction.LengthSquared() > 0.01f ? Vector2.Normalize( direction ) : Vector2.UnitX;
		for ( var i = 0; i < 10 && building.DistanceTo( building.ToWorld( local ) ) < unit.Radius; i++ ) local += direction * MapFile.CellSize / 2;

		var outside = building.ToWorld( local );
		unit.Exit = outside;
		SetPath( unit, new() { outside } );
		if ( building.Rally is { } rally ) unit.Path.AddRange( Paths.Find( outside, rally ) );
		unit.Hauling = what.Economy.IsTruck;
		return unit;
	}

	// ---- Supplies

	/// <summary>Sends a truck to a supply source or centre, and has it keep going between them.</summary>
	public bool Haul( Unit truck, Unit dock )
	{
		if ( !truck.Template.Economy.IsTruck || !CanDock( truck, dock ) ) return false;
		Stop( truck );
		(truck.Hauling, truck.PreferredDock, truck.Dock) = (true, dock, dock);
		Go( truck, dock.Position );
		return true;
	}

	static bool CanDock( Unit truck, Unit dock ) => dock.Alive
		&& (dock.Template.Economy.IsSupplySource ? dock.Boxes > 0 : dock.Template.Economy.IsSupplyCenter && dock.Team == truck.Team && dock.IsReady);

	// shortcut: trucks load beside a building, the original drives them along points inside its model, so its trips take a little longer
	void DoHaul( Unit truck )
	{
		if ( !truck.Hauling ) return;
		// A new truck first leaves the building it came from
		if ( truck.Dock is null && truck.Path.Count > 0 && Paths.IsOpen( truck.Position ) == false ) return;

		var economy = truck.Template.Economy;
		if ( truck.Dock is not { } dock || !CanDock( truck, dock ) )
		{
			truck.Dock = dock = BestDock( truck );
			if ( dock is null ) Regroup( truck );
			else Go( truck, dock.Position );
			return;
		}

		if ( dock.DistanceTo( truck.Position ) > truck.Radius * DockReach )
		{
			if ( truck.Path.Count > 0 || Frame < truck.NextPathFrame ) return;
			truck.NextPathFrame = Frame + IniFile.FramesPerSecond;
			Go( truck, dock.Position );
			return;
		}
		// Beside it is near enough, or trucks in a narrow gap would push each other about for ever
		truck.Path.Clear();

		// One truck at a time
		var delay = dock.Template.Economy.IsSupplySource ? economy.SourceDelay : economy.CenterDelay;
		if ( dock.Docker != truck )
		{
			if ( dock.Docker is { Alive: true } other && other.Dock == dock ) return;
			(dock.Docker, truck.NextDockFrame) = (truck, Frame + delay);
		}
		if ( Frame < truck.NextDockFrame ) return;
		truck.NextDockFrame = Frame + delay;

		if ( dock.Template.Economy.IsSupplySource && truck.Boxes < economy.MaxBoxes )
		{
			dock.Boxes--;
			truck.Boxes++;
			if ( dock.Boxes == 0 && dock.Template.Economy.DeleteWhenEmpty ) Remove( dock );
			return;
		}
		if ( dock.Template.Economy.IsSupplyCenter && truck.Boxes > 0 )
		{
			var amount = truck.Boxes * Rules.BoxValue;
			truck.Boxes = 0;
			Pay( truck.Team, amount );
			Earned?.Invoke( truck, amount );
		}
		(dock.Docker, truck.Dock) = (null, null);
	}

	Unit BestDock( Unit truck )
	{
		var toSource = truck.Boxes == 0;
		bool Fits( Unit dock ) => (toSource ? dock.Template.Economy.IsSupplySource : dock.Template.Economy.IsSupplyCenter) && CanDock( truck, dock );
		if ( truck.PreferredDock is { } preferred && Fits( preferred ) ) return preferred;
		return Units.Where( Fits ).Select( x => (Dock: x, Distance: Vector2.Distance( x.Position, truck.Position )) )
			.Where( x => !toSource || x.Distance < truck.Template.Economy.ScanDistance ).OrderBy( x => x.Distance ).FirstOrDefault().Dock;
	}

	/// <summary>With nothing to carry, a truck waits by its base.</summary>
	void Regroup( Unit truck )
	{
		if ( truck.Path.Count > 0 || (Frame + truck.Id) % IniFile.FramesPerSecond != 0 ) return;
		var home = Owned( truck.Team ).Where( x => x.IsStructure )
			.OrderBy( x => x.Template.KindOf.Contains( "CASH_GENERATOR" ) ? 0 : x.Template.KindOf.Contains( "COMMANDCENTER" ) ? 1 : 2 )
			.ThenBy( x => Vector2.Distance( x.Position, truck.Position ) ).FirstOrDefault();
		if ( home is not null && home.DistanceTo( truck.Position ) > truck.Radius * DockReach ) Go( truck, home.Position );
	}

	// ---- Shapes

	/// <summary>Points over what a building covers, no more than a cell apart, edges included.</summary>
	static IEnumerable<Vector2> Footprint( Unit building )
	{
		float major = building.Template.MajorRadius, minor = building.Template.Geometry == "BOX" ? building.Template.MinorRadius : major;
		int along = (int)MathF.Ceiling( major * 2 / MapFile.CellSize ), across = (int)MathF.Ceiling( minor * 2 / MapFile.CellSize );
		for ( var i = 0; i <= along; i++ )
		{
			for ( var j = 0; j <= across; j++ )
			{
				var local = new Vector2( major * (2f * i / along - 1), minor * (2f * j / across - 1) );
				if ( building.Template.Geometry == "BOX" || local.Length() <= major ) yield return building.ToWorld( local );
			}
		}
	}

	/// <summary>True when two footprints touch, with the second one grown by a border.</summary>
	static bool Overlap( Unit a, Unit b, float border = 0 )
	{
		bool isBoxA = a.Template.Geometry == "BOX", isBoxB = b.Template.Geometry == "BOX";
		if ( !isBoxB ) return a.DistanceTo( b.Position ) < b.Template.MajorRadius + border;
		if ( !isBoxA ) return b.DistanceTo( a.Position ) < a.Template.MajorRadius + border;

		// Two boxes are apart when they are along one of their sides
		var offset = b.Position - a.Position;
		foreach ( var axis in new[] { a.Facing, new Vector2( -a.Facing.Y, a.Facing.X ), b.Facing, new Vector2( -b.Facing.Y, b.Facing.X ) } )
			if ( MathF.Abs( Vector2.Dot( offset, axis ) ) >= Reach( a, axis, 0 ) + Reach( b, axis, border ) ) return false;
		return true;

		static float Reach( Unit box, Vector2 axis, float border ) => MathF.Abs( Vector2.Dot( box.Facing, axis ) ) * (box.Template.MajorRadius + border)
			+ MathF.Abs( box.Facing.X * axis.Y - box.Facing.Y * axis.X ) * (box.Template.MinorRadius + border);
	}
}
