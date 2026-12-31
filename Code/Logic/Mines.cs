/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from MinefieldBehavior.cpp, GenerateMinefieldBehavior.cpp, NeutonBlastBehavior.cpp and DozerAIUpdate.cpp.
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

/// <summary>A patch of mines beside a building. It goes off once for each mine in it, and grows back while the building stands.</summary>
public sealed class Mine
{
	public int Id, Team;
	public ObjectTemplate Template;
	public Unit Owner;
	public Vector2 Position;
	public float Angle, Health;
	/// <summary>How many can still go off.</summary>
	public int Left;
	public bool IsGone => Health <= 0;
	internal bool IsDraining;
	internal int LastHurt, SeenUntil = -1;
	/// <summary>Who set one off, and where, because they have to move on before the next one.</summary>
	internal readonly Dictionary<Unit, Vector2> SetOffBy = new();
	/// <summary>Whoever was clearing mines when they got here, until they leave.</summary>
	internal readonly HashSet<Unit> Immune = new();
}

public sealed partial class Unit
{
	/// <summary>The mines a dozer is disarming, and where it was told to look for some.</summary>
	public Mine Clearing;
	internal Vector2? ClearAt;
	internal int DisarmFrame, ClearReady, IdleSince;
	internal string MineKind;
}

// shortcut: mines ignore water, and a vehicle whose crew a neutron mine kills can't be taken over yet, add both with water and capturing
public sealed partial class Battle
{
	const float MinHealth = 0.1f, UnderStructure = 0.33f;
	const int LookEvery = IniFile.FramesPerSecond / 2;

	public readonly List<Mine> Mines = new();
	public event Action<Mine> MineLaid, MineGone;
	/// <summary>An enemy's detector noticed it.</summary>
	public event Action<Mine> MineFound;
	/// <summary>Mine, weapon, place.</summary>
	public event Action<Mine, WeaponTemplate, Vector2> MineBlew;
	/// <summary>Dozer, weapon, place.</summary>
	public event Action<Unit, WeaponTemplate, Vector2> Disarmed;
	/// <summary>Its crew is dead, so it belongs to nobody.</summary>
	public event Action<Unit> Abandoned;

	public bool IsSeenBy( Mine mine, int team ) => mine.Team == team || Frame <= mine.SeenUntil;

	/// <summary>The buttons a unit has now, which its upgrades can change.</summary>
	public string CommandSetOf( Unit unit ) => unit.Template.Upgrades.LastOrDefault( x => x.CommandSet is not null && IsActive( x, unit ) )?.CommandSet ?? unit.Template.CommandSet;

