/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ControlBar.cpp, Image.cpp and GlobalLanguage.cpp.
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
	/// <summary>What the computer player does and when.</summary>
	public ScriptFile Scripts;
	readonly Dictionary<string, string> texts = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, CommandButton> buttons = new();
	public Dictionary<string, CommandButton> Buttons => buttons;
	Dictionary<string, Dictionary<int, string>> commandSets = new();
	readonly Dictionary<string, InterfaceImage> images = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Name, bool IsGrey), Texture> pictures = new();
	/// <summary>Null on the test field, which has no command bar.</summary>
	public BarScheme Bar;
	/// <summary>Window name to where the original puts it.</summary>
	public Dictionary<string, LayoutWindow> Windows = new();
	/// <summary>The parts of the command bar that stop a click from reaching the battle.</summary>
	public Edges[] SolidAreas = [];
	/// <summary>Sounds that belong to no unit, such as RadarNotifyOnlineSound.</summary>
	public Dictionary<string, string> CommonSounds = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What the side's officer says when power runs short, and how long until it's said again.</summary>
	public string LowPowerSpeech;
	public int LowPowerWait;
	/// <summary>The moving icon over something that has stopped, and how long each picture stays, in seconds.</summary>
	public string[] StoppedIcon = [];
	public float StoppedIconDelay;
	/// <summary>The effects that are drawn so far, by name.</summary>
	public Dictionary<string, BlinkEffect> Particles = new();
	/// <summary>Special powers that have to be bought with a general's points first.</summary>
	readonly HashSet<string> boughtPowers = new( StringComparer.OrdinalIgnoreCase );
	float fontGrowth = 0.7f;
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

		files.Sounds = AudioEvent.ReadAll( [await Text( "data/ini/default/soundeffects.ini" ), await Text( "data/ini/soundeffects.ini" ), await Text( "data/ini/voice.ini" ), await Text( "data/ini/default/speech.ini" ), await Text( "data/ini/speech.ini" )] );
		var lowPower = IniFile.Read( await Text( "data/ini/eva.ini" ) ).First( x => x.Name.Equals( "LowPower", StringComparison.OrdinalIgnoreCase ) );
		files.LowPowerWait = lowPower.Fields.First( x => x.Name == "TimeBetweenChecksMS" ).Frames;
		files.LowPowerSpeech = lowPower.Children.First( x => x.Fields.Any( field => field.Name == "Side" && field.Text == "China" ) ).Fields.First( x => x.Name == "Sounds" ).Text;
		var stopped = IniFile.Read( await Text( "data/ini/animation2d.ini" ) ).First( x => x.Name == "Disabled" ).Fields;
		files.StoppedIcon = stopped.Where( x => x.Name == "Image" ).Select( x => x.Text ).ToArray();
		files.StoppedIconDelay = stopped.First( x => x.Name == "AnimationDelay" ).Number / 1000;
		foreach ( var field in IniFile.Read( await Text( "data/ini/miscaudio.ini" ) ).SelectMany( x => x.Fields ).Where( x => x.Values.Length > 0 ) ) files.CommonSounds[field.Name] = field.Text;
		var shown = files.Objects.Values.Where( x => x.Minefield is not null ).SelectMany( x => x.States ).SelectMany( x => x.Particles ).Select( x => x.Effect ).Distinct().ToArray();
		files.Particles = BlinkEffect.ReadAll( await Text( "data/ini/particlesystem.ini" ), shown );
		files.Effects = AudioEvent.ReadEffects( await Text( "data/ini/fxlist.ini" ) );
		// Speech is in a folder named after the install's language, and wins over a file of the same name outside it
		foreach ( var sound in mount.GetAll( ResourceType.Sound ).OrderBy( x => x.RelativePath.Count( c => c == '/' ) ) )
			files.soundPaths[System.IO.Path.GetFileNameWithoutExtension( sound.Name )] = sound.Path;

		files.Rules = GameRules.Read( await Text( "data/ini/default/gamedata.ini" ), await Text( "data/ini/gamedata.ini" ), await Text( "data/ini/default/aidata.ini" ) );
		files.Ai = AiRules.Read( await Text( "data/ini/default/aidata.ini" ) );
		files.Scripts = new ScriptFile( await Load<byte[]>( "data/scripts/skirmishscripts.scb" )
			?? throw new System.IO.FileNotFoundException( "The game's skirmish scripts are missing. If you had S& Generals before, copy its Mount folder into s&box again" ) );
		foreach ( var block in IniFile.Read( await Text( "data/ini/multiplayer.ini" ) ).Where( x => x.Type == "MultiplayerColor" ) )
			foreach ( var field in block.Fields.Where( x => x.Name == "RGBColor" ) ) files.Colors[block.Name] = ToColor( Rgba.Read( field ) );
		files.buttons = CommandButton.ReadAll( await Text( "data/ini/default/commandbutton.ini" ) + "\n" + await Text( "data/ini/commandbutton.ini" ) );
		files.commandSets = CommandButton.ReadSets( await Text( "data/ini/commandset.ini" ) );
		files.Makes = files.ButtonsBySet( x => x.Command is "UNIT_BUILD" or "DOZER_CONSTRUCT" ? x.Object : null );
		files.Upgrades = UpgradeTemplate.ReadAll( await Text( "data/ini/upgrade.ini" ) );
		// Those that would only change buttons, or the armor of aircraft, aren't useful yet
		var useful = files.Objects.Values.SelectMany( x => x.Upgrades ).Where( x => x.Kind is not ("CommandSetUpgrade" or "ArmorUpgrade") ).SelectMany( x => x.TriggeredBy ).Append( UpgradeTemplate.Nationalism ).ToHashSet();
		// shortcut: of what an object buys only for itself, just the radar and mines, add the others with what they put on it
		var own = files.Objects.Values.SelectMany( x => x.Upgrades ).Where( x => x.Kind is "RadarUpgrade" or "GenerateMinefieldBehavior" ).SelectMany( x => x.TriggeredBy.Concat( x.UpgradedBy ) ).ToHashSet();
		files.Researches = files.ButtonsBySet( x => (x.Command == "PLAYER_UPGRADE" && useful.Contains( x.Upgrade )) || (x.Command == "OBJECT_UPGRADE" && own.Contains( x.Upgrade )) ? x.Upgrade : null );
		// As in the original, the hand made ones are read last and win
		foreach ( var file in mount.GetAll( ResourceType.Text ).Where( x => x.RelativePath.StartsWith( "data/ini/mappedimages/" ) ).OrderBy( x => x.RelativePath.Contains( "/handcreated/" ) ) )
			InterfaceImage.ReadAll( await file.GetOrCreate() as string, files.images );
		files.Bar = BarScheme.ReadAll( await Text( "data/ini/controlbarscheme.ini" ) ).GetValueOrDefault( "China" ) ?? throw new System.IO.InvalidDataException( "The game has no command bar for China" );
		var layout = WindowLayout.Read( await Text( "window/controlbar.wnd" ) );
		files.SolidAreas = layout.Where( x => !x.Status.Overlaps( ["SEE_THRU", "NOINPUT", "HIDDEN"] ) ).Select( x => x.Area ).ToArray();
		foreach ( var window in layout.Concat( WindowLayout.Read( await Text( "window/controlbarpopupdescription.wnd" ) ) ) ) files.Windows[window.Name] = window;
		foreach ( var block in IniFile.Read( await Text( "data/ini/specialpower.ini" ) ) )
			if ( block.Fields.Any( x => x.Name.Equals( "RequiredScience", StringComparison.OrdinalIgnoreCase ) ) ) files.boughtPowers.Add( block.Name );
		foreach ( var file in mount.GetAll( ResourceType.Text ).Where( x => x.RelativePath.EndsWith( "/language.ini" ) ) )
			foreach ( var field in IniFile.Read( await file.GetOrCreate() as string ).SelectMany( x => x.Fields ).Where( x => x.Name.Equals( "ResolutionFontAdjustment", StringComparison.OrdinalIgnoreCase ) ) ) files.fontGrowth = field.Number;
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

	/// <summary>The game's text for a label with values filled in.</summary>
	public string Words( string label, params object[] values ) => GameText.Format( Words( label ), values );

	public bool IsBought( string power ) => boughtPowers.Contains( power );
	public CommandButton Button( string name ) => buttons.GetValueOrDefault( name );

	/// <summary>Letters grow slower than the screen does, as in the original. In pixels.</summary>
	public float FontPixels( int points )
		=> MathF.Round( MathF.Floor( points * Math.Clamp( 1 + (Screen.Width / 800 - 1) * fontGrowth, 1, 2 ) ) * 96 / 72 );

	/// <summary>A texture by its file name without the ending, or null.</summary>
	public Texture WholePicture( string name ) => texturePaths.TryGetValue( name, out var path ) ? Texture.Load( path ) : null;

	/// <summary>A picture from the interface, or null.</summary>
	public Texture Picture( string name, bool isGrey = false )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( pictures.TryGetValue( (name, isGrey), out var known ) ) return known;
		if ( !images.TryGetValue( name, out var image ) || !texturePaths.TryGetValue( image.Texture.Split( '.' )[0], out var path ) ) return pictures[(name, isGrey)] = null;

		using var whole = Texture.Load( path )?.GetBitmap( 0 );
		using var part = whole?.Crop( new Rect( image.Left, image.Top, image.Right - image.Left, image.Bottom - image.Top ) );
		if ( isGrey ) part?.SetPixels( part.GetPixels().Select( x => new Color( x.r * 0.3f + x.g * 0.59f + x.b * 0.11f ).WithAlpha( x.a ) ).ToArray() );
		return pictures[(name, isGrey)] = part?.ToTexture( false );
	}

	public static Color ToColor( Rgba color ) => new( color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f );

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