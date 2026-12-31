/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Weapon.cpp, Armor.cpp and Locomotor.cpp.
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

/// <summary>What a weapon does. Times are in frames, speeds in distance per frame, angles in radians.</summary>
// shortcut: only the fields the first playable slice needs, add others with the feature that uses them
public sealed class WeaponTemplate
{
	public string Name;
	public float PrimaryDamage, PrimaryDamageRadius, SecondaryDamage, SecondaryDamageRadius;
	public float AttackRange, MinimumAttackRange, ContinueRange, ScatterRadius, AimDelta;
	public float Speed = 999999;
	public string DamageType = "EXPLOSION", ProjectileObject, FireSound, FireFX, DetonationFX, DeathType = "NORMAL";
	public int ClipSize, ClipReloadFrames, MinShotDelay, MaxShotDelay, PreAttackDelay;
	/// <summary>Shots in a row before it speeds up, and again, for guns that do.</summary>
	public int SpinShotsMean, SpinShotsFast, SpinCoastFrames;
	public readonly WeaponBonuses Bonuses = new();
	public bool AntiGround = true, AntiAirborneVehicle, AntiAirborneInfantry;

	/// <summary>Who the blast hurts. The unit aimed at is always hurt.</summary>
	public bool HurtsAllies = true, HurtsEnemies = true, HurtsNeutrals = true;

	public WeaponTemplate( IniFile.Block block )
	{
		Name = block.Name;
		foreach ( var field in block.Fields )
		{
			switch ( field.Name )
			{
				case "PrimaryDamage": PrimaryDamage = field.Number; break;
				case "PrimaryDamageRadius": PrimaryDamageRadius = field.Number; break;
				case "SecondaryDamage": SecondaryDamage = field.Number; break;
				case "SecondaryDamageRadius": SecondaryDamageRadius = field.Number; break;
				case "AttackRange": AttackRange = field.Number; break;
				case "ContinueAttackRange": ContinueRange = field.Number; break;
				case "MinimumAttackRange": MinimumAttackRange = field.Number; break;
				case "ScatterRadius": ScatterRadius = field.Number; break;
				case "AcceptableAimDelta": AimDelta = field.Radians; break;
				case "WeaponSpeed": Speed = field.Speed; break;
				case "DamageType": DamageType = field.Text.ToUpperInvariant(); break;
				case "ProjectileObject": ProjectileObject = field.Text; break;
				case "FireSound": FireSound = field.Text; break;
				case "FireFX": FireFX = field.Text; break;
				case "ProjectileDetonationFX": DetonationFX = field.Text; break;
				case "DeathType": DeathType = field.Text.ToUpperInvariant(); break;
				case "ClipSize": ClipSize = field.Integer; break;
				case "ClipReloadTime": ClipReloadFrames = field.Frames; break;
				case "PreAttackDelay": PreAttackDelay = field.Frames; break;
				case "ContinuousFireOne": SpinShotsMean = field.Integer; break;
				case "ContinuousFireTwo": SpinShotsFast = field.Integer; break;
				case "ContinuousFireCoast": SpinCoastFrames = field.Frames; break;
				case "WeaponBonus": Bonuses.Read( field ); break;
				case "AntiGround": AntiGround = field.Flag; break;
				case "AntiAirborneVehicle": AntiAirborneVehicle = field.Flag; break;
				case "AntiAirborneInfantry": AntiAirborneInfantry = field.Flag; break;
				case "RadiusDamageAffects":
					HurtsAllies = field.Values.Contains( "ALLIES" );
					HurtsEnemies = field.Values.Contains( "ENEMIES" );
					HurtsNeutrals = field.Values.Contains( "NEUTRALS" );
					break;
				case "DelayBetweenShots": ReadShotDelay( field ); break;
			}
		}
	}

