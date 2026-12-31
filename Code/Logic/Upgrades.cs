/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ProductionUpdate.cpp, Player.cpp, UpgradeModule.cpp, HordeUpdate.cpp, AIUpdate.cpp, FiringTracker.cpp, FireWeaponWhenDeadBehavior.cpp and Weapon.cpp.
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
	/// <summary>What it bought only for itself.</summary>
	internal readonly HashSet<string> OwnUpgrades = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Set by its side's upgrades.</summary>
	internal bool HasBetterWeapons, HasWeaponBonus, HasNationalism;
	/// <summary>True among enough of its kind, or next to one that is.</summary>
	public bool InHorde;
	internal bool IsHordeCore;

	/// <summary>How fast a gun that spins up is going, in the original's words, or null.</summary>
	internal string Spin;
	internal int ShotsInRow, SpinDownFrame;
	internal Unit SpinTarget;

	internal IEnumerable<string> WeaponConditions()
	{
		if ( HasWeaponBonus ) yield return "PLAYER_UPGRADE";
		if ( Inside is not null ) yield return "GARRISONED";
		if ( InHorde ) yield return "HORDE";
		if ( HasNationalism && (!InHorde || Template.Horde.AllowsNationalism) ) yield return UpgradedHorde;
		if ( Spin is not null ) yield return Spin;
	}
	const string UpgradedHorde = "NATIONALISM";
}

public sealed partial class Battle
{
	const string SpinSlow = "CONTINUOUS_FIRE_SLOW", SpinMean = "CONTINUOUS_FIRE_MEAN", SpinFast = "CONTINUOUS_FIRE_FAST";

	/// <summary>Command set name to the upgrades its buttons research.</summary>
	public Dictionary<string, HashSet<string>> Researches { get; init; } = new();
	public Dictionary<string, UpgradeTemplate> Upgrades { get; init; } = new();
	/// <summary>Building, upgrade.</summary>
	public event Action<Unit, UpgradeTemplate> Researched;
	/// <summary>Something blew up as it died.</summary>
	public event Action<Unit, WeaponTemplate> BlewUp;

	readonly HashSet<(int Team, string Name)> researched = new();
	public bool HasUpgrade( int team, string name ) => researched.Contains( (team, name) );
	/// <summary>Whether this one has it, from its side or by itself.</summary>
	public bool HasUpgrade( Unit unit, string name ) => unit.OwnUpgrades.Contains( name ) || HasUpgrade( unit.Team, name );

	/// <summary>A side sees its radar while something of its own has one and there's enough power.</summary>
	public bool HasRadar( int team )
	{
		var radars = Owned( team ).Where( x => !x.IsUnderConstruction ).SelectMany( x => x.Template.Upgrades.Where( effect => effect.Kind == "RadarUpgrade" && IsActive( effect, x ) ) ).ToArray();
		return radars.Any( x => x.WorksWithoutPower ) || (radars.Length > 0 && HasPower( team ));
	}

	public MakeAnswer CanResearch( Unit building, UpgradeTemplate upgrade )
	{
		if ( !building.IsReady || Researches.GetValueOrDefault( CommandSetOf( building ) )?.Contains( upgrade.Name ) != true ) return MakeAnswer.NotFromHere;
		if ( HasUpgrade( building, upgrade.Name ) ) return MakeAnswer.AlreadyDone;
		if ( (upgrade.IsForOne ? [building] : Owned( building.Team )).Any( x => x.Queue.Any( job => job.Upgrade == upgrade ) ) ) return MakeAnswer.Underway;
		if ( building.Queue.Count >= building.Template.Economy.MaxQueue ) return MakeAnswer.QueueFull;
		return upgrade.Cost > MoneyOf( building.Team ) ? MakeAnswer.NoMoney : MakeAnswer.Ok;
	}

	public MakeAnswer Research( Unit building, UpgradeTemplate upgrade )
	{
		var answer = CanResearch( building, upgrade );
		if ( answer != MakeAnswer.Ok ) return answer;
		Pay( building.Team, -upgrade.Cost );
		building.Queue.Add( new Unit.Job { Upgrade = upgrade } );
		return answer;
	}

	/// <summary>Unlike training, research takes as long when power is short.</summary>
	void DoResearch( Unit building, Unit.Job job )
	{
		job.Frames++;
		job.Done = MathF.Min( 1, job.Frames / (float)Math.Max( job.Upgrade.Frames, 1 ) );
		if ( job.Done < 1 ) return;

		building.Queue.Remove( job );
		if ( job.Upgrade.IsForOne ) building.OwnUpgrades.Add( job.Upgrade.Name );
		else researched.Add( (building.Team, job.Upgrade.Name) );
		foreach ( var unit in Owned( building.Team ).ToArray() ) ApplyUpgrades( unit );
		Researched?.Invoke( building, job.Upgrade );
	}

	bool IsActive( UpgradeEffect effect, Unit unit ) => effect.IsActive( x => HasUpgrade( unit, x ) );
	bool HasEffect( ObjectTemplate template, Unit unit, string kind ) => template.Upgrades.Any( x => x.Kind == kind && IsActive( x, unit ) );

