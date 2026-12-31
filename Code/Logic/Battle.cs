/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Locomotor.cpp, Weapon.cpp, WeaponSet.cpp, AIUpdate.cpp, AI.cpp, AIGroup.cpp and PartitionManager.cpp.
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
	public sealed class Gun( WeaponTemplate template, char slot )
	{
		public readonly WeaponTemplate Template = template;
		/// <summary>A, B or C, as the original's conditions name them.</summary>
		public readonly char Slot = slot;
		public int Ammo = template.ClipSize, ReadyFrame, LastShotFrame = -1;
		public bool Reloading;
		/// <summary>The kinds of target it's always chosen against.</summary>
		public string[] Preferred = [];
		public bool OnlyByHand;
	}

	public int Id, Team;
	public ObjectTemplate Template;
	public LocomotorTemplate Locomotor;
	public ArmorTemplate Armor;
	public Gun[] Guns = [];

	public Vector2 Position;
	/// <summary>Radians. The turret's is relative to the body.</summary>
	public float Angle, TurretAngle, Speed, Health;
	public List<Vector2> Path = new();
	public Unit Target;

	/// <summary>True when ordered to attack, so it follows the target instead of only shooting when it can.</summary>
	public bool Chase;
	public int NextPathFrame, NextLookFrame;
	/// <summary>Where the unit is headed while it stops to fight whatever it meets on the way.</summary>
	public Vector2? Advance;

	/// <summary>The gun in use while the target is in range.</summary>
	public Gun Firing;

	public bool Alive => Health > 0;
	public float Radius => Template.Geometry == "BOX" ? new Vector2( Template.MajorRadius, Template.MinorRadius ).Length() : Template.MajorRadius;
	public Vector2 Facing => new( MathF.Cos( Angle ), MathF.Sin( Angle ) );

	/// <summary>What the unit is doing, in the words the original's object files pick models and animations by.</summary>
	public IEnumerable<string> Conditions( int frame )
	{
		foreach ( var condition in BaseConditions( frame ) ) yield return condition;
		// Unfinished buildings have no damaged look
		if ( IsUnderConstruction && Alive ) yield break;

		var health = Health / Template.MaxHealth;
		if ( !Alive ) yield return Locomotor is null ? "RUBBLE" : "DYING";
		else if ( health <= 0.1f ) yield return "REALLYDAMAGED";
		else if ( health <= 0.5f ) yield return "DAMAGED";

		if ( !Alive ) yield break;
		if ( Path.Count > 0 ) yield return "MOVING";
		if ( Spin is not null ) yield return Spin;
		if ( Firing is not { } gun ) yield break;

		yield return $"USING_WEAPON_{gun.Slot}";
		var sinceShot = frame - gun.LastShotFrame;
		yield return gun.LastShotFrame < 0 ? $"BETWEEN_FIRING_SHOTS_{gun.Slot}"
			: sinceShot < gun.Template.PreAttackDelay ? $"PREATTACK_{gun.Slot}"
			: sinceShot == gun.Template.PreAttackDelay ? $"FIRING_{gun.Slot}"
			: gun.Reloading && frame < gun.ReadyFrame ? $"RELOADING_{gun.Slot}"
			: $"BETWEEN_FIRING_SHOTS_{gun.Slot}";
	}}

/// <summary>The rules of a battle, stepped 30 times a second. Knows nothing about s&box.</summary>
// shortcut: ground units only, and no veterancy or fog of war, add each with its feature
public sealed partial class Battle( MapFile map, Dictionary<string, WeaponTemplate> weapons, Dictionary<string, ArmorTemplate> armors, Dictionary<string, LocomotorTemplate> locomotors, int seed = 1 )
{
	/// <summary>Range is a quarter of a cell short so units don't stop right at its edge.</summary>
	const float RangeMargin = MapFile.CellSize / 4;
	const float AimSlack = 0.035f;

	public readonly List<Unit> Units = new();
	public readonly PathFinder Paths = new( map );
	public int Frame { get; private set; }

	/// <summary>Shooter, weapon, where it lands.</summary>
	public event Action<Unit, WeaponTemplate, Vector2> Fired;
	/// <summary>Where a shell or rocket hits. Bullets don't have one.</summary>
	public event Action<WeaponTemplate, Vector2> Landed;
	/// <summary>Who, and the original's word for how, such as BURNED.</summary>
	public event Action<Unit, string> Died;
	public event Action<Unit> SetOff;
	/// <summary>Hurt by someone else.</summary>
	public event Action<Unit> Attacked;

