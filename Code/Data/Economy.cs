/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ProductionUpdate.cpp, DefaultProductionExitUpdate.cpp, QueueProductionExitUpdate.cpp, SupplyTruckAIUpdate.cpp, SupplyWarehouseDockUpdate.cpp and DozerAIUpdate.cpp.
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

// Inside the namespace, or s&box's own Vector2 would be used instead
using System.Numerics;

/// <summary>What an object's modules say about building, training and supplies. Times are in frames.</summary>
public sealed class Economy
{
	/// <summary>Where new units appear and first drive to, relative to the building. Null when it can't make any.</summary>
	public Vector2? CreatePoint;
	public Vector2 RallyPoint;
	public int ExitDelay, MaxQueue;
	/// <summary>Units that come more than one at a time.</summary>
	public Dictionary<string, int> Quantities = new( StringComparer.OrdinalIgnoreCase );
	public bool HasDoor;
	public int DoorOpening, DoorWait, DoorClosing, CompleteFrames;

	/// <summary>The unit a new building brings with it, or null.</summary>
	public string FreeUnit;

	public bool IsSupplySource, IsSupplyCenter, IsTruck, DeleteWhenEmpty;
	public int StartingBoxes, MaxBoxes, CenterDelay, SourceDelay;
	public float ScanDistance;

	/// <summary>Share of full health a dozer repairs each frame.</summary>
	public float RepairRate;
	/// <summary>How long an idle dozer waits before it looks for mines to clear, and how far it looks.</summary>
	public int BoredFrames;
	public float BoredRange;

	public Economy Copy() => new()
	{
		CreatePoint = CreatePoint, RallyPoint = RallyPoint, ExitDelay = ExitDelay, MaxQueue = MaxQueue, Quantities = new( Quantities, Quantities.Comparer ),
		HasDoor = HasDoor, DoorOpening = DoorOpening, DoorWait = DoorWait, DoorClosing = DoorClosing, CompleteFrames = CompleteFrames, FreeUnit = FreeUnit,
		IsSupplySource = IsSupplySource, IsSupplyCenter = IsSupplyCenter, IsTruck = IsTruck, DeleteWhenEmpty = DeleteWhenEmpty,
		StartingBoxes = StartingBoxes, MaxBoxes = MaxBoxes, CenterDelay = CenterDelay, SourceDelay = SourceDelay, ScanDistance = ScanDistance, RepairRate = RepairRate, BoredFrames = BoredFrames, BoredRange = BoredRange
	};

	public void Read( IniFile.Block module )
	{
		IniFile.Field? Find( string name )
		{
			foreach ( var field in module.Fields ) if ( field.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) return field;
			return null;
		}
		float Number( string name, float usual = 0 ) => Find( name )?.Number ?? usual;
		int Frames( string name ) => Find( name )?.Frames ?? 0;
		bool Flag( string name ) => Find( name )?.Flag ?? false;

		switch ( module.Name )
		{
			case "ProductionUpdate":
				MaxQueue = (int)Number( "MaxQueueEntries", 9 );
				HasDoor = Number( "NumDoorAnimations" ) > 0;
				(DoorOpening, DoorWait, DoorClosing) = (Frames( "DoorOpeningTime" ), Frames( "DoorWaitOpenTime" ), Frames( "DoorCloseTime" ));
				CompleteFrames = Frames( "ConstructionCompleteDuration" );
				Quantities.Clear();
				foreach ( var field in module.Fields.Where( x => x.Name.Equals( "QuantityModifier", StringComparison.OrdinalIgnoreCase ) && x.Values.Length > 1 ) )
					Quantities[field.Text] = (int)IniFile.ParseNumber( field.Values[1] );
				break;
			case "DefaultProductionExitUpdate" or "QueueProductionExitUpdate" or "SupplyCenterProductionExitUpdate":
				CreatePoint = Point( Find( "UnitCreatePoint" ) );
				RallyPoint = Point( Find( "NaturalRallyPoint" ) );
				ExitDelay = Frames( "ExitDelay" );
				break;
			case "SpawnBehavior" when Flag( "OneShot" ):
				FreeUnit = Find( "SpawnTemplateName" )?.Text;
				break;
			case "SupplyWarehouseDockUpdate":
				(IsSupplySource, StartingBoxes, DeleteWhenEmpty) = (true, (int)Number( "StartingBoxes", 1 ), Flag( "DeleteWhenEmpty" ));
				break;
			case "SupplyCenterDockUpdate":
				IsSupplyCenter = true;
				break;
			case "SupplyTruckAIUpdate":
				(IsTruck, MaxBoxes, ScanDistance) = (true, (int)Number( "MaxBoxes" ), Number( "SupplyWarehouseScanDistance", 100 ));
				(CenterDelay, SourceDelay) = (Frames( "SupplyCenterActionDelay" ), Frames( "SupplyWarehouseActionDelay" ));
				break;
			case "DozerAIUpdate":
				(BoredFrames, BoredRange) = (Frames( "BoredTime" ), Number( "BoredRange" ));
				RepairRate = Number( "RepairHealthPercentPerSecond" ) / 100 / IniFile.FramesPerSecond;
				break;
		}
	}

