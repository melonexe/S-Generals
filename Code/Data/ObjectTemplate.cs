/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ThingTemplate.cpp, ThingFactory.cpp and WeaponSet.cpp.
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

/// <summary>What a unit, building or prop is.</summary>
// shortcut: only the fields the first playable slice needs, and no Add/Remove/ReplaceModule, which only map files use
public sealed class ObjectTemplate
{
	public sealed record Set( string[] Conditions, Dictionary<string, string> Values )
	{
		/// <summary>By slot, the kinds of target a weapon is always chosen against.</summary>
		public readonly Dictionary<string, string[]> PreferredAgainst = new( StringComparer.OrdinalIgnoreCase );
		/// <summary>Slots only used when someone picks them.</summary>
		public readonly HashSet<string> OnlyByHand = new( StringComparer.OrdinalIgnoreCase );
	}

	public string Name, Side = "", Model = "", Geometry = "SPHERE";
	public HashSet<string> KindOf = new( StringComparer.OrdinalIgnoreCase );
	public float VisionRange, MaxHealth, Scale = 1, MajorRadius = 1, MinorRadius = 1, Height = 1, TurretTurnRate;
	public bool HasTurret;
	public int BuildCost, BuildFrames, RefundValue, EnergyProduction, MaxCount;
	/// <summary>Radians.</summary>
	public float PlacementAngle;
	/// <summary>How the radar shows it: STRUCTURE, UNIT, LOCAL_UNIT_ONLY or NOT_ON_RADAR. INVALID leaves it to the rules.</summary>
	public string RadarPriority = "INVALID";
	public string DisplayName = "", CommandSet = "", ButtonImage = "", Portrait = "";
	/// <summary>The upgrades shown beside the portrait, by number from 1.</summary>
	public Dictionary<int, string> ShownUpgrades = new();

	/// <summary>What the player must own first. Any one name in a row will do.</summary>
	public List<string[]> Prerequisites = new();
	/// <summary>Some objects also need a general's promotion, which nobody can earn yet.</summary>
	public bool NeedsScience;
	public Economy Economy = new();

	/// <summary>Set name, such as SET_NORMAL, to the locomotors in it.</summary>
	public Dictionary<string, string[]> Locomotors = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Values are weapon names by slot: PRIMARY, SECONDARY, TERTIARY.</summary>
	public List<Set> WeaponSets = new();
	public List<Set> ArmorSets = new();

	/// <summary>What to show for each condition. Empty when the object has no model.</summary>
	public List<ModelState> States = new();
	HashSet<string> ignored = new();

	/// <summary>What the object's own sounds are called, such as VoiceMove or SoundMoveStart.</summary>
	public Dictionary<string, string> Sounds = new( StringComparer.OrdinalIgnoreCase );
	public List<Death> Deaths = new();
	public List<UpgradeEffect> Upgrades = new();
	/// <summary>How many soldiers fit inside, and the sounds they make going in and out.</summary>
	public int GarrisonMax;
	public string EnterSound, ExitSound;
	/// <summary>Null when it isn't one.</summary>
	public Minefield Minefield;
	/// <summary>How far away it notices hidden mines, and how far its neutron blast reaches.</summary>
	public float MineSight, NeutronRadius;
	/// <summary>Null when it can't form one.</summary>
	public Horde Horde;

	/// <summary>How often it looks for someone to shoot, and whether ordinary buildings count.</summary>
	public int LookFrames = 2 * IniFile.FramesPerSecond;
	public bool AttacksBuildings, IgnoresEnemies = true;

	bool ownWeapons, ownArmor, ownModel, ownDeaths, ownPrerequisites;

	public ModelState StateFor( IEnumerable<string> conditions ) => ModelState.Best( States, conditions.Where( x => !ignored.Contains( x ) ).ToHashSet() );