	readonly record struct Shot( int Frame, Unit Shooter, Unit Target, Vector2 Position, WeaponTemplate Weapon, float DamageShare );
	readonly List<Shot> shots = new();
	readonly Random random = new( seed );
	int nextId = 1;

	/// <summary>Teams played by the computer, whose units look further and attack any building.</summary>
	public readonly HashSet<int> Computers = new();

	public Unit Add( ObjectTemplate template, int team, Vector2 position, float angle = 0 ) => Create( template, team, position, angle, 100 );

	Unit Create( ObjectTemplate template, int team, Vector2 position, float angle, float construction )
	{
		var locomotor = template.Locomotors.GetValueOrDefault( "SET_NORMAL" )?.FirstOrDefault() ?? "";
		var unit = new Unit
		{
			Id = nextId++, Team = team, Template = template, Position = position, Angle = angle,
			Construction = construction,
			Health = construction < 100 ? 1 : MathF.Max( template.MaxHealth, 1 ),
			Boxes = template.Economy.StartingBoxes,
			Locomotor = locomotors.GetValueOrDefault( locomotor ),
			Armor = armors.GetValueOrDefault( template.Armor ?? "" )
		};
		// So that units made together don't all look around at once
		unit.NextLookFrame = Frame + random.Next( template.LookFrames / 2 + 1 );
		unit.Guns = GunsFor( unit );
		ApplyUpgrades( unit );
		Units.Add( unit );
		if ( unit.Locomotor is null ) Paths.Block( unit );
		Added?.Invoke( unit );
		return unit;
	}

	public void Move( Unit unit, Vector2 goal )
	{
		Stop( unit );
		Go( unit, goal );
	}

	void Go( Unit unit, Vector2 goal )
	{
		if ( unit.Inside is not null ) return;
		var wasMoving = unit.Path.Count > 0;
		// Someone still in the building they came from first goes out through its door
		if ( unit.Locomotor is null ) unit.Path = new();
		else if ( Paths.IsOpen( unit.Position ) || (unit.Exit ?? Paths.Nearest( unit.Position )) is not { } outside ) unit.Path = Paths.Find( unit.Position, goal );
		else unit.Path = [outside, .. Paths.Find( outside, goal )];
		if ( !wasMoving && unit.Path.Count > 0 ) SetOff?.Invoke( unit );
	}

	public void AttackMove( Unit unit, Vector2 goal )
	{
		Stop( unit );
		unit.Advance = goal;
		Go( unit, goal );
	}

	/// <summary>A side is beaten when it has lost every building that counts. Its units don't matter.</summary>
	public bool IsDefeated( int team ) => !Owned( team ).Any( x => x.IsStructure && x.Template.KindOf.Contains( "MP_COUNT_FOR_VICTORY" ) );

	public void Attack( Unit unit, Unit target )
	{
		foreach ( var soldier in unit.Garrison ) Attack( soldier, target );
		if ( unit == target || !target.Alive || target.Inside is not null ) return;
		Stop( unit );
		(unit.Target, unit.Chase) = (target, true);
		unit.NextPathFrame = 0;
	}

	public void Stop( Unit unit )
	{
		foreach ( var soldier in unit.Garrison ) Stop( soldier );
		unit.Entering = null;
		(unit.Target, unit.Chase) = (null, false);
		unit.Advance = null;
		(unit.Clearing, unit.ClearAt, unit.DisarmFrame) = (null, null, 0);
		(unit.Work, unit.IsWorking, unit.Hauling, unit.Dock) = (null, false, false, null);
		unit.Duty = null;
		unit.Path.Clear();
	}

	public void Step()
	{
		Frame++;
		CheckPower();
		// A copy, because buildings and trucks add and remove units
		foreach ( var unit in Units.ToArray() )
		{
			if ( !unit.Alive ) continue;
			CheckHorde( unit );
			CheckSpin( unit );
			DoDuty( unit );
			Fight( unit );
			Drive( unit );
			DoEnter( unit );
			DoWork( unit );
			DoClear( unit );
			DoHaul( unit );
			DoTrain( unit );
			DoSell( unit );
		}
		Separate();
		CheckMines();

		foreach ( var shot in shots.Where( x => x.Frame <= Frame ).ToArray() ) Land( shot );
		shots.RemoveAll( x => x.Frame <= Frame );
		Units.RemoveAll( x => !x.Alive );
	}

