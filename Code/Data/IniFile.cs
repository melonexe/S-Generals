/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from INI.cpp.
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
using System.Globalization;
using System.IO;
using System.Linq;

namespace SGenerals.Data;

/// <summary>Reads the original's data files, which are lists of blocks closed by "End".</summary>
public static class IniFile
{
	public const int FramesPerSecond = 30;

	public readonly record struct Field( string Name, string[] Values )
	{
		public string Text => Values.Length > 0 ? Values[0] : throw new InvalidDataException( $"{Name} has no value" );
		public float Number => ParseNumber( Text );
		public int Integer => (int)Number;

		/// <summary>Distance per second in the file, distance per frame here.</summary>
		public float Speed => Number / FramesPerSecond;
		public float Acceleration => Number / (FramesPerSecond * FramesPerSecond);
		public float Radians => Number * MathF.PI / 180;
		public float RadiansPerFrame => Radians / FramesPerSecond;

		/// <summary>Milliseconds in the file, frames here, rounded up.</summary>
		public int Frames => ToFrames( Number );

		public bool Flag => Text.ToLowerInvariant() switch
		{
			"yes" => true,
			"no" => false,
			_ => throw new InvalidDataException( $"{Name} should be Yes or No, not {Text}" )
		};
	}

	/// <summary>Parent is what an ObjectReskin copies, or the tag of a module.</summary>
	public sealed record Block( string Type, string[] Words, List<Field> Fields, List<Block> Children )
	{
		public string Name => Words.ElementAtOrDefault( 0 ) ?? "";
		public string Parent => Words.ElementAtOrDefault( 1 ) ?? "";
	}

	/// <summary>Words that open a block inside an Object or the computer player's data. Everything else is a field.</summary>
	static readonly HashSet<string> nested = new( StringComparer.OrdinalIgnoreCase )
	{
		"Behavior", "Body", "Draw", "ClientUpdate", "ArmorSet", "WeaponSet", "Prerequisites", "UnitSpecificSounds", "UnitSpecificFX",
		"InheritableModule", "OverrideableByLikeKind", "AddModule", "ReplaceModule",
		"DefaultConditionState", "ConditionState", "TransitionState", "Turret", "AltTurret",
		"SideInfo", "SkirmishBuildList", "Structure", "SkillSet1", "SkillSet2", "SkillSet3", "SkillSet4", "SkillSet5",
		"ImagePart", "AnimatingPart", "AttackAreaDecal", "TargetingReticleDecal", "GridDecalTemplate", "DeliveryDecal", "SideSounds"
	};

	public static IEnumerable<Block> Read( string text )
	{
		var open = new Stack<Block>();
		foreach ( var line in text.Split( '\n' ) )
		{
			var words = line.Split( ';' )[0].Split( [' ', '\t', '\r', '='], StringSplitOptions.RemoveEmptyEntries );
			if ( words.Length == 0 ) continue;

			if ( open.Count > 0 && words[0].Equals( "End", StringComparison.OrdinalIgnoreCase ) )
			{
				var block = open.Pop();
				if ( open.Count == 0 ) yield return block;
			}
			else if ( open.Count == 0 || (nested.Contains( words[0] ) && !IsTurretName( words )) || (words.Length == 1 && open.Peek().Type.Equals( "FXList", StringComparison.OrdinalIgnoreCase )) )
			{
				var block = new Block( words[0], words[1..], new(), new() );
				if ( open.Count > 0 ) open.Peek().Children.Add( block );
				open.Push( block );
			}
			else if ( words[0].Equals( "AliasConditionState", StringComparison.OrdinalIgnoreCase ) )
			{
				// Has no End, but is kept with the states because it renames the one before it
				open.Peek().Children.Add( new Block( words[0], words[1..], new(), new() ) );
			}
			else
			{
				open.Peek().Fields.Add( new Field( words[0], words.Skip( 1 ).ToArray() ) );
			}
		}

		if ( open.Count > 0 ) throw new InvalidDataException( $"{open.Peek().Type} {open.Peek().Name} has no End" );
	}

	/// <summary>"Turret" alone opens a block, "Turret = Bone" names the bone that turns.</summary>
	static bool IsTurretName( string[] words ) => words.Length > 1 && words[0].EndsWith( "Turret", StringComparison.OrdinalIgnoreCase );
	public static int ToFrames( float milliseconds ) => (int)MathF.Ceiling( milliseconds * FramesPerSecond / 1000 );

	/// <summary>Like the original, reads the number a word starts with and ignores what follows, such as "%" or "f".</summary>
	public static float ParseNumber( string word )
	{
		var length = 0;
		while ( length < word.Length && (char.IsAsciiDigit( word[length] ) || (word[length] == '.' && word.IndexOf( '.' ) == length) || (length == 0 && word[0] is '-' or '+')) ) length++;

		return float.TryParse( word.AsSpan( 0, length ), NumberStyles.Float, CultureInfo.InvariantCulture, out var number )
			? number
			: throw new InvalidDataException( $"{word} is not a number" );
	}
}
