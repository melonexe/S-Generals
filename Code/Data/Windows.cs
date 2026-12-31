/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from GameWindowManagerScript.cpp and ControlBarScheme.cpp.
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

public readonly record struct Rgba( int R, int G, int B, int A )
{
	/// <summary>Written as R:255 G:0 B:0, sometimes with A:255.</summary>
	public static Rgba Read( IniFile.Field field )
	{
		var numbers = WindowLayout.Numbers( string.Join( " ", field.Values ) );
		if ( numbers.Length < 3 ) throw new InvalidDataException( $"{field.Name} should have a red, green and blue" );
		return new( numbers[0], numbers[1], numbers[2], numbers.Length > 3 ? numbers[3] : 255 );
	}
}

/// <summary>Edges as the original writes them, for a screen of 800 by 600.</summary>
public readonly record struct Edges( int Left, int Top, int Right, int Bottom );

/// <summary>One window of a layout file: a panel, button or line of text.</summary>
public sealed class LayoutWindow
{
	/// <summary>Without the file it is in.</summary>
	public string Name = "";
	public Edges Area;
	public HashSet<string> Status = new();
	public string Font = "", Text = "";
	public int FontSize;
	public bool IsBold, IsCentered;
	public Rgba TextColor, Fill;
}

/// <summary>Reads the original's window layouts.</summary>
// shortcut: only what the command bar and its descriptions use, add the rest with the menus
public static class WindowLayout
{
	/// <summary>All windows in a file, those inside others too.</summary>
	public static List<LayoutWindow> Read( string text )
	{
		var all = new List<LayoutWindow>();
		var open = new Stack<LayoutWindow>();
		var setting = "";
		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( setting == "" && line == "WINDOW" )
			{
				open.Push( new() );
				all.Add( open.Peek() );
			}
			else if ( setting == "" && line == "END" )
			{
				if ( !open.TryPop( out _ ) ) throw new InvalidDataException( "A window layout has an END too many" );
			}
			else if ( setting != "" || line.Contains( '=' ) )
			{
				// A setting can go on for several lines, up to a semicolon
				setting += " " + line;
				if ( !line.EndsWith( ';' ) ) continue;
				if ( open.Count > 0 )
				{
					var parts = setting.TrimEnd( ';' ).Split( '=', 2 );
					Set( open.Peek(), parts[0].Trim(), parts[1].Trim() );
				}
				setting = "";
			}
		}
		if ( open.Count > 0 || setting != "" ) throw new InvalidDataException( "A window layout is cut short" );
		return all;
	}

	static void Set( LayoutWindow window, string name, string value )
	{
		switch ( name )
		{
			case "SCREENRECT":
				var edges = Numbers( value );
				if ( edges.Length < 4 ) throw new InvalidDataException( "A window should have four edges" );
				window.Area = new( edges[0], edges[1], edges[2], edges[3] );
				break;
			case "NAME": window.Name = value.Trim( '"' ).Split( ':' )[^1]; break;
			case "STATUS": window.Status = value.Split( '+' ).ToHashSet(); break;
			case "TEXT": window.Text = value.Trim( '"' ); break;
			case "FONT":
				window.Font = value.Split( '"' ).ElementAtOrDefault( 1 ) ?? "";
				var font = Numbers( value.Split( '"' )[^1] );
				if ( font.Length < 2 ) throw new InvalidDataException( "A font should have a size" );
				(window.FontSize, window.IsBold) = (font[0], font[1] != 0);
				break;
			case "TEXTCOLOR": window.TextColor = First( value, "ENABLED:" ); break;
			case "ENABLEDDRAWDATA": window.Fill = First( value, "COLOR:" ); break;
			case "STATICTEXTDATA": window.IsCentered = Numbers( value ).FirstOrDefault() != 0; break;
		}
	}

	static Rgba First( string value, string label )
	{
		var start = value.IndexOf( label, StringComparison.Ordinal );
		var numbers = start < 0 ? [] : Numbers( value[(start + label.Length)..].Split( ',' )[0] );
		return numbers.Length == 4 ? new( numbers[0], numbers[1], numbers[2], numbers[3] ) : throw new InvalidDataException( $"{label} should have four numbers" );
	}

	internal static int[] Numbers( string text )
		=> text.Split( [' ', '\t', ',', ':'], StringSplitOptions.RemoveEmptyEntries ).Where( x => int.TryParse( x, out _ ) ).Select( int.Parse ).ToArray();
}

/// <summary>How one side's command bar looks: its frame, pictures, colors and where the small buttons are.</summary>
public sealed class BarScheme
{
	public readonly record struct Part( int X, int Y, int Width, int Height, string Image, int Layer );

	readonly Dictionary<string, IniFile.Field> fields = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The frame's pictures, from the bottom one to the top one.</summary>
	public readonly Part[] Parts;

	BarScheme( IniFile.Block block )
	{
		foreach ( var field in block.Fields ) fields[field.Name] = field;
		Parts = block.Children.Where( x => x.Type.Equals( "ImagePart", StringComparison.OrdinalIgnoreCase ) ).Select( ReadPart ).OrderByDescending( x => x.Layer ).ToArray();
	}

	/// <summary>By side, where the first one for a side counts.</summary>
	public static Dictionary<string, BarScheme> ReadAll( string text )
	{
		var all = new Dictionary<string, BarScheme>( StringComparer.OrdinalIgnoreCase );
		foreach ( var block in IniFile.Read( text ).Where( x => x.Type.Equals( "ControlBarScheme", StringComparison.OrdinalIgnoreCase ) ) )
			if ( block.Fields.FirstOrDefault( x => x.Name.Equals( "Side", StringComparison.OrdinalIgnoreCase ) ) is { Values: not null } side ) all.TryAdd( side.Text, new( block ) );
		return all;
	}

	static Part ReadPart( IniFile.Block block )
	{
		string[] Find( string name ) => block.Fields.FirstOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Values ?? throw new InvalidDataException( $"A bar picture has no {name}" );
		int[] position = WindowLayout.Numbers( string.Join( " ", Find( "Position" ) ) ), size = WindowLayout.Numbers( string.Join( " ", Find( "Size" ) ) );
		return new( position[0], position[1], size[0], size[1], Find( "ImageName" )[0], int.Parse( Find( "Layer" )[0] ) );
	}

	public string Image( string name ) => fields.TryGetValue( name, out var field ) ? field.Values.FirstOrDefault() : null;
	public Rgba Color( string name ) => fields.TryGetValue( name, out var field ) ? Rgba.Read( field ) : default;

	/// <summary>Where the side wants a window, or null to leave it where the layout has it.</summary>
	public Edges? Area( string name )
	{
		if ( !fields.TryGetValue( name + "UL", out var first ) || !fields.TryGetValue( name + "LR", out var last ) ) return null;
		int[] from = WindowLayout.Numbers( string.Join( " ", first.Values ) ), to = WindowLayout.Numbers( string.Join( " ", last.Values ) );
		return new( from[0], from[1], to[0], to[1] );
	}
}
