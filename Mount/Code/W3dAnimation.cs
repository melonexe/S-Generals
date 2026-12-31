/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from w3d_file.h, motchan.cpp, hrawanim.cpp and htree.cpp.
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
using Mat4 = System.Numerics.Matrix4x4;
using Quat = System.Numerics.Quaternion;
using Vec3 = System.Numerics.Vector3;

namespace GeneralsMount;

/// <summary>One animation: how far each bone is moved and turned from its rest pose, frame by frame.</summary>
// shortcut: ignores the channels that show and hide bones, add them when something visibly needs them
public sealed class W3dAnimation
{
	const int X = 0, Y = 1, Z = 2, Rotation = 6;

	/// <summary>Holds a value per frame, or a list of times with the value at each.</summary>
	sealed record Channel( int Bone, int Type, int Size, int FirstFrame, uint[] Times, float[] Values );

	readonly List<Channel> channels = new();

	public string Name { get; private set; }
	public string HierarchyName { get; private set; }
	public int FrameCount { get; private set; }
	public int FrameRate { get; private set; }

	internal W3dAnimation( ReadOnlyMemory<byte> data, bool timeCoded )
	{
		foreach ( var (type, chunk) in W3dFile.Chunks( data ) )
		{
			var span = chunk.Span;
			switch ( type )
			{
				case 0x201 or 0x281:
					Name = W3dFile.Text( span.Slice( 4, 16 ) );
					HierarchyName = W3dFile.Text( span.Slice( 20, 16 ) );
					FrameCount = (int)W3dFile.UInt( span[36..] );
					FrameRate = timeCoded ? Short( span[40..] ) : (int)W3dFile.UInt( span[40..] );
					// The other packed kind is not used by any of the game's files
					if ( timeCoded && Short( span[42..] ) != 0 ) throw new InvalidDataException( $"{Name} is packed in a way that isn't supported" );
					break;
				case 0x202: channels.Add( ReadPlain( chunk ) ); break;
				case 0x282: channels.Add( ReadTimeCoded( chunk ) ); break;
			}
		}
	}

	static ushort Short( ReadOnlySpan<byte> data ) => BinaryPrimitives.ReadUInt16LittleEndian( data );

	static Channel ReadPlain( ReadOnlyMemory<byte> chunk )
	{
		var span = chunk.Span;
		int first = Short( span ), size = Short( span[4..] );
		var count = (Short( span[2..] ) - first + 1) * size;
		return new( Short( span[8..] ), Short( span[6..] ), size, first, null, W3dFile.Array( chunk.Slice( 12, count * 4 ), 4, W3dFile.Float ) );
	}

	static Channel ReadTimeCoded( ReadOnlyMemory<byte> chunk )
	{
		var span = chunk.Span;
		int count = (int)W3dFile.UInt( span ), size = span[6];
		var times = new uint[count];
		var values = new float[count * size];
		for ( int i = 0; i < count; i++ )
		{
			var record = span[(8 + i * (size + 1) * 4)..];
			times[i] = W3dFile.UInt( record );
			for ( int j = 0; j < size; j++ ) values[i * size + j] = W3dFile.Float( record[(4 + j * 4)..] );
		}
		return new( Short( span[4..] ), span[7], size, 0, times, values );
	}

	/// <summary>Every bone's transform relative to its parent.</summary>
	public Mat4[] Pose( int frame, IReadOnlyList<W3dFile.Pivot> bones )
	{
		var moves = new Vec3[bones.Count];
		var turns = Enumerable.Repeat( Quat.Identity, bones.Count ).ToArray();
		foreach ( var channel in channels )
		{
			// The first bone is the model itself, which the original never animates
			if ( channel.Bone <= 0 || channel.Bone >= bones.Count ) continue;

			if ( channel.Type == Rotation ) turns[channel.Bone] = RotationAt( channel, frame );
			else if ( channel.Type is X or Y or Z ) moves[channel.Bone][channel.Type] = NumberAt( channel, frame );
		}

		var pose = new Mat4[bones.Count];
		for ( int i = 0; i < pose.Length; i++ )
			pose[i] = Mat4.CreateFromQuaternion( turns[i] ) * Mat4.CreateTranslation( moves[i] ) * bones[i].Local;
		return pose;
	}

	static float NumberAt( Channel channel, int frame )
	{
		if ( Find( channel, frame ) is not var (from, to, blend) ) return 0;
		return channel.Values[from] + (channel.Values[to] - channel.Values[from]) * blend;
	}

	static Quat RotationAt( Channel channel, int frame )
	{
		if ( Find( channel, frame ) is not var (from, to, blend) ) return Quat.Identity;
		var v = channel.Values;
		var a = new Quat( v[from], v[from + 1], v[from + 2], v[from + 3] );
		var b = new Quat( v[to], v[to + 1], v[to + 2], v[to + 3] );
		return Quat.Normalize( Quat.Slerp( a, b, blend ) );
	}

	/// <summary>Where the values around a frame start. Null outside a channel's frames, where it does nothing.</summary>
	static (int From, int To, float Blend)? Find( Channel channel, int frame )
	{
		if ( channel.Times is not { } times )
		{
			var at = (frame - channel.FirstFrame) * channel.Size;
			return at < 0 || at >= channel.Values.Length ? null : (at, at, 0);
		}
		if ( times.Length == 0 ) return null;

		const uint jump = 0x80000000; // marks a value that is jumped to, not blended to
		var next = System.Array.FindIndex( times, x => (x & ~jump) > frame );
		if ( next < 0 ) next = times.Length;
		var last = Math.Max( next - 1, 0 );
		if ( next == times.Length || next == 0 || (times[next] & jump) != 0 ) return (last * channel.Size, last * channel.Size, 0);

		var start = times[last] & ~jump;
		return (last * channel.Size, next * channel.Size, (frame - start) / (float)(times[next] - start));
	}
}