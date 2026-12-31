using System;
using System.Buffers.Binary;
using System.IO;

namespace GeneralsMount;

/// <summary>Samples from a .wav file. A third of the game's use IMA ADPCM, which s&box can't read.</summary>
public sealed class WavFile
{
	static readonly int[] steps =
	[
		7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230,
		253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327,
		3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
	];
	static readonly int[] stepChanges = [-1, -1, -1, -1, 2, 4, 6, 8];

	public readonly int Channels, Rate, Bits;

	/// <summary>Plain samples, with the channels taking turns.</summary>
	public readonly byte[] Samples;

	public WavFile( byte[] file )
	{
		var bytes = file.AsSpan();
		if ( bytes.Length < 12 || !bytes[..4].SequenceEqual( "RIFF"u8 ) || !bytes[8..12].SequenceEqual( "WAVE"u8 ) ) throw new InvalidDataException( "Not a WAV file" );

		ReadOnlySpan<byte> format = default, data = default;
		var frames = int.MaxValue;
		for ( var at = 12; at + 8 <= bytes.Length; )
		{
			var name = bytes.Slice( at, 4 );
			var size = (int)Math.Min( BinaryPrimitives.ReadUInt32LittleEndian( bytes[(at + 4)..] ), bytes.Length - at - 8 );
			var chunk = bytes.Slice( at + 8, size );
			if ( name.SequenceEqual( "fmt "u8 ) ) format = chunk;
			else if ( name.SequenceEqual( "data"u8 ) ) data = chunk;
			else if ( name.SequenceEqual( "fact"u8 ) && size >= 4 ) frames = BinaryPrimitives.ReadInt32LittleEndian( chunk );
			at += 8 + size + (size & 1);
		}
		if ( format.Length < 16 ) throw new InvalidDataException( "The WAV file has no format" );

		var kind = BinaryPrimitives.ReadUInt16LittleEndian( format );
		Channels = BinaryPrimitives.ReadUInt16LittleEndian( format[2..] );
		Rate = BinaryPrimitives.ReadInt32LittleEndian( format[4..] );
		var block = BinaryPrimitives.ReadUInt16LittleEndian( format[12..] );
		Bits = BinaryPrimitives.ReadUInt16LittleEndian( format[14..] );
		if ( Channels is < 1 or > 2 || Rate <= 0 || block == 0 ) throw new InvalidDataException( "The WAV file's format makes no sense" );

		if ( kind == 1 && Bits is 8 or 16 )
		{
			Samples = data[..(data.Length - data.Length % block)].ToArray();
		}
		else if ( kind == 17 && Bits == 4 && block > 4 * Channels )
		{
			Samples = Unpack( data, block, Channels, frames );
			Bits = 16;
		}
		else
		{
			throw new InvalidDataException( $"WAV format {kind} with {Bits} bits isn't supported" );
		}
	}

	/// <summary>Each block starts with one whole sample a channel, then has 4 bits for each one after it.</summary>
	static byte[] Unpack( ReadOnlySpan<byte> data, int blockSize, int channels, int frames )
	{
		static int FramesIn( int bytes, int channels ) => bytes < 4 * channels ? 0 : 1 + (bytes - 4 * channels) / (4 * channels) * 8;

		var stored = data.Length / blockSize * FramesIn( blockSize, channels ) + FramesIn( data.Length % blockSize, channels );
		var output = new byte[stored * channels * 2];

		var start = 0;
		for ( var at = 0; at < data.Length; at += blockSize )
		{
			var block = data.Slice( at, Math.Min( blockSize, data.Length - at ) );
			var count = FramesIn( block.Length, channels );
			for ( var channel = 0; channel < channels && count > 0; channel++ )
			{
				int sample = BinaryPrimitives.ReadInt16LittleEndian( block[(channel * 4)..] );
				var index = Math.Clamp( (int)block[channel * 4 + 2], 0, steps.Length - 1 );
				Write( output, (start * channels + channel) * 2, sample );

				for ( var i = 0; i < count - 1; i++ )
				{
					// Channels take turns every 4 bytes, which is 8 samples
					var from = block[4 * channels + (i / 8 * channels + channel) * 4 + i % 8 / 2];
					var code = i % 2 == 0 ? from & 15 : from >> 4;

					var step = steps[index];
					var change = step >> 3;
					if ( (code & 1) != 0 ) change += step >> 2;
					if ( (code & 2) != 0 ) change += step >> 1;
					if ( (code & 4) != 0 ) change += step;
					sample = Math.Clamp( (code & 8) != 0 ? sample - change : sample + change, short.MinValue, short.MaxValue );
					index = Math.Clamp( index + stepChanges[code & 7], 0, steps.Length - 1 );
					Write( output, ((start + 1 + i) * channels + channel) * 2, sample );
				}
			}
			start += count;
		}

		// The last block is padded, and the file says how much of it counts
		return frames > 0 && frames < stored ? output[..(frames * channels * 2)] : output;
	}

	static void Write( byte[] output, int at, int sample ) => BinaryPrimitives.WriteInt16LittleEndian( output.AsSpan( at ), (short)sample );
}