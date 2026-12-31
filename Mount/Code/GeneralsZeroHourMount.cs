using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;

namespace GeneralsMount;

/// <summary>Reads Zero Hour's files from the player's own Steam install. Ships none of them.</summary>
public sealed class GeneralsZeroHourMount : BaseGameMount
{
	public override string Ident => "generalszh";
	public override string Title => "Generals Zero Hour";
	public override long? SteamAppId => 2732960;

	BaseFileSystem files;

	public BigArchives Archives { get; private set; }

	/// <summary>Skeleton name to the files holding animations for it.</summary>
	internal Dictionary<string, List<string>> Animations { get; } = new( StringComparer.OrdinalIgnoreCase );

	protected override void Initialize( InitializeContext context )
	{
		// Cleared first: IsOwned only asks Steam while IsInstalled is false, and Steam can report leftovers of unowned games as installed
		IsInstalled = false;
		if ( !IsOwned ) return;

		files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = files?.FileExists( "W3DZH.big" ) ?? false;
	}

	protected override Task Mount( MountContext context )
	{
		Archives = new BigArchives( files.FindFile( "/", "*.big", true ), x => files.OpenRead( x ) );

		Animations.Clear();
		foreach ( var path in Archives.Paths )
		{
			if ( path.EndsWith( ".dds" ) || path.EndsWith( ".tga" ) )
				context.Add( ResourceType.Texture, path, new ArchiveTexture( path ) );
			else if ( path.EndsWith( ".ini" ) || path.EndsWith( ".wnd" ) )
				context.Add( ResourceType.Text, path, new ArchiveData( path ) );
			else if ( path.EndsWith( ".map" ) || path.EndsWith( ".csf" ) )
				context.Add( ResourceType.Binary, path, new ArchiveData( path ) );
			else if ( path.StartsWith( "data/audio/sounds/" ) && path.EndsWith( ".wav" ) )
				context.Add( ResourceType.Sound, path, new ArchiveSound( path ) );
			else if ( path.EndsWith( ".w3d" ) )
			{
				// Animations share the extension, and load with the models that use their skeleton
				if ( W3dFile.AnimatedHierarchy( Archives.Read( path, 52 ) ) is not { } skeleton )
					context.Add( ResourceType.Model, path, new ArchiveModel( path ) );
				else if ( Animations.TryGetValue( skeleton, out var files ) )
					files.Add( path );
				else
					Animations[skeleton] = [path];
			}
		}

		// The computer player's scripts are the one thing we need that isn't in an archive
		const string scripts = "Data/Scripts/SkirmishScripts.scb";
		if ( files.FileExists( scripts ) ) context.Add( ResourceType.Binary, scripts.ToLowerInvariant(), new LooseData( scripts ) );

		IsMounted = true;
		return Task.CompletedTask;
	}

	internal byte[] ReadLoose( string path )
	{
		using var stream = files.OpenRead( path );
		using var copy = new System.IO.MemoryStream();
		stream.CopyTo( copy );
		return copy.ToArray();
	}

	/// <summary>Models name textures as .tga, but most ship as .dds. As in the original, the .dds is preferred.</summary>
	internal Texture FindTexture( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;

		name = System.IO.Path.GetFileNameWithoutExtension( name ).ToLowerInvariant();
		foreach ( var extension in new[] { "dds", "tga" } )
			if ( Archives.Contains( $"art/textures/{name}.{extension}" ) )
				return Texture.Load( $"mount://{Ident}/art/textures/{name}.{extension}.vtex" );

		return null;
	}

	protected override void Shutdown() => Archives = null;
}