	void ApplyUpgrades( Unit unit )
	{
		var hadBetterWeapons = unit.HasBetterWeapons;
		unit.HasBetterWeapons = HasEffect( unit.Template, unit, "WeaponSetUpgrade" );
		unit.HasWeaponBonus = HasEffect( unit.Template, unit, "WeaponBonusUpgrade" );
		unit.HasNationalism = unit.Template.Horde is not null && HasUpgrade( unit.Team, UpgradeTemplate.Nationalism );
		if ( HasEffect( unit.Template, unit, "ArmorUpgrade" ) && armors.TryGetValue( unit.Template.UpgradedArmor ?? "", out var better ) ) unit.Armor = better;
		LayMines( unit );
		if ( hadBetterWeapons != unit.HasBetterWeapons ) unit.Guns = GunsFor( unit );

		var isFaster = HasEffect( unit.Template, unit, "LocomotorSetUpgrade" );
		if ( isFaster && locomotors.TryGetValue( unit.Template.Locomotors.GetValueOrDefault( "SET_NORMAL_UPGRADED" )?.FirstOrDefault() ?? "", out var faster ) ) unit.Locomotor = faster;
	}

	Unit.Gun[] GunsFor( Unit unit ) => new[] { "PRIMARY", "SECONDARY", "TERTIARY" }
		.Select( ( x, i ) => (Weapon: weapons.GetValueOrDefault( unit.Template.WeaponIn( x, unit.HasBetterWeapons ) ?? "" ), Slot: "ABC"[i], Name: x, Set: unit.Template.WeaponSetFor( unit.HasBetterWeapons )) )
		.Where( x => x.Weapon is not null )
		.Select( x => new Unit.Gun( x.Weapon, x.Slot ) { Preferred = x.Set.PreferredAgainst.GetValueOrDefault( x.Name ) ?? [], OnlyByHand = x.Set.OnlyByHand.Contains( x.Name ) } ).ToArray();

	/// <summary>1 when nothing makes the weapon better.</summary>
	float BonusOf( WeaponTemplate weapon, IEnumerable<string> conditions, string field ) => 1 + Rules.Bonuses.Extra( conditions, field ) + weapon.Bonuses.Extra( conditions, field );

	/// <summary>Better shells carry the bonus themselves, instead of the tank that fires them.</summary>
	float DamageShare( Unit unit, WeaponTemplate weapon )
	{
		var conditions = unit.WeaponConditions().ToHashSet();
		if ( Objects.TryGetValue( weapon.ProjectileObject ?? "", out var shell ) && HasEffect( shell, unit, "WeaponBonusUpgrade" ) ) conditions.Add( "PLAYER_UPGRADE" );
		return BonusOf( weapon, conditions, "DAMAGE" );
	}

	void CheckHorde( Unit unit )
	{
		if ( unit.Template.Horde is not { } horde || (Frame + unit.Id) % horde.CheckEvery != 0 ) return;
		var near = Owned( unit.Team ).Where( x => x != unit && x.Inside is null && unit.Inside is null && x.Template.Horde is not null && (!horde.SameKindOnly || x.Template == unit.Template)
			&& horde.KindOf.All( x.Template.KindOf.Contains ) && Gap( unit, x ) <= horde.Radius ).ToArray();
		unit.IsHordeCore = near.Length >= horde.Count - 1;
		unit.InHorde = unit.IsHordeCore || near.Any( x => x.IsHordeCore && Vector2.Distance( x.Position, unit.Position ) <= horde.EdgeRadius );
	}

	/// <summary>Some guns shoot faster the longer they keep at it.</summary>
	static void SpinUp( Unit unit, Unit.Gun gun, Unit target, int frame )
	{
		var weapon = gun.Template;
		if ( weapon.SpinShotsMean == 0 ) return;
		unit.ShotsInRow = target == unit.SpinTarget || frame < unit.SpinDownFrame ? unit.ShotsInRow + 1 : 1;
		unit.SpinTarget = target;
		unit.SpinDownFrame = gun.ReadyFrame + weapon.SpinCoastFrames;

		if ( unit.Spin == SpinMean )
		{
			if ( unit.ShotsInRow < weapon.SpinShotsMean ) SlowDown( unit );
			else if ( unit.ShotsInRow > weapon.SpinShotsFast ) unit.Spin = SpinFast;
		}
		else if ( unit.Spin == SpinFast )
		{
			if ( unit.ShotsInRow < weapon.SpinShotsFast ) SlowDown( unit );
		}
		else if ( unit.ShotsInRow > weapon.SpinShotsMean ) unit.Spin = SpinMean;
	}

	void CheckSpin( Unit unit )
	{
		if ( unit.SpinDownFrame == 0 || Frame <= unit.SpinDownFrame ) return;
		unit.SpinDownFrame = Frame + IniFile.FramesPerSecond;
		SlowDown( unit );
	}

	static void SlowDown( Unit unit )
	{
		if ( unit.Spin is SpinMean or SpinFast ) unit.Spin = SpinSlow;
		else (unit.Spin, unit.SpinDownFrame) = (null, 0);
		(unit.ShotsInRow, unit.SpinTarget) = (0, null);
	}

	void BlowUp( Unit unit, string deathType )
	{
		if ( unit.IsUnderConstruction ) return;
		foreach ( var effect in unit.Template.Upgrades.Where( x => x.DeathWeapon is not null && x.Deaths.Covers( deathType ) && IsActive( x, unit ) ) )
		{
			if ( !weapons.TryGetValue( effect.DeathWeapon, out var weapon ) ) continue;
			shots.Add( new Shot( Frame + 1, unit, null, unit.Position, weapon, 1 ) );
			BlewUp?.Invoke( unit, weapon );
		}
	}
}
