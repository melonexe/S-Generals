/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from INIAudioEventInfo.cpp and AudioEventRTS.cpp.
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

/// <summary>A named sound: the files it picks from, how loud it is and who hears it.</summary>
// shortcut: no Attack and Decay parts, looping or day and night versions, add them with the first thing that needs them
public sealed record AudioEvent
{
	static readonly string[] priorities = ["LOWEST", "LOW", "NORMAL", "HIGH", "CRITICAL"];

	public string Name { get; private set; }
	public string[] Sounds { get; private set; } = [];

	/// <summary>UI, WORLD, GLOBAL, VOICE, and who hears it: PLAYER, ALLIES, ENEMIES or EVERYONE.</summary>
	public string[] Type { get; private set; } = [];
	public string[] Control { get; private set; } = [];

	/// <summary>1 is full volume. Each play is up to VolumeShift quieter.</summary>
	public float Volume { get; private set; } = 1;
	public float VolumeShift { get; private set; }
	public float MinPitch { get; private set; } = 1;
	public float MaxPitch { get; private set; } = 1;

	/// <summary>Seconds.</summary>
	public float MinDelay { get; private set; }
	public float MaxDelay { get; private set; }

	/// <summary>Full volume up to MinRange, silent from MaxRange.</summary>
	public float MinRange { get; private set; }
	public float MaxRange { get; private set; }

	/// <summary>How many can play at once, 0 for any number.</summary>
	public int Limit { get; private set; }
	public int Priority { get; private set; } = 2;

	public bool Is( string type ) => Type.Contains( type );
	public bool Interrupts => Control.Contains( "INTERRUPT" );

	/// <summary>Whether a player hears it when it belongs to them, or when it belongs to an enemy.</summary>
	public bool HeardBy( bool owner ) => Is( "EVERYONE" ) || (Is( "PLAYER" ) ? owner : Is( "ALLIES" ) ? false : !Is( "ENEMIES" ) || !owner);

	/// <summary>Which file to play next. Random ones avoid playing the same file twice in a row.</summary>
	public int Next( int last, Random random )
	{
		if ( !Control.Contains( "RANDOM" ) ) return (last + 1) % Sounds.Length;
		var pick = random.Next( Sounds.Length );
		return pick == last && Sounds.Length > 2 ? (pick + 1) % Sounds.Length : pick;
	}

	/// <summary>Reads sound and speech files in order. Every event starts as a copy of its kind's default.</summary>
	public static Dictionary<string, AudioEvent> ReadAll( IEnumerable<string> texts )
	{
		var all = new Dictionary<string, AudioEvent>( StringComparer.OrdinalIgnoreCase );
		foreach ( var block in texts.SelectMany( IniFile.Read ).Where( x => x.Type is "AudioEvent" or "DialogEvent" ) )
		{
			var audio = (all.GetValueOrDefault( block.Type == "DialogEvent" ? "DefaultDialog" : "DefaultSoundEffect" ) ?? new AudioEvent()) with { Name = block.Name };
			foreach ( var field in block.Fields ) audio.Read( field );
			all[block.Name] = audio;
		}
		return all;
	}

	void Read( IniFile.Field field )
	{
		switch ( field.Name.ToLowerInvariant() )
		{
			case "sounds": Sounds = field.Values.Select( x => x.ToLowerInvariant() ).ToArray(); break;
			case "filename": Sounds = [System.IO.Path.GetFileNameWithoutExtension( field.Text ).ToLowerInvariant()]; break;
			case "type": Type = field.Values.Select( x => x.ToUpperInvariant() ).ToArray(); break;
			case "control": Control = field.Values.Select( x => x.ToUpperInvariant() ).ToArray(); break;
			case "volume": Volume = field.Number / 100; break;
			case "volumeshift": VolumeShift = field.Number / 100; break;
			case "pitchshift":
				MinPitch = 1 + field.Number / 100;
				MaxPitch = 1 + IniFile.ParseNumber( field.Values[1] ) / 100;
				break;
			case "delay":
				MinDelay = field.Number / 1000;
				MaxDelay = IniFile.ParseNumber( field.Values[1] ) / 1000;
				break;
			case "minrange": MinRange = field.Number; break;
			case "maxrange": MaxRange = field.Number; break;
			case "limit": Limit = field.Integer; break;
			case "priority": Priority = Array.IndexOf( priorities, field.Text.ToUpperInvariant() ); break;
		}
	}

	/// <summary>Effect name to the sounds in it, from the effect list file.</summary>
	// shortcut: only an effect's sounds, add its particles, light and shaking with the visual effects
	public static Dictionary<string, string[]> ReadEffects( string text ) => IniFile.Read( text )
		.GroupBy( x => x.Name, StringComparer.OrdinalIgnoreCase )
		.ToDictionary( x => x.Key, x => x.Last().Children.Where( child => child.Type.Equals( "Sound", StringComparison.OrdinalIgnoreCase ) )
			.SelectMany( child => child.Fields ).Where( field => field.Name.Equals( "Name", StringComparison.OrdinalIgnoreCase ) )
			.Select( field => field.Text ).ToArray(), StringComparer.OrdinalIgnoreCase );
}