	void Fight( Unit unit )
	{
		unit.Firing = null;
		if ( unit.Guns.Length == 0 || !unit.IsReady ) return;
		if ( unit.IsUnpowered ) return;
		if ( unit.Target is { Alive: false } or { Inside: not null } )
		{
			// Something shot at on the way is no reason to stop
			if ( unit.Chase && unit.Advance is null && unit.Duty is null ) Stop( unit );
			else
			{
				if ( unit.Chase ) unit.Path.Clear();
				(unit.Target, unit.Chase) = (null, false);
			}
		}

		if ( unit.Target is null && Frame >= unit.NextLookFrame && unit.Duty is null or { Kind: Duty.Kinds.Follow } && (!unit.Template.IgnoresEnemies || unit.Advance is not null) )
		{
			unit.NextLookFrame = Frame + unit.Template.LookFrames;
			unit.Target = FindTarget( unit );
			// A computer player's units go after what they see, unless they are on their way somewhere
			unit.Chase = unit.Target is not null && Computers.Contains( unit.Team ) && unit.Locomotor is not null && unit.Inside is null && (unit.Path.Count == 0 || unit.Advance is not null);
		}

		if ( unit.Target is not { } target || BestGun( unit, target ) is not { } gun )
		{
			TurnTurret( unit, 0 );
			if ( unit.Advance is { } goal && unit.Path.Count == 0 )
			{
				if ( Vector2.Distance( unit.Position, goal ) > unit.Radius + unit.Template.VisionRange / 2 && Frame >= unit.NextPathFrame )
				{
					unit.NextPathFrame = Frame + IniFile.FramesPerSecond;
					Go( unit, goal );
				}
				if ( unit.Path.Count == 0 && Frame >= unit.NextPathFrame ) unit.Advance = null;
			}
			return;
		}

		var distance = GapFrom( unit, target );
		var inRange = distance <= RangeOf( unit, gun.Template ) - RangeMargin;
		if ( inRange && distance < gun.Template.MinimumAttackRange - RangeMargin ) return;

		if ( !inRange )
		{
			if ( !unit.Chase || unit.Inside is not null || unit.Locomotor is null )
			{
				(unit.Target, unit.Chase) = (null, false);
				return;
			}
			if ( Frame < unit.NextPathFrame ) return;
			Go( unit, target.Position );
			unit.NextPathFrame = Frame + IniFile.FramesPerSecond;
			return;
		}

		if ( unit.Chase || unit.Advance is not null ) unit.Path.Clear();

		// Without a turret a unit has to stop to shoot
		if ( !unit.Template.HasTurret && unit.Path.Count > 0 ) return;
		unit.Firing = gun;

		var direction = target.Position - unit.Position;
		var bearing = AngleBetween( unit.Angle, MathF.Atan2( direction.Y, direction.X ) );
		var error = bearing;
		if ( unit.Template.HasTurret )
		{
			TurnTurret( unit, bearing );
			error = AngleBetween( unit.TurretAngle, bearing );
		}
		else if ( unit.Path.Count == 0 && unit.Locomotor is { } locomotor )
		{
			unit.Angle += Math.Clamp( bearing, -locomotor.TurnRate, locomotor.TurnRate );
			error = AngleBetween( unit.Angle, MathF.Atan2( direction.Y, direction.X ) );
		}
		else if ( unit.Locomotor is null )
		{
			error = 0;
		}

		if ( MathF.Abs( error ) <= MathF.Max( gun.Template.AimDelta, AimSlack ) && Frame >= gun.ReadyFrame ) Fire( unit, gun, target );
	}

	static void TurnTurret( Unit unit, float goal )
	{
		var rate = unit.Template.TurretTurnRate;
		unit.TurretAngle += Math.Clamp( AngleBetween( unit.TurretAngle, goal ), -rate, rate );
	}

	void Fire( Unit unit, Unit.Gun gun, Unit target )
	{
		var weapon = gun.Template;
		var position = target.Position;
		if ( weapon.ScatterRadius > 0 )
		{
			var angle = random.NextSingle() * MathF.Tau;
			position += new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) * random.NextSingle() * weapon.ScatterRadius;
		}