	/// <summary>Reads object files in the order the original does: the default file first.</summary>
	public static Dictionary<string, ObjectTemplate> ReadAll( IEnumerable<string> texts )
	{
		var all = new Dictionary<string, ObjectTemplate>( StringComparer.OrdinalIgnoreCase );
		foreach ( var block in texts.SelectMany( IniFile.Read ) )
		{
			var copied = block.Type.ToLowerInvariant() switch
			{
				"object" => all.GetValueOrDefault( "DefaultThingTemplate" ),
				"objectreskin" => all.GetValueOrDefault( block.Parent ) ?? throw new InvalidDataException( $"{block.Name} reskins {block.Parent}, which isn't defined yet" ),
				_ => throw new InvalidDataException( $"Expected an Object, not {block.Type} {block.Name}" )
			};

			var template = copied?.Copy() ?? new ObjectTemplate();
			template.Name = block.Name;
			template.Read( block );
			all[block.Name] = template;
		}
		return all;
	}

	/// <summary>An upgrade can switch a unit to other weapons.</summary>
	public Set WeaponSetFor( bool isUpgraded ) => (isUpgraded ? WeaponSets.FirstOrDefault( x => x.Conditions is ["PLAYER_UPGRADE"] ) : null) ?? Plain( WeaponSets );
	public string WeaponIn( string slot, bool isUpgraded = false ) => WeaponSetFor( isUpgraded )?.Values.GetValueOrDefault( slot );
	public string Armor => Plain( ArmorSets )?.Values.GetValueOrDefault( "Armor" );

	public string UpgradedArmor => ArmorSets.FirstOrDefault( x => x.Conditions is ["PLAYER_UPGRADE"] )?.Values.GetValueOrDefault( "Armor" );
	public string MineClearer => WeaponSets.FirstOrDefault( x => x.Conditions is ["MINE_CLEARING_DETAIL"] )?.Values.GetValueOrDefault( "PRIMARY" );

	static Set Plain( List<Set> sets ) => sets.FirstOrDefault( x => x.Conditions.Length == 0 );

	ObjectTemplate Copy() => new()
	{
		Side = Side, Model = Model, Geometry = Geometry,
		VisionRange = VisionRange, MaxHealth = MaxHealth, Scale = Scale, BuildCost = BuildCost, BuildFrames = BuildFrames, RefundValue = RefundValue,
		EnergyProduction = EnergyProduction, MaxCount = MaxCount, PlacementAngle = PlacementAngle, DisplayName = DisplayName, CommandSet = CommandSet,
		RadarPriority = RadarPriority, ButtonImage = ButtonImage, Portrait = Portrait, ShownUpgrades = new( ShownUpgrades ), Prerequisites = Prerequisites, NeedsScience = NeedsScience, Economy = Economy.Copy(),
		MajorRadius = MajorRadius, MinorRadius = MinorRadius, Height = Height,
		HasTurret = HasTurret, TurretTurnRate = TurretTurnRate, States = States, ignored = ignored,
		KindOf = new( KindOf, KindOf.Comparer ),
		Locomotors = new( Locomotors, Locomotors.Comparer ),
		WeaponSets = new( WeaponSets ),
		ArmorSets = new( ArmorSets ),
		Sounds = new( Sounds, Sounds.Comparer ),
		Deaths = new( Deaths ), Upgrades = new( Upgrades ), Horde = Horde, GarrisonMax = GarrisonMax, EnterSound = EnterSound, ExitSound = ExitSound, Minefield = Minefield, MineSight = MineSight, NeutronRadius = NeutronRadius,
		LookFrames = LookFrames, AttacksBuildings = AttacksBuildings, IgnoresEnemies = IgnoresEnemies
	};