	/// <summary>Either one time, or "Min:200 Max:400" for a random one.</summary>
	void ReadShotDelay( IniFile.Field field )
	{
		if ( !field.Text.StartsWith( "Min:", StringComparison.OrdinalIgnoreCase ) )
		{
			MinShotDelay = MaxShotDelay = field.Frames;
			return;
		}

		MinShotDelay = IniFile.ToFrames( IniFile.ParseNumber( field.Values[0][4..] ) );
		MaxShotDelay = IniFile.ToFrames( IniFile.ParseNumber( field.Values[1][4..] ) );
	}
}

/// <summary>How much of each damage type gets through.</summary>
public sealed class ArmorTemplate
{
	readonly Dictionary<string, float> scales = new( StringComparer.OrdinalIgnoreCase );
	float standard = 1;

	public ArmorTemplate( IniFile.Block block )
	{
		foreach ( var field in block.Fields )
		{
			if ( field.Name != "Armor" ) continue;

			var scale = IniFile.ParseNumber( field.Values[1] ) / 100;
			if ( field.Text.Equals( "Default", StringComparison.OrdinalIgnoreCase ) )
			{
				// Default replaces everything set above it
				scales.Clear();
				standard = scale;
			}
			else
			{
				scales[field.Text] = scale;
			}
		}
	}

	public float Adjust( string damageType, float damage )
	{
		if ( damageType is "UNRESISTABLE" or "SUBDUAL_UNRESISTABLE" ) return damage;
		return MathF.Max( 0, damage * scales.GetValueOrDefault( damageType, standard ) );
	}
}

/// <summary>How something moves. Speeds are per frame, angles in radians.</summary>
// shortcut: ground movement only, add lift, thrust and suspension with aircraft and vehicle physics
public sealed class LocomotorTemplate
{
	public string Name, Appearance = "OTHER";
	public string[] Surfaces = [];
	public float Speed, MinSpeed, TurnRate, Acceleration, Braking = 99999, CloseEnough = 1, MinTurnSpeed = 99999, ExtraFriction;
	/// <summary>The same for units that are badly hurt.</summary>
	public float SpeedDamaged = -1, TurnRateDamaged = -1, AccelerationDamaged = -1;
	/// <summary>Where on its body it turns, from -1 at the back to 1 at the front.</summary>
	public float TurnPivot;
	public bool CanReverse;

	public LocomotorTemplate( IniFile.Block block )
	{
		Name = block.Name;
		foreach ( var field in block.Fields )
		{
			switch ( field.Name )
			{
				case "Surfaces": Surfaces = field.Values; break;
				case "Speed": Speed = field.Speed; break;
				case "MinSpeed": MinSpeed = field.Speed; break;
				case "TurnRate": TurnRate = field.RadiansPerFrame; break;
				case "SpeedDamaged": SpeedDamaged = field.Speed; break;
				case "TurnRateDamaged": TurnRateDamaged = field.RadiansPerFrame; break;
				case "AccelerationDamaged": AccelerationDamaged = field.Acceleration; break;
				case "MinTurnSpeed": MinTurnSpeed = field.Speed; break;
				case "Extra2DFriction": ExtraFriction = field.Speed; break;
				case "TurnPivotOffset": TurnPivot = field.Number; break;
				case "CanMoveBackwards": CanReverse = field.Flag; break;
				case "Acceleration": Acceleration = field.Acceleration; break;
				case "Braking": Braking = field.Acceleration; break;
				case "Appearance": Appearance = field.Text; break;
				case "CloseEnoughDist": CloseEnough = field.Number; break;
			}
		}

		if ( SpeedDamaged < 0 ) SpeedDamaged = Speed;
		if ( TurnRateDamaged < 0 ) TurnRateDamaged = TurnRate;
		if ( AccelerationDamaged < 0 ) AccelerationDamaged = Acceleration;

		// Winged craft can't stop in the air
		if ( Appearance == "WINGS" && MinSpeed <= 0 ) MinSpeed = 0.01f;
	}
}
