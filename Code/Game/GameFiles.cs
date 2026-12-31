using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using SGenerals.Data;

namespace SGenerals;

/// <summary>The data the battle runs on, from the player's own copy of the game or from the test field.</summary>
public sealed class GameFiles
{
	const string Mount = "generalszh";

	public Dictionary<string, WeaponTemplate> Weapons;
	public Dictionary<string, ArmorTemplate> Armors;
	public Dictionary<string, LocomotorTemplate> Locomotors;
	public Dictionary<string, ObjectTemplate> Objects;
	public MapFile Map;
	public Dictionary<string, AudioEvent> Sounds = new();
	/// <summary>Effect name to the names of its sounds.</summary>
	public Dictionary<string, string[]> Effects = new();
	readonly Dictionary<string, string> soundPaths = new();

	/// <summary>Terrain name to its texture file. Empty on the test field.</summary>
	public Dictionary<string, string> TerrainTextures = new();
	public bool IsTestField;

	public GameFiles( string weapons, string armors, string locomotors, IEnumerable<string> objects )
	{
		Weapons = Read( weapons, x => new WeaponTemplate( x ) );
		Armors = Read( armors, x => new ArmorTemplate( x ) );
		Locomotors = Read( locomotors, x => new LocomotorTemplate( x ) );
		Objects = ObjectTemplate.ReadAll( objects );
	}

	static Dictionary<string, T> Read<T>( string text, Func<IniFile.Block, T> make )
	{
		var all = new Dictionary<string, T>( StringComparer.OrdinalIgnoreCase );
		foreach ( var block in IniFile.Read( text ) ) all[block.Name] = make( block );
		return all;
	}

	/// <summary>Null when Steam doesn't have the player's own copy installed.</summary>
	public static async Task<GameFiles> FromMount( string map )
	{
		if ( Directory.Get( Mount ) is not { IsInstalled: true } ) return null;
		var mount = await Directory.Mount( Mount );
		if ( mount is not { IsMounted: true } ) return null;

		async Task<T> Load<T>( string path ) where T : class
			=> mount.GetByPath( $"mount://{Mount}/{path}" ) is { } loader ? await loader.GetOrCreate() as T : null;

		async Task<string> Text( string path )
			=> await Load<string>( path ) ?? throw new System.IO.FileNotFoundException( $"The game has no {path}" );

		var objects = new List<string> { await Text( "data/ini/default/object.ini" ) };
		foreach ( var file in mount.GetAll( ResourceType.Text ).Where( x => x.RelativePath.StartsWith( "data/ini/object/" ) ).OrderBy( x => x.RelativePath, StringComparer.Ordinal ) )
			objects.Add( await file.GetOrCreate() as string );

		var files = new GameFiles( await Text( "data/ini/weapon.ini" ), await Text( "data/ini/armor.ini" ), await Text( "data/ini/locomotor.ini" ), objects );
		foreach ( var path in new[] { "data/ini/default/terrain.ini", "data/ini/terrain.ini" } )
			foreach ( var block in IniFile.Read( await Load<string>( path ) ?? "" ) )
				foreach ( var field in block.Fields.Where( x => x.Name == "Texture" ) ) files.TerrainTextures[block.Name] = field.Text;

		files.Sounds = AudioEvent.ReadAll( [await Text( "data/ini/default/soundeffects.ini" ), await Text( "data/ini/soundeffects.ini" ), await Text( "data/ini/voice.ini" )] );
		files.Effects = AudioEvent.ReadEffects( await Text( "data/ini/fxlist.ini" ) );
		// Speech is in a folder named after the install's language, and wins over a file of the same name outside it
		foreach ( var sound in mount.GetAll( ResourceType.Sound ).OrderBy( x => x.RelativePath.Count( c => c == '/' ) ) )
			files.soundPaths[System.IO.Path.GetFileNameWithoutExtension( sound.Name )] = sound.Path;

		var bytes = await Load<byte[]>( $"maps/{map}/{map}.map" ) ?? throw new System.IO.FileNotFoundException( $"The game has no map called {map}" );
		files.Map = new MapFile( bytes );
		return files;
	}

	public Texture TerrainTexture( string name )
		=> TerrainTextures.TryGetValue( name, out var file ) ? Texture.Load( $"mount://{Mount}/art/terrain/{file.ToLowerInvariant()}.vtex" ) : null;

	/// <summary>Null when the game has no such file, which a few of its sounds name.</summary>
	public SoundFile SoundFile( string name ) => soundPaths.TryGetValue( name, out var path ) ? Sandbox.SoundFile.Load( path ) : null;

	/// <summary>Null when there is no name, or no such model in the game.</summary>
	public Model ModelOf( string name )
	{
		if ( IsTestField || string.IsNullOrEmpty( name ) ) return null;
		var path = $"mount://{Mount}/art/w3d/{name.ToLowerInvariant()}.w3d.vmdl";
		return Directory.Get( Mount )?.GetByPath( path ) is null ? null : Model.Load( path );
	}
}