	void Read( IniFile.Block block )
	{
		foreach ( var field in block.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "side": Side = field.Text; break;
				case "kindof": ReadKindOf( field.Values ); break;
				case "visionrange": VisionRange = field.Number; break;
				case "buildcost": BuildCost = field.Integer; break;
				case "buildtime": BuildFrames = (int)(field.Number * IniFile.FramesPerSecond); break;
				case "refundvalue": RefundValue = field.Integer; break;
				case "energyproduction": EnergyProduction = field.Integer; break;
				// The other value is a word that leaves the limit to the superweapon setting
				case "maxsimultaneousoftype": MaxCount = char.IsAsciiDigit( field.Text[0] ) ? field.Integer : 0; break;
				case "placementviewangle": PlacementAngle = field.Radians; break;
				case "displayname": DisplayName = field.Text; break;
				case "commandset": CommandSet = field.Values.FirstOrDefault( "" ); break;
				case "buttonimage": ButtonImage = field.Values.FirstOrDefault( "" ); break;
				case "selectportrait": Portrait = field.Values.FirstOrDefault( "" ); break;
				case "upgradecameo1" or "upgradecameo2" or "upgradecameo3" or "upgradecameo4" or "upgradecameo5": ShownUpgrades[field.Name[^1] - '0'] = field.Values.FirstOrDefault( "" ); break;
				case "radarpriority": RadarPriority = field.Text.ToUpperInvariant(); break;
				case "scale": Scale = field.Number; break;
				case "geometry": Geometry = field.Text.ToUpperInvariant(); break;
				case "geometrymajorradius": MajorRadius = field.Number; break;
				case "geometryminorradius": MinorRadius = field.Number; break;
				case "geometryheight": Height = field.Number; break;
				case "locomotor": Locomotors[field.Text] = field.Values.Skip( 1 ).ToArray(); break;
				case var name when (name.StartsWith( "voice" ) || name.StartsWith( "sound" )) && field.Values.Length > 0: Sounds[name] = field.Text; break;
			}
		}

