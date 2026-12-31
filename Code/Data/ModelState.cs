/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from W3DModelDraw.cpp and SparseMatchFinder.h.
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

/// <summary>The model, turret bones and animations an object shows while some conditions hold, such as MOVING or DAMAGED.</summary>
// shortcut: no TransitionState, so units change between standing and kneeling at once, add it when that shows
public sealed class ModelState
{
	public readonly record struct Animation( string Name, float Distance );

	/// <summary>More than one when the file gives a state other names.</summary>
	public List<string[]> Conditions = new();
	public string Model = "", Turret = "", TurretPitch = "", Mode = "ONCE";
	/// <summary>Radians.</summary>
	public float TurretArtAngle;
	public float MinSpeed = 1, MaxSpeed = 1;

	/// <summary>Weapon slot, such as PRIMARY, to the bone its flash is on. The bone may be numbered, one for each barrel.</summary>
	public Dictionary<string, string> MuzzleFlashes = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Bones that give off an effect.</summary>
	public List<(string Bone, string Effect)> Particles = new();

	/// <summary>One is picked at random. Idle ones are picked again each time one ends.</summary>
	public List<Animation> Animations = new();
	public bool IsIdle, RandomStart, Restarts;
	/// <summary>Rises out of the ground as it is built.</summary>
	public bool Rises;

	bool ownAnimations;

	public static List<ModelState> ReadAll( IniFile.Block draw )
	{
		var states = new List<ModelState>();
		ModelState usual = null;
		foreach ( var block in draw.Children )
		{
			var conditions = block.Words.Where( x => !x.Equals( "NONE", StringComparison.OrdinalIgnoreCase ) ).Select( x => x.ToUpperInvariant() ).ToArray();
			switch ( block.Type.ToLowerInvariant() )
			{
				case "defaultconditionstate":
					states.Add( usual = new ModelState { Conditions = [[]] } );
					usual.Read( block );
					break;
				case "conditionstate":
					var state = usual?.Copy() ?? new ModelState();
					state.Conditions.Add( conditions );
					state.Read( block );
					states.Add( state );
					break;
				case "aliasconditionstate":
					states.LastOrDefault()?.Conditions.Add( conditions );
					break;
			}
		}
		return states;
	}

	/// <summary>The state that shares the most conditions, then the one with the fewest that don't apply.</summary>
	public static ModelState Best( IEnumerable<ModelState> states, IReadOnlySet<string> conditions )
	{
		ModelState best = null;
		int most = 0, fewest = int.MaxValue;
		foreach ( var state in states )
		{
			foreach ( var wanted in Enumerable.Reverse( state.Conditions ) )
			{
				var shared = wanted.Count( conditions.Contains );
				var extra = wanted.Length - shared;
				if ( shared < most || (shared == most && extra >= fewest) ) continue;
				(best, most, fewest) = (state, shared, extra);
			}
		}
		return best;
	}

	ModelState Copy() => new()
	{
		Model = Model, Turret = Turret, TurretPitch = TurretPitch, TurretArtAngle = TurretArtAngle, Mode = Mode,
		MinSpeed = MinSpeed, MaxSpeed = MaxSpeed, IsIdle = IsIdle, RandomStart = RandomStart, Restarts = Restarts, Rises = Rises,
		Animations = new( Animations ), MuzzleFlashes = new( MuzzleFlashes, MuzzleFlashes.Comparer ), Particles = new( Particles )
	};

	void Read( IniFile.Block block )
	{
		foreach ( var field in block.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "model": Model = NameIn( field ); break;
				case "turret": Turret = NameIn( field ); break;
				case "turretpitch": TurretPitch = NameIn( field ); break;
				case "turretartangle": TurretArtAngle = field.Radians; break;
				case "weaponmuzzleflash" when field.Values.Length > 1: MuzzleFlashes[field.Text] = field.Values[1]; break;
				case "particlesysbone" when field.Values.Length > 1: Particles.Add( (field.Text, field.Values[1]) ); break;
				case "animationmode": Mode = field.Text.ToUpperInvariant(); break;
				case "animationspeedfactorrange": (MinSpeed, MaxSpeed) = (field.Number, IniFile.ParseNumber( field.Values[^1] )); break;
				case "flags":
					RandomStart = field.Values.Contains( "RANDOMSTART", StringComparer.OrdinalIgnoreCase );
					Restarts = field.Values.Contains( "RESTART_ANIM_WHEN_COMPLETE", StringComparer.OrdinalIgnoreCase );
					Rises = field.Values.Contains( "ADJUST_HEIGHT_BY_CONSTRUCTION_PERCENT", StringComparer.OrdinalIgnoreCase );
					break;
				case "animation" or "idleanimation":
					// The first animation a state lists replaces the ones from the default state
					if ( !ownAnimations ) Animations.Clear();
					ownAnimations = true;
					IsIdle = field.Name.Length > "animation".Length;
					if ( NameIn( field ) is not "" and var name )
						Animations.AddRange( Enumerable.Repeat( new Animation( name[(name.IndexOf( '.' ) + 1)..], field.Values.Length > 1 ? IniFile.ParseNumber( field.Values[1] ) : 0 ),
							field.Values.Length > 2 ? Math.Max( 1, (int)IniFile.ParseNumber( field.Values[2] ) ) : 1 ) );
					break;
			}
		}
	}

	static string NameIn( IniFile.Field field ) => field.Values.Length == 0 || field.Text.Equals( "NONE", StringComparison.OrdinalIgnoreCase ) ? "" : field.Text.ToLowerInvariant();
}