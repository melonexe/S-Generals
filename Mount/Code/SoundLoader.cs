using Sandbox;
using Sandbox.Mounting;

namespace GeneralsMount;

/// <summary>A sound from the player's archives.</summary>
sealed class ArchiveSound( string path ) : ResourceLoader<GeneralsZeroHourMount>
{
	protected override object Load()
	{
		var wav = new WavFile( Host.Archives.Read( path ) );
		return SoundFile.FromPcm( Path, wav.Samples, new SoundFile.PcmOptions { Channels = wav.Channels, Rate = (uint)wav.Rate, Bits = wav.Bits } );
	}
}