/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ControlBar.cpp, Image.cpp and GameText.cpp.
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
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SGenerals.Data;

/// <summary>A button on the command bar.</summary>
public sealed record CommandButton( string Name, string Command, string Object, string Upgrade, string Label, string Description, string Image, string Border, string[] Options, string Power )
{
	public static Dictionary<string, CommandButton> ReadAll( string text )
	{
		var all = new Dictionary<string, CommandButton>( StringComparer.OrdinalIgnoreCase );
		foreach ( var block in IniFile.Read( text ) )
		{
			string[] FindAll( string name ) => block.Fields.LastOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Values ?? [];
			string Find( string name ) => FindAll( name ).FirstOrDefault( "" );
			all[block.Name] = new( block.Name, Find( "Command" ).ToUpperInvariant(), Find( "Object" ), Find( "Upgrade" ), Find( "TextLabel" ), Find( "DescriptLabel" ), Find( "ButtonImage" ), Find( "ButtonBorderType" ).ToUpperInvariant(), FindAll( "Options" ), Find( "SpecialPower" ) );
		}
		return all;
	}

	/// <summary>Set name to the button names in it, by slot from 1.</summary>
	public static Dictionary<string, Dictionary<int, string>> ReadSets( string text )
	{
		var all = new Dictionary<string, Dictionary<int, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var block in IniFile.Read( text ) )
		{
			var slots = new Dictionary<int, string>();
			foreach ( var field in block.Fields )
				if ( int.TryParse( field.Name, out var slot ) && field.Values.Length > 0 ) slots[slot] = field.Text;
			all[block.Name] = slots;
		}
		return all;
	}
}

/// <summary>A picture cut out of a texture, in pixels.</summary>
// shortcut: the five images stored sideways are left out, add them when a screen needs one
public sealed record InterfaceImage( string Texture, int Left, int Top, int Right, int Bottom )
{
	public static void ReadAll( string text, Dictionary<string, InterfaceImage> into )
	{
		foreach ( var block in IniFile.Read( text ) )
		{
			var values = block.Fields.ToDictionary( x => x.Name.ToLowerInvariant(), x => x.Values );
			if ( values.GetValueOrDefault( "status" )?.Contains( "ROTATED_90_CLOCKWISE" ) == true || !values.TryGetValue( "coords", out var coords ) ) continue;
			var numbers = string.Join( " ", coords ).Split( [' ', ':'], StringSplitOptions.RemoveEmptyEntries ).Where( x => char.IsAsciiDigit( x[0] ) ).Select( int.Parse ).ToArray();
			if ( numbers.Length != 4 ) throw new InvalidDataException( $"{block.Name} should have four edges" );
			into[block.Name] = new( values["texture"][0], numbers[0], numbers[1], numbers[2], numbers[3] );
		}
	}
}

/// <summary>Reads the original's text, stored with every bit flipped.</summary>
public static class GameText
{
	const int Id = 0x43534620, Label = 0x4C424C20, Text = 0x53545220, TextWithSpeech = 0x53545257, HeaderSize = 24;

	/// <summary>Fills in text written for C, where %d, %s and %.0f stand for a value and %% for a percent sign.</summary>
	public static string Format( string text, params object[] values )
	{
		var result = new StringBuilder();
		var next = 0;
		for ( var i = 0; i < text.Length; i++ )
		{
			if ( text[i] != '%' || i + 1 == text.Length )
			{
				result.Append( text[i] );
				continue;
			}
			if ( text[++i] == '%' )
			{
				result.Append( '%' );
				continue;
			}
			while ( i < text.Length - 1 && !(text[i] is 'd' or 's' or 'f') ) i++;
			if ( next < values.Length ) result.Append( values[next++] );
		}
		return result.ToString();
	}

	public static Dictionary<string, string> Read( byte[] file )
	{
		var position = 0;
		ReadOnlySpan<byte> Take( int count )
		{
			if ( count < 0 || count > file.Length - position ) throw new InvalidDataException( "The text file is cut short" );
			position += count;
			return file.AsSpan( position - count, count );
		}
		int Int() => BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) );

		if ( Int() != Id ) throw new InvalidDataException( "Not a text file" );
		position = HeaderSize;

		var all = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		while ( position + 4 <= file.Length && Int() == Label )
		{
			var count = Int();
			var label = Encoding.Latin1.GetString( Take( Int() ) );
			for ( var i = 0; i < count; i++ )
			{
				var type = Int();
				if ( type is not (Text or TextWithSpeech) ) throw new InvalidDataException( $"{label} has no text" );
				var letters = Take( checked( Int() * 2 ) );
				if ( i == 0 )
				{
					var text = new StringBuilder();
					for ( var at = 0; at < letters.Length; at += 2 ) text.Append( (char)(ushort)~BinaryPrimitives.ReadUInt16LittleEndian( letters[at..] ) );
					all[label] = text.ToString().Trim();
				}
				if ( type == TextWithSpeech ) Take( Int() );
			}
		}
		return all;
	}
}
