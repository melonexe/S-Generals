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

	public GameRules Rules = new();
	public AiRules Ai;
	readonly Dictionary<string, string> texts = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, CommandButton> buttons = new();
	Dictionary<string, Dictionary<int, string>> commandSets = new();
	readonly Dictionary<string, InterfaceImage> images = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> pictures = new();
	readonly Dictionary<string, string> texturePaths = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Command set name to what its buttons can make.</summary>
	public Dictionary<string, HashSet<string>> Makes = new();
	/// <summary>The same for the upgrades they research, without those that wouldn't do anything yet.</summary>
	public Dictionary<string, HashSet<string>> Researches = new();
	public Dictionary<string, UpgradeTemplate> Upgrades = new();

	/// <summary>Color name, such as ColorRed, to its color.</summary>
	public Dictionary<string, Color> Colors = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Material, Color Color), Material> colored = new();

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

		files.Rules = GameRules.Read( await Text( "data/ini/default/gamedata.ini" ), await Text( "data/ini/gamedata.ini" ) );
		files.Ai = AiRules.Read( await Text( "data/ini/default/aidata.ini" ) );
		foreach ( var block in IniFile.Read( await Text( "data/ini/multiplayer.ini" ) ).Where( x => x.Type == "MultiplayerColor" ) )
			foreach ( var field in block.Fields.Where( x => x.Name == "RGBColor" ) ) files.Colors[block.Name] = ReadColor( field );
		files.buttons = CommandButton.ReadAll( await Text( "data/ini/default/commandbutton.ini" ) + "\n" + await Text( "data/ini/commandbutton.ini" ) );
		files.commandSets = CommandButton.ReadSets( await Text( "data/ini/commandset.ini" ) );
		files.Makes = files.ButtonsBySet( x => x.Command is "UNIT_BUILD" or "DOZER_CONSTRUCT" ? x.Object : null );
		files.Upgrades = UpgradeTemplate.ReadAll( await Text( "data/ini/upgrade.ini" ) );
		var useful = files.Objects.Values.SelectMany( x => x.Upgrades ).SelectMany( x => x.TriggeredBy ).Append( UpgradeTemplate.Nationalism ).ToHashSet();
		files.Researches = files.ButtonsBySet( x => x.Command == "PLAYER_UPGRADE" && useful.Contains( x.Upgrade ) ? x.Upgrade : null );
		foreach ( var file in mount.GetAll( ResourceType.Text ).Where( x => x.RelativePath.StartsWith( "data/ini/mappedimages/" ) ) )
			InterfaceImage.ReadAll( await file.GetOrCreate() as string, files.images );
		// The text is in a folder named after the install's language
		foreach ( var file in mount.GetAll( ResourceType.Binary ).Where( x => x.RelativePath.EndsWith( "/generals.csf" ) ) )
			foreach ( var (label, words) in GameText.Read( await file.GetOrCreate() as byte[] ) ) files.texts[label] = words;
		// Last wins: the language's folder over the shared one, which has older pictures, and .dds over .tga
		foreach ( var file in mount.GetAll( ResourceType.Texture ).OrderBy( x => !x.RelativePath.StartsWith( "art/textures/" ) ).ThenBy( x => x.RelativePath.Contains( ".dds" ) ) )
			files.texturePaths[System.IO.Path.GetFileName( file.RelativePath ).Split( '.' )[0]] = file.Path;

		var bytes = await Load<byte[]>( $"maps/{map}/{map}.map" ) ?? throw new System.IO.FileNotFoundException( $"The game has no map called {map}" );
		files.Map = new MapFile( bytes );
		return files;
	}

	/// <summary>For each command set, what the picked names of its buttons are.</summary>
	Dictionary<string, HashSet<string>> ButtonsBySet( Func<CommandButton, string> pick )
		=> commandSets.ToDictionary( x => x.Key, x => x.Value.Values.Where( buttons.ContainsKey ).Select( name => pick( buttons[name] ) ).Where( name => name is not null )
			.ToHashSet( StringComparer.OrdinalIgnoreCase ), StringComparer.OrdinalIgnoreCase );

	public Texture TerrainTexture( string name )
		=> TerrainTextures.TryGetValue( name, out var file ) ? Texture.Load( $"mount://{Mount}/art/terrain/{file.ToLowerInvariant()}.vtex" ) : null;

	public CommandButton ButtonIn( string set, int slot ) => buttons.GetValueOrDefault( commandSets.GetValueOrDefault( set ?? "" )?.GetValueOrDefault( slot ) ?? "" );

	/// <summary>The game's text for a label. "&" marks a letter as its key, which isn't shown.</summary>
	public string Words( string label ) => texts.TryGetValue( label ?? "", out var words ) ? words.Replace( "&", "" ) : label ?? "";
	public string NameOf( ObjectTemplate template ) => template.DisplayName == "" ? template.Name : Words( template.DisplayName );

	/// <summary>A picture from the interface, or null.</summary>
	public Texture Picture( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( pictures.TryGetValue( name, out var known ) ) return known;
		if ( !images.TryGetValue( name, out var image ) || !texturePaths.TryGetValue( image.Texture.Split( '.' )[0], out var path ) ) return pictures[name] = null;

		using var whole = Texture.Load( path )?.GetBitmap( 0 );
		using var part = whole?.Crop( new Rect( image.Left, image.Top, image.Right - image.Left, image.Bottom - image.Top ) );
		return pictures[name] = part?.ToTexture( false );
	}

	/// <summary>Written as R:255 G:0 B:0.</summary>
	static Color ReadColor( IniFile.Field field )
	{
		var parts = string.Join( " ", field.Values ).Split( [' ', ':'], StringSplitOptions.RemoveEmptyEntries );
		return new Color( IniFile.ParseNumber( parts[1] ) / 255, IniFile.ParseNumber( parts[3] ) / 255, IniFile.ParseNumber( parts[5] ) / 255 );
	}

	/// <summary>A model's material in a side's color, or null when it doesn't show one. The mount marks those that do.</summary>
	public Material Colored( Material material, Color color )
	{
		bool isTint = material.Name.Contains( "_sidetint" ), isMask = material.Name.Contains( "_sidemask" );
		if ( !isTint && !isMask ) return null;
		if ( colored.TryGetValue( (material.Name, color), out var known ) ) return known;

		var copy = material.CreateCopy();
		if ( isTint ) copy.Set( "g_vColorTint", color );
		else if ( material.GetTexture( "g_tColor" )?.GetBitmap( 0 ) is { } bitmap )
		{
			using ( bitmap )
			{
				// The more see-through the texture is, the more of the side's color shows
				bitmap.SetPixels( bitmap.GetPixels().Select( x => Color.Lerp( color, x, x.a ).WithAlpha( 1 ) ).ToArray() );
				copy.Set( "g_tColor", bitmap.ToTexture( true ) );
			}
		}
		return colored[(material.Name, color)] = copy;
	}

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