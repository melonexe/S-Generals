/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from SlowDeathBehavior.cpp, InstantDeathBehavior.cpp, FXListDie.cpp and DieModule.cpp.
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

/// <summary>Which ways to die something is for, written as "ALL -BURNED" or "NONE +BURNED". All of them unless told otherwise.</summary>
public sealed class DeathTypes
{
	readonly bool all = true;
	readonly HashSet<string> others = new();

	public DeathTypes() { }
	public DeathTypes( IniFile.Field field )
	{
		all = !field.Text.Equals( "NONE", StringComparison.OrdinalIgnoreCase );
		others.UnionWith( field.Values.Skip( 1 ).Select( x => x.TrimStart( '+', '-' ).ToUpperInvariant() ) );
	}

	public bool Covers( string type ) => all != others.Contains( type );
}

/// <summary>One way for an object to die, and the effects that go with it.</summary>
public sealed class Death
{
	/// <summary>How long the object stays before it is removed, in frames.</summary>
	public readonly int Delay;

	/// <summary>Slow deaths are alternatives, picked by weight. The others all happen.</summary>
	public readonly bool IsSlow;
	readonly int weight = 10;

	/// <summary>When, as a share of the delay, and the effects one is picked from.</summary>
	public readonly List<(float When, string[] Effects)> Phases = new();

	readonly DeathTypes types = new();

	Death( IniFile.Block block )
	{
		IsSlow = block.Name.EndsWith( "SlowDeathBehavior", StringComparison.OrdinalIgnoreCase );
		foreach ( var field in block.Fields )
		{
			switch ( field.Name.ToLowerInvariant() )
			{
				case "deathtypes": types = new( field ); break;
				case "probabilitymodifier": weight = field.Integer; break;
				case "destructiondelay": Delay = field.Frames; break;
				case "deathfx": Phases.Add( (0, field.Values) ); break;
				case "fx" when IsSlow:
					Phases.Add( (field.Text.ToUpperInvariant() switch { "INITIAL" => 0, "MIDPOINT" => 0.5f, _ => 1 }, field.Values[1..]) );
					break;
				case "fx": Phases.Add( (0, field.Values) ); break;
			}
		}
	}

	/// <summary>Null when the behaviour isn't about dying.</summary>
	public static Death Read( IniFile.Block behavior )
		=> new[] { "SlowDeathBehavior", "InstantDeathBehavior", "FXListDie" }.Any( x => behavior.Name.EndsWith( x, StringComparison.OrdinalIgnoreCase ) ) ? new Death( behavior ) : null;

	/// <summary>What happens when an object dies this way: at most one slow death, and all the others.</summary>
	public static List<Death> Pick( List<Death> deaths, string type, Random random )
	{
		var fitting = deaths.Where( x => x.types.Covers( type ) ).ToList();
		var slow = fitting.Where( x => x.IsSlow ).ToList();
		var roll = random.Next( Math.Max( slow.Sum( x => x.weight ), 1 ) );
		var chosen = slow.FirstOrDefault( x => (roll -= x.weight) < 0 );
		return fitting.Where( x => !x.IsSlow || x == chosen ).ToList();
	}
}