	/// <summary>Reads "X:-18.0 Y: 40.0 Z:0.0", with or without a space after each colon.</summary>
	internal static Vector2 Point( IniFile.Field? field )
	{
		if ( field is not { } found ) return default;
		var parts = string.Join( " ", found.Values ).Split( [' ', ':'], StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length < 4 || !parts[0].Equals( "X", StringComparison.OrdinalIgnoreCase ) || !parts[2].Equals( "Y", StringComparison.OrdinalIgnoreCase ) )
			throw new InvalidDataException( $"{found.Name} should be X:, Y: and Z:" );
		return new( IniFile.ParseNumber( parts[1] ), IniFile.ParseNumber( parts[3] ) );
	}
}

/// <summary>How badly hurt something is.</summary>
public enum Damage { None, Damaged, ReallyDamaged, Rubble }

/// <summary>The numbers in gamedata.ini that building and supplies use. The defaults are for the test field.</summary>
public sealed class GameRules
{
	public int StartingCash = 10000, BoxValue = 75;
	/// <summary>Health below which things look and drive worse, and how bad it has to be before they slow down.</summary>
	public float DamagedBelow = 0.7f, ReallyDamagedBelow = 0.35f;
	public Damage SlowedWhen = Damage.ReallyDamaged;
	public float SellShare = 0.5f, LowPowerPenalty = 1, LowPowerSlowest = 0.5f, LowPowerFastest = 0.8f;
	/// <summary>What makes every weapon better.</summary>
	public readonly WeaponBonuses Bonuses = new();
	/// <summary>Where the camera hangs: its slope in degrees, and how far it can go up and down.</summary>
	public float CameraPitch = 37.5f, CameraHeight = 232, MaxCameraHeight = 310, MinCameraHeight = 120, CameraAdjustSpeed = 0.3f, ScrollCutoff = 50, ScrollAcross = 1.6f, ScrollAlong = 2;
	/// <summary>How much further than their sight units look for someone to attack.</summary>
	public float ComputerSight = 1.333f, PlayerSight = 2.2f;
	/// <summary>A click this close to the middle of a group gathers it, as a share of the group's size.</summary>
	public float GatherArea = 0.5f;
	public float EdgeDistance = 30, SupplyBorder = 20, HeightVariation = 10, MineDistance = 40;

	/// <summary>Reads the files in order, so a later one wins.</summary>
	public static GameRules Read( params string[] texts )
	{
		var rules = new GameRules();
		foreach ( var field in texts.SelectMany( IniFile.Read ).SelectMany( x => x.Fields ) )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "defaultstartingcash": rules.StartingCash = field.Integer; break;
				case "valuepersupplybox": rules.BoxValue = field.Integer; break;
				case "sellpercentage": rules.SellShare = field.Number / 100; break;
				case "lowenergypenaltymodifier": rules.LowPowerPenalty = field.Number; break;
				case "minlowenergyproductionspeed": rules.LowPowerSlowest = field.Number; break;
				case "maxlowenergyproductionspeed": rules.LowPowerFastest = field.Number; break;
				case "mindistfromedgeofmapforbuild": rules.EdgeDistance = field.Number; break;
				case "weaponbonus": rules.Bonuses.Read( field ); break;
				case "standardminefielddistance": rules.MineDistance = field.Number; break;
				case "camerapitch": rules.CameraPitch = field.Number; break;
				case "cameraheight": rules.CameraHeight = field.Number; break;
				case "maxcameraheight": rules.MaxCameraHeight = field.Number; break;
				case "mincameraheight": rules.MinCameraHeight = field.Number; break;
				case "cameraadjustspeed": rules.CameraAdjustSpeed = field.Number; break;
				case "scrollamountcutoff": rules.ScrollCutoff = field.Number; break;
				case "horizontalscrollspeedfactor": rules.ScrollAcross = field.Number; break;
				case "verticalscrollspeedfactor": rules.ScrollAlong = field.Number; break;
				case "groupmoveclicktogatherareafactor": rules.GatherArea = field.Number; break;
				case "guardoutermodifierhuman": rules.PlayerSight = field.Number; break;
				case "guardoutermodifierai": rules.ComputerSight = field.Number; break;
				case "unitdamagedthreshold": rules.DamagedBelow = field.Number; break;
				case "unitreallydamagedthreshold": rules.ReallyDamagedBelow = field.Number; break;
				case "movementpenaltydamagestate": rules.SlowedWhen = field.Text.ToUpperInvariant() switch { "PRISTINE" => Damage.None, "DAMAGED" => Damage.Damaged, "RUBBLE" => Damage.Rubble, _ => Damage.ReallyDamaged }; break;
				case "supplybuildborder": rules.SupplyBorder = field.Number; break;
				case "allowedheightvariationforbuilding": rules.HeightVariation = field.Number; break;
			}
		}
		return rules;
	}
}
