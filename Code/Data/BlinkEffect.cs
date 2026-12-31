/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ParticleSys.cpp.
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

/// <summary>A light or puff the original draws at a point of a model again and again.</summary>
// shortcut: only ones that stay in place, one at a time, such as the lights of mines, add movement, wind and more at once with the other visual effects
public sealed class BlinkEffect
{
	public string Texture = "";
	/// <summary>Frames.</summary>
	public float Life, Every, MostDelay;
	float size, growth, leastDamping, mostDamping;
	readonly SortedDictionary<int, (int Frame, float R, float G, float B)> colors = new();

	public static Dictionary<string, BlinkEffect> ReadAll( string text, params string[] names )
		=> IniFile.Read( text ).Where( x => names.Contains( x.Name, StringComparer.OrdinalIgnoreCase ) ).ToDictionary( x => x.Name, x => new BlinkEffect( x ), StringComparer.OrdinalIgnoreCase );

	BlinkEffect( IniFile.Block block )
	{
		foreach ( var field in block.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "particlename": Texture = field.Text.ToLowerInvariant().Split( '.' )[0]; break;
				case "lifetime": Life = field.Number; break;
				// It waits this many frames in between
				case "burstdelay": Every = field.Number + 1; break;
				case "initialdelay": MostDelay = IniFile.ParseNumber( field.Values[^1] ); break;
				case "size": size = field.Number; break;
				case "sizerate": growth = field.Number; break;
				case "sizeratedamping": (leastDamping, mostDamping) = (field.Number, IniFile.ParseNumber( field.Values[^1] )); break;
				case var name when name.StartsWith( "color" ) && int.TryParse( name.AsSpan( 5 ), out var index ) && field.Values.Length > 3:
					var frame = (int)IniFile.ParseNumber( field.Values[3] );
					// Unused ones at the end have frame 0
					if ( index == 1 || frame > 0 ) colors[index] = (frame, Part( field, 0 ), Part( field, 1 ), Part( field, 2 ));
					break;
			}
		}
	}

	static float Part( IniFile.Field field, int index ) => IniFile.ParseNumber( field.Values[index][2..] ) / 255;

	/// <summary>How wide it is some frames after it appears. Luck, from 0 to 1, is how fast its growth slows down.</summary>
	public float SizeAt( float age, float luck )
	{
		var damping = leastDamping + (mostDamping - leastDamping) * luck;
		return size + growth * (damping >= 1 ? age : (1 - MathF.Pow( damping, age )) / (1 - damping));
	}

	public (float R, float G, float B) ColorAt( float age )
	{
		(int Frame, float R, float G, float B)? last = null;
		foreach ( var next in colors.Values )
		{
			if ( age < next.Frame && last is { } from )
			{
				var share = (age - from.Frame) / (next.Frame - from.Frame);
				return (from.R + (next.R - from.R) * share, from.G + (next.G - from.G) * share, from.B + (next.B - from.B) * share);
			}
			last = next;
		}
		return last is { } end ? (end.R, end.G, end.B) : (1, 1, 1);
	}
}
