using Sandbox;
using Sandbox.Mounting;

namespace GeneralsMount;

/// <summary>A .dds or .tga from the player's archives.</summary>
sealed class ArchiveTexture( string path ) : ResourceLoader<GeneralsZeroHourMount>
{
	protected override object Load()
	{
		var bytes = Host.Archives.Read( path );
		if ( path.EndsWith( ".dds" ) ) return Sandbox.Mounting.TextureLoader.FromDds( bytes );

		using var bitmap = Bitmap.CreateFromTgaBytes( bytes );
		return bitmap?.ToTexture( true );
	}
}