		var delay = Vector2.Distance( unit.Position, position ) / MathF.Max( weapon.Speed, 1 );
		shots.Add( new Shot( Frame + weapon.PreAttackDelay + (delay < 1 ? 0 : (int)MathF.Ceiling( delay )), unit, weapon.ScatterRadius > 0 ? null : target, position, weapon, DamageShare( unit, weapon ) ) );
		Fired?.Invoke( unit, weapon, position );

		gun.LastShotFrame = Frame;
		var rate = BonusOf( weapon, unit.WeaponConditions().ToArray(), "RATE_OF_FIRE" );

		// No clip size means it never has to reload
		if ( weapon.ClipSize > 0 && --gun.Ammo <= 0 )
		{
			gun.Ammo = weapon.ClipSize;
			gun.Reloading = true;
			gun.ReadyFrame = Frame + Math.Max( (int)(weapon.ClipReloadFrames / rate), 1 );
		}
		else
		{
			gun.Reloading = false;
			gun.ReadyFrame = Frame + Math.Max( (int)(random.Next( weapon.MinShotDelay, weapon.MaxShotDelay + 1 ) / rate), 1 );
		}
		gun.ReadyFrame += weapon.PreAttackDelay;
		SpinUp( unit, gun, target, Frame );
	}

	void Land( Shot shot )
	{
		var weapon = shot.Weapon;
		var position = shot.Target?.Position ?? shot.Position;
		if ( weapon.ProjectileObject is not null ) Landed?.Invoke( weapon, position );
		var radius = MathF.Max( weapon.PrimaryDamageRadius, weapon.SecondaryDamageRadius );
		if ( radius <= 0 )
		{
			if ( shot.Target is { Inside: null } ) Hurt( shot.Target, weapon.PrimaryDamage * shot.DamageShare, weapon, shot.Shooter );
			return;
		}

		// A copy, because soldiers come out of a building that falls
		foreach ( var victim in Units.Where( x => x.Inside is null ).ToArray() )
		{
			var distance = MathF.Max( 0, Vector2.Distance( position, victim.Position ) - victim.Radius );
			if ( distance > radius ) continue;
			if ( victim != shot.Target )
			{
				if ( victim == shot.Shooter ) continue;
				var affected = victim.Team == shot.Shooter.Team ? weapon.HurtsAllies : victim.Team == 0 ? weapon.HurtsNeutrals : weapon.HurtsEnemies;
				if ( !affected ) continue;
			}
			Hurt( victim, (distance <= weapon.PrimaryDamageRadius ? weapon.PrimaryDamage : weapon.SecondaryDamage) * shot.DamageShare, weapon, shot.Shooter );
		}
		foreach ( var mine in Mines.Where( x => x.Left > 0 && (x.Team == shot.Shooter.Team ? weapon.HurtsAllies : weapon.HurtsEnemies) ).ToArray() )
		{
			var distance = MathF.Max( 0, Vector2.Distance( position, mine.Position ) - mine.Template.MajorRadius );
			if ( distance <= radius ) HurtMine( mine, (distance <= weapon.PrimaryDamageRadius ? weapon.PrimaryDamage : weapon.SecondaryDamage) * shot.DamageShare, weapon );
		}
		if ( Objects.TryGetValue( weapon.ProjectileObject ?? "", out var shell ) && shell.NeutronRadius > 0 ) NeutronBlast( position, shell.NeutronRadius, shot.Shooter, weapon );
	}

	void Hurt( Unit unit, float damage, WeaponTemplate weapon, Unit attacker )
	{
		if ( !unit.Alive ) return;
		damage = unit.Armor?.Adjust( weapon.DamageType, damage ) ?? damage;
		unit.Health -= damage;
		if ( damage > 0 && attacker.Team != unit.Team )
		{
			(unit.Attacker, unit.HurtFrame) = (attacker, Frame);
			Attacked?.Invoke( unit );
		}
		if ( unit.Alive )
		{
			if ( unit.Garrison.Count > 0 && IsTooDamaged( unit ) ) Evacuate( unit );
			return;
		}
		Kill( unit, weapon.DeathType );
	}

	void Kill( Unit unit, string deathType )
	{
		unit.Health = 0;
		if ( unit.Locomotor is null ) Paths.Unblock( unit );
		foreach ( var job in unit.Queue ) Pay( unit.Team, job.Cost );
		unit.Queue.Clear();
		Evacuate( unit );
		BlowUp( unit, deathType );
		Died?.Invoke( unit, deathType );
	}

	/// <summary>The nearest enemy in sight that this unit can hurt. Team 0 is nobody's enemy.</summary>
	Unit FindTarget( Unit unit )
	{
		if ( unit.Team == 0 || unit.Attitude == Attitude.Sleep ) return null;
		if ( unit.Attitude >= Attitude.Normal && SharedTarget( unit ) is { } shared ) return shared;
		var isComputer = Computers.Contains( unit.Team );
		var sight = unit.Inside is { } shelter ? unit.Guns.Select( x => RangeOf( unit, x.Template ) ).DefaultIfEmpty().Max() + shelter.Radius
			: unit.Template.VisionRange * (isComputer ? Rules.ComputerSight * SightFor( unit, AiRules ) : Rules.PlayerSight);
		var mustReach = !isComputer || unit.Locomotor is null || unit.Inside is not null;
		// A passive one only hits back
		return Preferred( unit, Units.Where( x => x.Alive && x.Inside is null && x.Team != 0 && x.Team != unit.Team && (unit.Attitude != Attitude.Passive || x == unit.Attacker) && (!x.IsStructure || isComputer || unit.Template.AttacksBuildings || x.Garrison.Count > 0 || x.Template.KindOf.Contains( "FS_BASE_DEFENSE" )) )
			.Select( x => (Unit: x, Distance: GapFrom( unit, x )) )
			.Where( x => x.Distance <= sight && BestGun( unit, x.Unit ) is { } gun && (!mustReach || x.Distance <= RangeOf( unit, gun.Template ) - RangeMargin) )
			.OrderBy( x => x.Distance ) );
	}

	/// <summary>The gun that would hurt the target most, out of those ready to shoot if any are.</summary>
	Unit.Gun BestGun( Unit unit, Unit target )
	{
		Unit.Gun best = null;
		var most = (IsReady: false, Damage: 0f);
		foreach ( var gun in unit.Guns )
		{
			if ( !gun.Template.AntiGround || gun.OnlyByHand ) continue;
			var damage = target.Armor?.Adjust( gun.Template.DamageType, gun.Template.PrimaryDamage ) ?? gun.Template.PrimaryDamage;
			if ( damage <= 0 ) continue;
			var isPreferred = gun.Preferred.Any( target.Template.KindOf.Contains );
			var worth = (isPreferred || Frame >= gun.ReadyFrame, isPreferred ? float.MaxValue : damage);
			if ( worth.CompareTo( most ) > 0 ) (best, most) = (gun, worth);
		}
		return best;
	}

	/// <summary>
	/// Sends units somewhere together: the nearest goes to the point itself, and the others keep their places around it.
	/// A click in the middle of the group gathers it instead.
	/// </summary>
	// shortcut: the original also lines three or more of a kind up in columns behind each other, add that with paths for groups
	public void MoveGroup( IEnumerable<Unit> units, Vector2 goal )
	{
		var group = units.Where( x => x.Locomotor is not null && x.Inside is null ).OrderBy( x => Vector2.DistanceSquared( x.Position, goal ) ).ToArray();
		if ( group.Length == 0 ) return;

		var low = group.Select( x => x.Position ).Aggregate( Vector2.Min );
		var high = group.Select( x => x.Position ).Aggregate( Vector2.Max );
		var fromMiddle = Vector2.Abs( goal - (low + high) / 2 );
		var gathers = fromMiddle.X <= (high.X - low.X) / 2 * Rules.GatherArea && fromMiddle.Y <= (high.Y - low.Y) / 2 * Rules.GatherArea;

		var center = group[0].Position;
		var taken = new List<(Vector2 Position, float Radius)>();
		foreach ( var unit in group )
		{
			var offset = gathers ? Vector2.Zero : unit.Position - center;
			if ( offset.Length() > 6 * unit.Radius ) offset = Vector2.Normalize( offset ) * 6 * unit.Radius;
			Send( unit, FreeSpot( unit, goal + offset, taken ) );
		}
	}

	/// <summary>Sends every unit to one point, each to a free spot by it.</summary>
	public void AttackMoveGroup( IEnumerable<Unit> units, Vector2 goal )
	{
		var taken = new List<(Vector2 Position, float Radius)>();
		foreach ( var unit in units.Where( x => x.Locomotor is not null && x.Inside is null ) ) AttackMove( unit, FreeSpot( unit, goal, taken ) );
	}

	Vector2 FreeSpot( Unit unit, Vector2 near, List<(Vector2 Position, float Radius)> taken )
	{
		var spot = Paths.Nearest( near, at => taken.All( x => Vector2.Distance( x.Position, at ) >= x.Radius + unit.Radius ) ) ?? near;
		taken.Add( (spot, unit.Radius) );
		return spot;
	}

	/// <summary>Turns toward the next point on the path, slowing down the more it has to turn.</summary>
	// shortcut: every ground unit uses the walking rules, add wheels and treads when their handling should differ
	void Drive( Unit unit )
	{
		if ( unit.Locomotor is not { } locomotor || unit.Inside is not null ) return;

		var goalSpeed = 0f;
		var topSpeed = MathF.Min( locomotor.Speed, unit.Duty?.Trail?.Speed ?? float.MaxValue );
		if ( unit.Path.Count > 0 )
		{
			var next = unit.Path[0];
			var reach = unit.Path.Count > 1 ? MathF.Max( MapFile.CellSize / 2, unit.Speed ) : MathF.Max( locomotor.CloseEnough, unit.Speed / 2 );
			if ( Vector2.Distance( unit.Position, next ) <= reach )
			{
				unit.Path.RemoveAt( 0 );
				if ( unit.Path.Count > 0 ) next = unit.Path[0];
			}

			if ( unit.Path.Count > 0 )
			{
				var direction = next - unit.Position;
				var turn = AngleBetween( unit.Angle, MathF.Atan2( direction.Y, direction.X ) );
				unit.Angle = Normalize( unit.Angle + Math.Clamp( turn, -locomotor.TurnRate, locomotor.TurnRate ) );
				goalSpeed = (1 - MathF.Min( 1, MathF.Abs( turn ) / (MathF.PI / 4) )) * topSpeed;

				var left = direction.Length();
				for ( var i = 1; i < unit.Path.Count; i++ ) left += Vector2.Distance( unit.Path[i - 1], unit.Path[i] );
				var slowDown = unit.Speed - locomotor.MinSpeed;
				if ( slowDown > 0 && left < slowDown * slowDown / locomotor.Braking * 0.5f * 1.05f ) goalSpeed = MathF.Min( goalSpeed, MathF.Max( locomotor.MinSpeed, unit.Speed - locomotor.Braking ) );
			}
		}

		unit.Speed = unit.Speed < goalSpeed
			? MathF.Min( goalSpeed, unit.Speed + locomotor.Acceleration )
			: MathF.Max( goalSpeed, unit.Speed - locomotor.Braking );
		if ( TryPlace( unit, unit.Position + unit.Facing * unit.Speed ) || unit.Path.Count == 0 || Frame < unit.NextPathFrame ) return;

		// Pushed off its way, or something was built on it
		unit.NextPathFrame = Frame + IniFile.FramesPerSecond;
		Go( unit, unit.Path[^1] );
	}

	bool TryPlace( Unit unit, Vector2 position )
	{
		// A unit already on blocked ground may leave it
		if ( Paths.IsOpen( position ) || !Paths.IsOpen( unit.Position ) )
		{
			unit.Position = position;
			return true;
		}
		unit.Speed = 0;
		return false;
	}

	/// <summary>Pushes overlapping units apart.</summary>
	// shortcut: checks every pair, use a grid once there are a few hundred units
	void Separate()
	{
		for ( var i = 0; i < Units.Count; i++ )
		{
			for ( var j = i + 1; j < Units.Count; j++ )
			{
				Unit a = Units[i], b = Units[j];
				if ( !a.Alive || !b.Alive || a.Locomotor is null || b.Locomotor is null || a.Inside is not null || b.Inside is not null ) continue;

				var offset = b.Position - a.Position;
				var overlap = (a.Radius + b.Radius) * 0.8f - offset.Length();
				if ( overlap <= 0 ) continue;

				var push = (offset.LengthSquared() > 0.001f ? Vector2.Normalize( offset ) : new Vector2( 1, 0 )) * MathF.Min( overlap / 2, 1 );
				TryPlace( a, a.Position - push );
				TryPlace( b, b.Position + push );
			}
		}
	}

	static float Gap( Unit a, Unit b ) => MathF.Max( 0, Vector2.Distance( a.Position, b.Position ) - a.Radius - b.Radius );
	static float Normalize( float angle ) => MathF.IEEERemainder( angle, MathF.Tau );
	static float AngleBetween( float from, float to ) => Normalize( to - from );
}