	/// <summary>Lays the mines a building has bought, or replaces them with better ones.</summary>
	void LayMines( Unit building )
	{
		if ( building.Template.Upgrades.FirstOrDefault( x => x.MineName is not null ) is not { } effect || !IsActive( effect, building ) ) return;
		var name = effect.UpgradedBy.Any( x => HasUpgrade( building, x ) ) ? effect.UpgradedMineName : effect.MineName;
		if ( name == building.MineKind || !Objects.TryGetValue( name ?? "", out var kind ) || kind.Minefield is null ) return;
		building.MineKind = name;
		foreach ( var old in Mines.Where( x => x.Owner == building ).ToArray() ) RemoveMine( old );

		var width = kind.MajorRadius * 2;
		var radius = building.Radius + kind.MajorRadius;
		do
		{
			var count = Math.Max( 1, (int)MathF.Ceiling( MathF.Tau * radius / width ) );
			for ( var i = 0; i < count; i++ )
			{
				var angle = i * MathF.Tau / count;
				var at = building.Position + new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) * radius;
				if ( Paths.IsCliff( at ) || Units.Any( x => x.Alive && x.IsStructure && x.DistanceTo( at ) < kind.MajorRadius * UnderStructure ) ) continue;
				var mine = new Mine { Id = nextId++, Team = building.Team, Template = kind, Owner = building, Position = at, Angle = random.NextSingle() * MathF.Tau, Health = kind.MaxHealth, Left = kind.Minefield.Count, LastHurt = Frame };
				Mines.Add( mine );
				MineLaid?.Invoke( mine );
			}
			radius += width;
		}
		while ( radius < Rules.MineDistance );
	}

	void RemoveMine( Mine mine )
	{
		mine.Health = 0;
		mine.Left = 0;
		Mines.Remove( mine );
		MineGone?.Invoke( mine );
	}

	void CheckMines()
	{
		foreach ( var mine in Mines.ToArray() )
		{
			if ( mine.IsGone ) continue;
			var (kind, max) = (mine.Template.Minefield, mine.Template.MaxHealth);
			if ( kind.Regenerates && !mine.Owner.Alive && Frame % IniFile.FramesPerSecond == 0 ) mine.IsDraining = true;
			if ( mine.IsDraining )
			{
				mine.Health -= max * kind.DrainPerFrame;
				mine.Left = Math.Min( mine.Left, (int)MathF.Ceiling( kind.Count * mine.Health / max ) );
				if ( mine.IsGone )
				{
					RemoveMine( mine );
					continue;
				}
			}
			else if ( mine.Health < max && Frame - mine.LastHurt >= kind.HealAfter && (Frame + mine.Id) % kind.HealEvery == 0 )
			{
				mine.Health = MathF.Min( max, mine.Health + kind.HealAmount );
				mine.Left = Math.Max( mine.Left, (int)(kind.Count * mine.Health / max) );
			}
			if ( mine.Left == 0 ) continue;

			if ( (Frame + mine.Id) % LookEvery == 0 && Units.Any( x => x.IsReady && x.Team != 0 && x.Team != mine.Team && x.Inside is null && Vector2.Distance( x.Position, mine.Position ) <= x.Template.MineSight ) )
			{
				var isNew = Frame > mine.SeenUntil;
				mine.SeenUntil = Frame + LookEvery;
				if ( isNew ) MineFound?.Invoke( mine );
			}

			mine.Immune.RemoveWhere( x => !x.Alive || !Touches( x, mine ) );
			foreach ( var unit in Units.Where( x => x.Alive && x.Inside is null && x.Locomotor is not null && x.Team != mine.Team && Touches( x, mine ) ).ToArray() )
			{
				if ( mine.Left == 0 ) break;
				if ( !unit.Alive || mine.Immune.Contains( unit ) || (unit.IsDozer && unit.Template.KindOf.Contains( "INFANTRY" )) ) continue;
				if ( unit.Clearing is not null )
				{
					mine.Immune.Add( unit );
					continue;
				}
				if ( mine.SetOffBy.TryGetValue( unit, out var last ) && Vector2.Distance( last, unit.Position ) <= kind.MoveAgain ) continue;
				mine.SetOffBy[unit] = unit.Position;
				var offset = unit.Position - mine.Position;
				SetOffMine( mine, offset.Length() > mine.Template.MajorRadius ? mine.Position + Vector2.Normalize( offset ) * mine.Template.MajorRadius : unit.Position );
			}
		}
	}

	static bool Touches( Unit unit, Mine mine ) => unit.DistanceTo( mine.Position ) <= mine.Template.MajorRadius;

	void SetOffMine( Mine mine, Vector2 at )
	{
		var kind = mine.Template.Minefield;
		mine.Left--;
		mine.LastHurt = Frame;
		mine.Health = MathF.Min( mine.Health, MathF.Max( MinHealth, mine.Template.MaxHealth * mine.Left / kind.Count ) );
		if ( weapons.TryGetValue( kind.Weapon ?? "", out var weapon ) )
		{
			MineBlew?.Invoke( mine, weapon, at );
			Land( new Shot( Frame, mine.Owner, null, at, weapon, 1 ) );
		}
		if ( mine.Left == 0 && (mine.IsDraining || !kind.Regenerates) && !mine.IsGone ) RemoveMine( mine );
	}

	/// <summary>A blast sets off as many as the damage is worth.</summary>
	void HurtMine( Mine mine, float damage, WeaponTemplate weapon )
	{
		damage = armors.GetValueOrDefault( mine.Template.Armor ?? "" )?.Adjust( weapon.DamageType, damage ) ?? damage;
		if ( damage <= 0 || mine.Left == 0 ) return;
		var (count, max) = (mine.Template.Minefield.Count, mine.Template.MaxHealth);
		mine.LastHurt = Frame;
		mine.Health = MathF.Max( MinHealth, mine.Health - damage );
		var left = mine.Health <= MinHealth ? 0 : (int)MathF.Ceiling( count * mine.Health / max );
		while ( mine.Left > left && !mine.IsGone ) SetOffMine( mine, mine.Position );
	}

	/// <summary>Kills soldiers and the crews of vehicles, and leaves the vehicles.</summary>
	void NeutronBlast( Vector2 at, float radius, Unit shooter, WeaponTemplate weapon )
	{
		foreach ( var unit in Units.Where( x => x.Alive && x.Inside is null && x.Team != shooter.Team && Vector2.Distance( x.Position, at ) <= radius ).ToArray() )
		{
			foreach ( var soldier in unit.Garrison.ToArray() )
			{
				Leave( soldier );
				Kill( soldier, weapon.DeathType );
			}
			if ( unit.Template.KindOf.Contains( "INFANTRY" ) ) Kill( unit, weapon.DeathType );
			else if ( unit.Team != 0 && unit.Template.KindOf.Contains( "VEHICLE" ) && !unit.Template.KindOf.Contains( "DRONE" ) )
			{
				Stop( unit );
				unit.Team = 0;
				Abandoned?.Invoke( unit );
			}
		}
	}

	// ---- Clearing

	WeaponTemplate DisarmerOf( Unit unit ) => unit.IsDozer ? weapons.GetValueOrDefault( unit.Template.MineClearer ?? "" ) : null;

	/// <summary>Sends a dozer to disarm the mines around a place.</summary>
	public bool ClearMines( Unit dozer, Vector2 at )
	{
		if ( DisarmerOf( dozer ) is null || !dozer.IsReady ) return false;
		Stop( dozer );
		dozer.ClearAt = at;
		Go( dozer, at );
		return true;
	}

	Mine NearestMine( Unit dozer, Vector2 at, float range ) => Mines.Where( x => x.Left > 0 && x.Team != dozer.Team && IsSeenBy( x, dozer.Team ) && Vector2.Distance( x.Position, at ) <= range )
		.MinBy( x => Vector2.Distance( x.Position, at ) );

	void DoClear( Unit dozer )
	{
		if ( DisarmerOf( dozer ) is not { } weapon ) return;
		if ( dozer.Work is not null || (dozer.Path.Count > 0 && dozer.Clearing is null && dozer.ClearAt is null) )
		{
			dozer.IdleSince = Frame;
			return;
		}

		if ( dozer.Clearing is null )
		{
			if ( (Frame + dozer.Id) % LookEvery != 0 ) return;
			if ( dozer.ClearAt is { } place )
			{
				dozer.Clearing = NearestMine( dozer, place, weapon.ContinueRange );
				if ( dozer.Clearing is not null || dozer.Path.Count == 0 ) dozer.ClearAt = null;
			}
			// One with nothing to do looks for some by itself
			else if ( Frame - dozer.IdleSince > dozer.Template.Economy.BoredFrames ) dozer.Clearing = NearestMine( dozer, dozer.Position, dozer.Template.Economy.BoredRange );
			dozer.DisarmFrame = 0;
			return;
		}

		var mine = dozer.Clearing;
		if ( mine.Left == 0 || !IsSeenBy( mine, dozer.Team ) )
		{
			(dozer.Clearing, dozer.DisarmFrame) = (null, 0);
			return;
		}
		if ( dozer.DistanceTo( mine.Position ) > mine.Template.MajorRadius + weapon.AttackRange )
		{
			dozer.DisarmFrame = 0;
			if ( Frame < dozer.NextPathFrame ) return;
			dozer.NextPathFrame = Frame + IniFile.FramesPerSecond;
			Go( dozer, mine.Position );
			if ( dozer.Path.Count == 0 ) (dozer.Clearing, dozer.IdleSince) = (null, Frame);
			return;
		}

		dozer.Path.Clear();
		if ( dozer.DisarmFrame == 0 ) dozer.DisarmFrame = Math.Max( Frame, dozer.ClearReady ) + weapon.PreAttackDelay;
		if ( Frame < dozer.DisarmFrame ) return;

		(dozer.DisarmFrame, dozer.ClearReady, dozer.IdleSince) = (0, Frame + weapon.ClipReloadFrames, Frame);
		Disarmed?.Invoke( dozer, weapon, mine.Position );
		if ( mine.IsDraining || !mine.Template.Minefield.Regenerates ) RemoveMine( mine );
		else (mine.Health, mine.Left, mine.LastHurt) = (MinHealth, 0, Frame);
		dozer.Clearing = NearestMine( dozer, mine.Position, weapon.ContinueRange );
	}
}
