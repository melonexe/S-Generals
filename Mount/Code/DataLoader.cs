using System.Text;
using Sandbox.Mounting;

namespace GeneralsMount;

/// <summary>A data file from the player's archives for the game code to read: maps as bytes, the rest as a string.</summary>
sealed class ArchiveData( string path ) : ResourceLoader<GeneralsZeroHourMount>
{
	protected override object Load()
	{
		var bytes = Host.Archives.Read( path );
		return Type == ResourceType.Binary ? bytes : Encoding.Latin1.GetString( bytes );
	}
}

/// <summary>A file that lies beside the archives, as bytes.</summary>
sealed class LooseData( string path ) : ResourceLoader<GeneralsZeroHourMount>
{
	protected override object Load() => Host.ReadLoose( path );
}