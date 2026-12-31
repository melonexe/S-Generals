/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Win32BIGFileSystem.cpp and ArchiveFileSystem.cpp.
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

namespace GeneralsMount;

/// <summary>Every file inside the .big archives of an install, by lowercase path with forward slashes.</summary>
public sealed class BigArchives
{
	readonly record struct Entry( string Archive, long Offset, int Size );

	readonly Dictionary<string, Entry> files = new( StringComparer.OrdinalIgnoreCase );

	public IEnumerable<string> Paths => files.Keys;

	readonly Func<string, Stream> open;

	/// <summary>As in the original, the first archive in name order to hold a file wins.</summary>
	/// <param name="archives">Paths of the .big files, relative to the install.</param>
	/// <param name="open">Opens one of those paths for reading.</param>
	public BigArchives( IEnumerable<string> archives, Func<string, Stream> open )
	{
		this.open = open;

		foreach ( var archive in archives.Select( x => x.Replace( '\\', '/' ).TrimStart( '/' ) )
			// EA's re-release ships a stray second INIZH.big here that would hide the patched one
			.Where( x => !x.Equals( "Data/INI/INIZH.big", StringComparison.OrdinalIgnoreCase ) )
			.Order( StringComparer.Ordinal ) )
			Index( archive );
	}

	void Index( string archive )
	{
		using var stream = open( archive );
		using var reader = new BinaryReader( stream, Encoding.Latin1 );

		if ( !reader.ReadBytes( 4 ).AsSpan().SequenceEqual( "BIGF"u8 ) )
			throw new InvalidDataException( $"{archive} is not a BIGF archive" );

		stream.Position = 8;
		var count = BinaryPrimitives.ReverseEndianness( reader.ReadUInt32() );
		stream.Position = 16;

		var name = new StringBuilder();
		for ( uint i = 0; i < count; i++ )
		{
			long offset = BinaryPrimitives.ReverseEndianness( reader.ReadUInt32() );
			long size = BinaryPrimitives.ReverseEndianness( reader.ReadUInt32() );

			name.Clear();
			for ( char c; (c = reader.ReadChar()) != 0; ) name.Append( c );

			if ( offset + size > stream.Length || size > int.MaxValue )
				throw new InvalidDataException( $"{archive}: {name} lies outside the archive" );

			files.TryAdd( name.ToString().Replace( '\\', '/' ).ToLowerInvariant(), new Entry( archive, offset, (int)size ) );
		}
	}

	public bool Contains( string path ) => files.ContainsKey( path );

	/// <summary>The first four bytes of a file, or 0 when it is shorter.</summary>
	public uint ReadHeader( string path ) => files[path].Size < 4 ? 0 : BinaryPrimitives.ReadUInt32LittleEndian( Read( path, 4 ) );

	public byte[] Read( string path, int limit = int.MaxValue )
	{
		if ( !files.TryGetValue( path, out var entry ) )
			throw new FileNotFoundException( $"No archive holds {path}" );

		using var stream = open( entry.Archive );
		stream.Position = entry.Offset;
		var bytes = new byte[Math.Min( entry.Size, limit )];
		stream.ReadExactly( bytes );
		return bytes;
	}
}
