/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Upgrade.cpp, UpgradeModule.cpp, HordeUpdate.cpp, FireWeaponWhenDeadBehavior.cpp and Weapon.cpp.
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
using System.IO;
using System.Linq;

namespace SGenerals.Data;

/// <summary>Something a building researches for a whole side, or only for itself.</summary>
public sealed class UpgradeTemplate( string name )
{
	/// <summary>The original looks for this one by name too.</summary>
	public const string Nationalism = "Upgrade_Nationalism";

	public readonly string Name = name;
	public string Label = "", Image = "", Sound;
	public int Cost, Frames;
	/// <summary>Only for the object that bought it, such as a command centre's radar.</summary>
	public bool IsForOne;

	public static Dictionary<string, UpgradeTemplate> ReadAll( string text )
	{
		var all = new Dictionary<string, UpgradeTemplate>( StringComparer.OrdinalIgnoreCase );
		foreach ( var block in IniFile.Read( text ) )
		{
			var upgrade = all[block.Name] = new( block.Name );
			foreach ( var field in block.Fields.Where( x => x.Values.Length > 0 ) )
			{
				switch ( field.Name.ToLowerInvariant() )
				{
					case "displayname": upgrade.Label = field.Text; break;
					case "buttonimage": upgrade.Image = field.Text; break;
					case "researchsound": upgrade.Sound = field.Text; break;
					case "type": upgrade.IsForOne = field.Text.Equals( "OBJECT", StringComparison.OrdinalIgnoreCase ); break;
					case "buildcost": upgrade.Cost = field.Integer; break;
					case "buildtime": upgrade.Frames = (int)(field.Number * IniFile.FramesPerSecond); break;
				}
			}
		}
		return all;
	}
}

/// <summary>What an object does once its side has an upgrade.</summary>
public sealed class UpgradeEffect
{
	public string Kind = "", DeathWeapon, CommandSet, MineName, UpgradedMineName;
	/// <summary>UpgradedBy brings the better mines.</summary>
	public string[] TriggeredBy = [], ConflictsWith = [], UpgradedBy = [];
	public bool NeedsAll, StartsActive, WorksWithoutPower;
	public DeathTypes Deaths = new();

	/// <summary>Null for a module this project doesn't carry out yet.</summary>
	public static UpgradeEffect Read( IniFile.Block module )
	{
		if ( module.Name is not ("WeaponSetUpgrade" or "WeaponBonusUpgrade" or "LocomotorSetUpgrade" or "RadarUpgrade" or "FireWeaponWhenDeadBehavior" or "CommandSetUpgrade" or "ArmorUpgrade" or "GenerateMinefieldBehavior") ) return null;
		var effect = new UpgradeEffect { Kind = module.Name };
		foreach ( var field in module.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "triggeredby": effect.TriggeredBy = field.Values; break;
				case "conflictswith": effect.ConflictsWith = field.Values; break;
				case "requiresalltriggers": effect.NeedsAll = field.Flag; break;
				case "startsactive": effect.StartsActive = field.Flag; break;
				case "disableproof": effect.WorksWithoutPower = field.Flag; break;
				case "commandset": effect.CommandSet = field.Text; break;
				case "minename": effect.MineName = field.Text; break;
				case "upgradedminename": effect.UpgradedMineName = field.Text; break;
				case "upgradedtriggeredby": effect.UpgradedBy = field.Values; break;
				case "deathweapon": effect.DeathWeapon = field.Text; break;
				case "deathtypes": effect.Deaths = new( field ); break;
			}
		}
		return effect;
	}

	public bool IsActive( Func<string, bool> has )
		=> !ConflictsWith.Any( has ) && (StartsActive || (TriggeredBy.Length > 0 && (NeedsAll ? TriggeredBy.All( has ) : TriggeredBy.Any( has ))));
}

/// <summary>How a patch of mines goes off and grows back.</summary>
public sealed class Minefield
{
	public string Weapon;
	public int Count = 1, HealEvery = 1, HealAfter;
	public float MoveAgain = 1, DrainPerFrame, HealAmount;
	public bool Regenerates;

	/// <summary>Healing is in a module of its own, which is listed after this one.</summary>
	public void Read( IniFile.Block module )
	{
		foreach ( var field in module.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "detonationweapon": Weapon = field.Text; break;
				case "numvirtualmines": Count = Math.Max( field.Integer, 1 ); break;
				case "repeatdetonatemovethresh": MoveAgain = field.Number; break;
				case "regenerates": Regenerates = field.Flag; break;
				case "degenpercentpersecondaftercreatordies": DrainPerFrame = field.Speed / 100; break;
				case "healingamount": HealAmount = field.Number; break;
				case "healingdelay": HealEvery = Math.Max( field.Frames, 1 ); break;
				case "starthealingdelay": HealAfter = field.Frames; break;
			}
		}
	}
}

/// <summary>When units standing together count as a horde, which shoots faster.</summary>
public sealed class Horde
{
	public int Count, CheckEvery = IniFile.FramesPerSecond;
	/// <summary>A unit at the edge joins in when it's this close to one that has enough others around it.</summary>
	public float Radius, EdgeRadius = 20;
	public string[] KindOf = [];
	public bool SameKindOnly, AllowsNationalism = true;

	public static Horde Read( IniFile.Block module )
	{
		var horde = new Horde();
		foreach ( var field in module.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "count": horde.Count = field.Integer; break;
				case "updaterate": horde.CheckEvery = Math.Max( field.Frames, 1 ); break;
				case "radius": horde.Radius = field.Number; break;
				case "ruboffradius": horde.EdgeRadius = field.Number; break;
				case "kindof": horde.KindOf = field.Values; break;
				case "exactmatch": horde.SameKindOnly = field.Flag; break;
				case "allowednationalism": horde.AllowsNationalism = field.Flag; break;
			}
		}
		return horde;
	}
}

/// <summary>How much better a weapon gets under a condition, such as HORDE or PLAYER_UPGRADE.</summary>
public sealed class WeaponBonuses
{
	readonly Dictionary<(string Condition, string Field), float> extras = new();

	/// <summary>Reads "HORDE RATE_OF_FIRE 150%".</summary>
	public void Read( IniFile.Field field )
	{
		if ( field.Values.Length < 3 ) throw new InvalidDataException( $"{field.Name} should be a condition, what it changes and a percentage" );
		extras[(field.Values[0].ToUpperInvariant(), field.Values[1].ToUpperInvariant())] = IniFile.ParseNumber( field.Values[2] ) / 100 - 1;
	}

	/// <summary>What all the conditions add together. 0.25 is a quarter more.</summary>
	public float Extra( IEnumerable<string> conditions, string field ) => conditions.Sum( x => extras.GetValueOrDefault( (x, field) ) );
}
