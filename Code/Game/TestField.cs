using System;
using SGenerals.Data;

namespace SGenerals;

/// <summary>A small made-up battle, so the rules can be tried without the original game. Nothing here comes from it.</summary>
public static class TestField
{
	const string Weapons = """
		Weapon TestCannon
		  PrimaryDamage = 40
		  PrimaryDamageRadius = 5
		  AttackRange = 160
		  AcceptableAimDelta = 5
		  WeaponSpeed = 400
		  DamageType = ARMOR_PIERCING
		  DelayBetweenShots = 1800
		End
		Weapon TestRifle
		  PrimaryDamage = 6
		  AttackRange = 110
		  AcceptableAimDelta = 20
		  DamageType = SMALL_ARMS
		  DelayBetweenShots = 100
		  ClipSize = 3
		  ClipReloadTime = 700
		End
		""";

	const string Armors = """
		Armor TestPlate
		  Armor = Default 100%
		  Armor = SMALL_ARMS 25%
		End
		Armor TestVest
		  Armor = Default 100%
		  Armor = ARMOR_PIERCING 40%
		End
		""";

	const string Locomotors = """
		Locomotor TestTracks
		  Speed = 40
		  TurnRate = 120
		  Acceleration = 40
		  Braking = 60
		  CloseEnoughDist = 3
		End
		Locomotor TestBoots
		  Speed = 25
		  TurnRate = 500
		  Acceleration = 100
		  Braking = 100
		  CloseEnoughDist = 3
		End
		""";

	const string Objects = """
		Object TestTank
		  WeaponSet
		    Weapon = PRIMARY TestCannon
		  End
		  ArmorSet
		    Armor = TestPlate
		  End
		  VisionRange = 180
		  Body = ActiveBody Tag_01
		    MaxHealth = 300
		  End
		  Behavior = AIUpdate Tag_02
		    AutoAcquireEnemiesWhenIdle = Yes
		    Turret
		      TurretTurnRate = 90
		    End
		  End
		  Locomotor = SET_NORMAL TestTracks
		  Geometry = BOX
		  GeometryMajorRadius = 14
		  GeometryMinorRadius = 9
		  GeometryHeight = 10
		End
		Object TestSoldier
		  WeaponSet
		    Weapon = PRIMARY TestRifle
		  End
		  ArmorSet
		    Armor = TestVest
		  End
		  VisionRange = 150
		  Body = ActiveBody Tag_01
		    MaxHealth = 100
		  End
		  Behavior = AIUpdate Tag_02
		    AutoAcquireEnemiesWhenIdle = Yes
		  End
		  Locomotor = SET_NORMAL TestBoots
		  Geometry = CYLINDER
		  GeometryMajorRadius = 4
		  GeometryMinorRadius = 4
		  GeometryHeight = 12
		End
		Object TestBuilding
		  Body = ActiveBody Tag_01
		    MaxHealth = 800
		  End
		  Geometry = BOX
		  GeometryMajorRadius = 35
		  GeometryMinorRadius = 25
		  GeometryHeight = 30
		End
		""";

	public static GameFiles Create()
	{
		const int size = 101;
		var heights = new byte[size * size];
		for ( var i = 0; i < heights.Length; i++ )
		{
			int x = i % size, y = i / size;
			// Gentle hills, and a ridge across the middle with a gap to go through
			var hills = 20 + 6 * MathF.Sin( x * 0.13f ) + 6 * MathF.Cos( y * 0.11f );
			var ridge = Math.Abs( x - 50 ) <= 2 && Math.Abs( y - 50 ) > 8 ? 60 : 0;
			heights[i] = (byte)(hills + ridge);
		}

		return new GameFiles( Weapons, Armors, Locomotors, [Objects] ) { Map = new MapFile( size, size, heights ), IsTestField = true };
	}
}