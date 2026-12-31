/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from DataChunk.cpp.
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
using System.Text;

namespace SGenerals.Data;

/// <summary>Reads files made of named sections inside each other, which maps and scripts are.</summary>
public sealed class ChunkReader
{
	readonly byte[] data;
	readonly Dictionary<uint, string> names = new();
	int position;

	public ChunkReader( byte[] data )
	{
		this.data = data;
		if ( data.Length < 8 || Encoding.Latin1.GetString( data, 0, 4 ) != "CkMp" ) throw new InvalidDataException( "Not a map or a script file" );

		position = 4;
		var count = Int();
		for ( var i = 0; i < count; i++ )
		{
			var name = Text( Take( 1 )[0] );
			names[(uint)Int()] = name;
		}
	}

	/// <summary>The sections from here on. Whatever a caller leaves unread of one is skipped.</summary>
	public IEnumerable<(string Name, int Version, int End)> Chunks( int? end = null )
	{
		var last = end ?? data.Length;
		while ( position + 10 <= last )
		{
			var name = names.GetValueOrDefault( (uint)Int(), "" );
			int version = Short(), size = Int(), next = position + size;
			if ( size < 0 || next > last ) throw new InvalidDataException( $"Section {name} is cut short" );
			yield return (name, version, next);
			position = next;
		}
	}

	public bool IsBefore( int end ) => position < end;

	public Dictionary<string, object> Properties()
	{
		var properties = new Dictionary<string, object>();
		var count = Short();
		for ( var i = 0; i < count; i++ )
		{
			var key = Int();
			properties[NameOf( key )] = (key & 0xff) switch
			{
				0 => Flag(),
				1 => Int(),
				2 => Real(),
				3 => Text(),
				4 => Encoding.Unicode.GetString( Take( 2 * Short() ) ),
				_ => throw new InvalidDataException( "Unknown property type" )
			};
		}
		return properties;
	}

	/// <summary>A name from the table at the start of the file.</summary>
	public string Key() => NameOf( Int() );
	string NameOf( int key ) => names.GetValueOrDefault( (uint)key >> 8, "" );

	public ReadOnlySpan<byte> Take( int count )
	{
		if ( count < 0 || count > data.Length - position ) throw new InvalidDataException( "The file ends too soon" );
		position += count;
		return data.AsSpan( position - count, count );
	}

	public bool Flag() => Take( 1 )[0] != 0;
	public int Short() => BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
	public int Int() => BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) );
	public float Real() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
	public string Text() => Text( Short() );
	string Text( int length ) => Encoding.Latin1.GetString( Take( length ) );
}
