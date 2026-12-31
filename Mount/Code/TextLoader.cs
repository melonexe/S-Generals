using System.Text;
using Sandbox.Mounting;

namespace GeneralsMount;

/// <summary>A data file from the player's archives, as a string for the game code to read.</summary>
sealed class ArchiveText( string path ) : ResourceLoader<GeneralsZeroHourMount>
{
	protected override object Load() => Encoding.Latin1.GetString( Host.Archives.Read( path ) );
}