		foreach ( var child in block.Children )
		{
			switch ( child.Type.ToLowerInvariant() )
			{
				// The first set an object lists replaces the ones it inherited
				case "weaponset":
					if ( !ownWeapons ) WeaponSets.Clear();
					ownWeapons = true;
					WeaponSets.Add( ReadSet( child, "Weapon" ) );
					break;
				case "armorset":
					if ( !ownArmor ) ArmorSets.Clear();
					ownArmor = true;
					ArmorSets.Add( ReadSet( child, "Armor" ) );
					break;
				case "prerequisites":
					if ( !ownPrerequisites ) (Prerequisites, NeedsScience) = (new(), false);
					ownPrerequisites = true;
					Prerequisites.AddRange( child.Fields.Where( x => x.Name.Equals( "Object", StringComparison.OrdinalIgnoreCase ) ).Select( x => x.Values ) );
					NeedsScience |= child.Fields.Any( x => x.Name.Equals( "Science", StringComparison.OrdinalIgnoreCase ) );
					break;
				case "unitspecificsounds":
					foreach ( var field in child.Fields.Where( x => x.Values.Length > 0 ) ) Sounds[field.Name] = field.Text;
					break;
				case "body":
					foreach ( var field in child.Fields )
						if ( field.Name.Equals( "MaxHealth", StringComparison.OrdinalIgnoreCase ) ) MaxHealth = field.Number;
					break;
				case "draw":
					if ( ownModel ) break;
					var states = ModelState.ReadAll( child );
					if ( ModelState.Best( states, new HashSet<string>() ) is not { Model: not "" } rest ) break;
					(Model, States, ownModel) = (rest.Model, states, true);
					ignored = child.Fields.Where( x => x.Name.Equals( "IgnoreConditionStates", StringComparison.OrdinalIgnoreCase ) ).SelectMany( x => x.Values ).Select( x => x.ToUpperInvariant() ).ToHashSet();
					break;
				case "behavior":
					Economy.Read( child );
					ReadLooking( child );
					if ( UpgradeEffect.Read( child ) is { } effect ) Upgrades.Add( effect );
					if ( child.Name == "HordeUpdate" ) Horde = Horde.Read( child );
					if ( child.Name == "GarrisonContain" ) ReadGarrison( child );
					if ( child.Name == "MinefieldBehavior" ) (Minefield = new()).Read( child );
					if ( child.Name == "AutoHealBehavior" ) Minefield?.Read( child );
					if ( child.Name == "StealthDetectorUpdate" ) ReadDetector( child );
					if ( child.Name == "NeutronBlastBehavior" ) NeutronRadius = child.Fields.FirstOrDefault( x => x.Name == "BlastRadius" ) is { Name: not null } blast ? blast.Number : 10;
					if ( Death.Read( child ) is { } death )
					{
						if ( !ownDeaths ) Deaths.Clear();
						ownDeaths = true;
						Deaths.Add( death );
					}
					if ( child.Children.FirstOrDefault( x => x.Type.Equals( "Turret", StringComparison.OrdinalIgnoreCase ) ) is { } turret ) ReadTurret( turret );
					break;
			}
		}
	}

	/// <summary>"A B" sets the list, "+A -B" changes the inherited one.</summary>
	void ReadKindOf( string[] words )
	{
		if ( words.Length > 0 && words[0][0] is not ('+' or '-') ) KindOf.Clear();
		foreach ( var word in words )
		{
			if ( word[0] == '-' ) KindOf.Remove( word[1..] );
			else if ( !word.Equals( "NONE", StringComparison.OrdinalIgnoreCase ) ) KindOf.Add( word.TrimStart( '+' ) );
		}
	}

	void ReadLooking( IniFile.Block block )
	{
		foreach ( var field in block.Fields )
		{
			if ( field.Name.Equals( "MoodAttackCheckRate", StringComparison.OrdinalIgnoreCase ) ) LookFrames = field.Frames;
			if ( !field.Name.Equals( "AutoAcquireEnemiesWhenIdle", StringComparison.OrdinalIgnoreCase ) ) continue;
			IgnoresEnemies = !field.Values.Contains( "Yes", StringComparer.OrdinalIgnoreCase );
			AttacksBuildings = field.Values.Contains( "ATTACK_BUILDINGS", StringComparer.OrdinalIgnoreCase );
		}
	}

	static Set ReadSet( IniFile.Block block, string valueField )
	{
		var conditions = Array.Empty<string>();
		var values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var field in block.Fields )
		{
			if ( field.Name.Equals( "Conditions", StringComparison.OrdinalIgnoreCase ) )
				conditions = field.Values.Where( x => !x.Equals( "None", StringComparison.OrdinalIgnoreCase ) ).ToArray();
			else if ( field.Name.Equals( valueField, StringComparison.OrdinalIgnoreCase ) )
				values[field.Values.Length > 1 ? field.Text : valueField] = field.Values[^1];
		}
		var set = new Set( conditions, values );
		foreach ( var field in block.Fields.Where( x => x.Values.Length > 1 ) )
		{
			if ( field.Name.Equals( "PreferredAgainst", StringComparison.OrdinalIgnoreCase ) ) set.PreferredAgainst[field.Text] = field.Values[1..];
			if ( field.Name.Equals( "AutoChooseSources", StringComparison.OrdinalIgnoreCase ) && field.Values.Contains( "NONE", StringComparer.OrdinalIgnoreCase ) ) set.OnlyByHand.Add( field.Text );
		}
		return set;
	}

	/// <summary>Sees as far as the object does unless it says otherwise.</summary>
	void ReadDetector( IniFile.Block module )
	{
		var range = module.Fields.FirstOrDefault( x => x.Name == "DetectionRange" );
		if ( module.Fields.Any( x => x.Name == "ExtraRequiredKindOf" && !x.Values.Contains( "MINE" ) ) ) return;
		MineSight = range.Name is not null && range.Number > 0 ? range.Number : VisionRange;
	}

	void ReadGarrison( IniFile.Block module )
	{
		foreach ( var field in module.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "containmax": GarrisonMax = field.Integer; break;
				case "entersound": EnterSound = field.Text; break;
				case "exitsound": ExitSound = field.Text; break;
			}
		}
	}

	void ReadTurret( IniFile.Block turret )
	{
		HasTurret = true;
		foreach ( var field in turret.Fields )
			if ( field.Name.Equals( "TurretTurnRate", StringComparison.OrdinalIgnoreCase ) ) TurretTurnRate = field.RadiansPerFrame;
	}
}