/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Drawable.cpp, InGameUI.cpp, Eva.cpp and SelectionXlat.cpp.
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
using SGenerals.Data;
using SGenerals.Logic;

namespace SGenerals;

/// <summary>Runs a battle and shows it: loads the map, takes orders from the mouse and moves the models.</summary>
// shortcut: one player against one opponent, both China, add a choice of side once America and the GLA can run a base
public sealed class BattleGame : Component
{
	/// <summary>The team this player controls.</summary>
	public const int Player = 1;
	const int Enemy = 2;

	[Property] public string MapName { get; set; } = "alpine assault";
	[Property] public CameraComponent Camera { get; set; }
	/// <summary>How far the view goes out, in times the original's furthest height.</summary>
	[Property, Range( 1, 4 )] public float FurthestZoom { get; set; } = 2;

	/// <summary>How hard the computer player is to beat.</summary>
	[Property] public Difficulty Difficulty { get; set; } = Difficulty.Normal;

	sealed class View
	{
		public GameObject Object;
		/// <summary>Null when the unit is shown as a box.</summary>
		public UnitModel Model;
		public Vector3 From, To;
		public float FromAngle, ToAngle;
	}

	GameFiles files;
	Battle battle;
	/// <summary>Null on the test field, and once the battle is decided.</summary>
	Opponent opponent;
	BattleSounds sounds;
	CommandBar bar;
	Radar radar;
	readonly Dictionary<Unit, View> views = new();
	readonly List<(Vector3 From, Vector3 To, float Until)> tracers = new();
	readonly HashSet<Unit> selected = new();
	Unit hovered;
	readonly List<(UnitModel Model, GameObject Object, float Until)> dead = new();
	readonly List<(GameObject Object, Vector2 Position)> props = new();
	readonly List<(string Text, Vector3 At, float From)> floating = new();
	string message = "Loading";
	/// <summary>Oldest first, at the top left.</summary>
	readonly List<(string Text, float Until)> notices = new();

	// What the next click does: put a building somewhere, or set where new units gather
	Unit builder;
	ObjectTemplate placing;
	GameObject ghost;
	float placeAngle;
	Vector3? placeAt;
	bool settingRally, attackMoving, clearing;
	readonly Dictionary<Mine, MineLights> mines = new();
	float nextMineNotice;
	int nextPowerWarning;

	BattleCamera viewpoint;
	float behind;
	Vector2? dragStart;
	/// <summary>Where the mouse was a frame ago while the middle button is held, and whether it has hold of the ground.</summary>
	Vector2? viewMouse;
	bool isHolding;
	Vector2 viewStart;
	float viewSince;

	protected override void OnStart() => _ = Begin();

	async Task Begin()
	{
		try
		{
			files = await GameFiles.FromMount( MapName );
			message = files is null ? "Zero Hour isn't installed through Steam, so this is a test field with made-up units." : "";
			files ??= TestField.Create();
			if ( !IsValid ) return;
			Place();
		}
		catch ( Exception e )
		{
			Log.Error( e );
			message = $"The battle couldn't start: {e.Message}";
		}
	}

	void Place()
	{
		var map = files.Map;
		AddModel( "Terrain", TerrainMesh.Build( map, files.TerrainTexture ), Vector3.Zero, 0 );

		battle = new Battle( map, files.Weapons, files.Armors, files.Locomotors ) { Rules = files.Rules, Objects = files.Objects, Makes = files.Makes, Upgrades = files.Upgrades, Researches = files.Researches };
		sounds = new BattleSounds( files, new GameObject( GameObject, true, "Ear" ).AddComponent<AudioListener>() );
		radar = new Radar( files, battle, sounds, this );
		bar = new CommandBar( files, battle, this, radar );
		viewpoint = new BattleCamera( files.Rules, map );
		battle.Added += AddView;
		battle.Removed += unit =>
		{
			if ( views.Remove( unit, out var view ) ) view.Object.Destroy();
			selected.Remove( unit );
		};
		battle.Built += ( building, dozer ) =>
		{
			if ( dozer.Team != Player ) return;
			Tell( files.Words( "DOZER:ConstructionComplete", files.NameOf( building.Template ) ) );
			sounds.PlayOwn( dozer, "VoiceTaskComplete", GroundPoint( dozer.Position ) );
			radar.ShowBuilt( building );
		};
		battle.Trained += unit =>
		{
			if ( unit.Team == Player ) sounds.PlayOwn( unit, "VoiceCreate", GroundPoint( unit.Position ) );
		};
		battle.Researched += ( building, upgrade ) =>
		{
			if ( building.Team != Player ) return;
			Tell( files.Words( "UPGRADE:UpgradeComplete", files.Words( upgrade.Label ) ) );
			radar.ShowUpgrade( building );
			sounds.Play( upgrade.Sound, Player, GroundPoint( building.Position ) );
		};
		battle.Attacked += unit =>
		{
			if ( unit.Team == Player ) radar.Warn( unit );
		};
		battle.PowerChanged += building => sounds.Play( files.CommonSounds.GetValueOrDefault( building.IsUnpowered ? "BuildingDisabled" : "BuildingReenabled" ), building.Team, GroundPoint( building.Position ) );
		battle.Entered += ( unit, building ) =>
		{
			selected.Remove( unit );
			sounds.Play( building.Template.EnterSound, unit.Team, GroundPoint( building.Position ) );
		};
		battle.Left += ( unit, building ) =>
		{
			sounds.Play( building.Template.ExitSound, unit.Team, GroundPoint( building.Position ) );
			if ( views.TryGetValue( unit, out var view ) ) (view.From, view.To) = (GroundPoint( unit.Position ), GroundPoint( unit.Position ));
		};
		battle.MineLaid += AddMine;
		battle.MineGone += mine =>
		{
			if ( mines.Remove( mine, out var view ) ) view.Object.Destroy();
		};
		battle.MineFound += TellOfMine;
		battle.MineBlew += ( mine, weapon, at ) => sounds.PlayEffect( weapon.FireFX, mine.Team, GroundPoint( at ) );
		battle.Disarmed += ( dozer, weapon, at ) => sounds.PlayEffect( weapon.FireFX, dozer.Team, GroundPoint( at ) );
		battle.Abandoned += unit =>
		{
			selected.Remove( unit );
			if ( views.TryGetValue( unit, out var view ) ) view.Model?.SetColor( TeamColor( 0 ) );
		};
		battle.BlewUp += ( unit, weapon ) =>
		{
			sounds.Play( weapon.FireSound, unit.Team, GroundPoint( unit.Position ) );
			sounds.PlayEffect( weapon.FireFX, unit.Team, GroundPoint( unit.Position ) );
		};
		battle.Earned += ( truck, amount ) =>
		{
			if ( truck.Team == Player ) floating.Add( (files.Words( "GUI:AddCash", amount ), GroundPoint( truck.Position ) + Vector3.Up * truck.Template.Height, Time.Now) );
		};
		battle.Fired += ( unit, weapon, at ) =>
		{
			var from = GroundPoint( unit.Position );
			tracers.Add( (from + Vector3.Up * (unit.Inside ?? unit).Template.Height * 0.8f, GroundPoint( at ) + Vector3.Up * 5, Time.Now + 0.08f) );
			var delay = weapon.PreAttackDelay / (float)IniFile.FramesPerSecond;
			sounds.Play( weapon.FireSound, unit.Team, from, delay: delay );
			sounds.PlayEffect( weapon.FireFX, unit.Team, from, delay );
		};
		battle.Landed += ( weapon, at ) => sounds.PlayEffect( weapon.DetonationFX, 0, GroundPoint( at ) );
		battle.SetOff += unit => sounds.PlayOwn( unit, unit.Health <= unit.Template.MaxHealth * 0.1f ? "SoundMoveStartDamaged" : "SoundMoveStart", GroundPoint( unit.Position ) );
		battle.Died += ( unit, type ) =>
		{
			var stay = 0f;
			foreach ( var death in Death.Pick( unit.Template.Deaths, type, Random.Shared ) )
			{
				var delay = death.Delay / (float)IniFile.FramesPerSecond;
				if ( death.IsSlow ) stay = delay;
				foreach ( var (when, effects) in death.Phases ) sounds.PlayEffect( Random.Shared.FromArray( effects ), unit.Team, GroundPoint( unit.Position ), when * delay );
			}
			if ( views.Remove( unit, out var view ) ) Bury( view, stay );
			selected.Remove( unit );
		};

		if ( files.IsTestField )
		{
			battle.Add( files.Objects["TestBuilding"], 0, new( 300, 620 ), 0.4f );
			AddSquad( 1, new( 250, 500 ), 0, "TestTank", "TestSoldier" );
			AddSquad( 2, new( 750, 500 ), MathF.PI, "TestTank", "TestSoldier" );
			viewpoint.Begin( new( 300, 500 ) );
			return;
		}

		foreach ( var item in map.Objects )
		{
			// Roads and bridges are drawn by their own code in the original
			if ( (item.Flags & 0xfe) != 0 || !files.Objects.TryGetValue( item.Name, out var template ) ) continue;
			var position = new Vector2( item.X, item.Y );
			if ( template.KindOf.Contains( "STRUCTURE" ) ) battle.Add( template, 0, position, item.Angle );
			else if ( files.ModelOf( template.Model ) is { } model ) props.Add( (AddModel( item.Name, model, GroundPoint( position ) + Vector3.Up * item.Z, item.Angle, template.Scale ), position) );
		}

		AddBase( Player, StartOf( map, 1 ) );
		opponent = new Opponent( battle, map, files.Ai, files.Scripts, files.Buttons, AddBase( Enemy, StartOf( map, 2 ) ), Difficulty, Random.Shared.Next() );
		viewpoint.Begin( StartOf( map, 1 ) );
	}

	/// <summary>Each side starts with its command centre, and a dozer just below it as in the original.</summary>
	Unit AddBase( int team, Vector2 position )
	{
		var center = files.Objects["ChinaCommandCenter"];
		battle.Add( files.Objects["ChinaVehicleDozer"], team, position - new Vector2( 0, 90 ), -MathF.PI / 2 );
		return battle.Add( center, team, position, center.PlacementAngle );
	}

	void CheckForEnd()
	{
		if ( opponent is null || (!battle.IsDefeated( Player ) && !battle.IsDefeated( Enemy )) ) return;
		message = battle.IsDefeated( Enemy ) ? "You won: the enemy has no buildings left" : "You lost: you have no buildings left";
		opponent = null;
	}

	static Vector2 StartOf( MapFile map, int player )
	{
		var start = map.Objects.FirstOrDefault( x => x.Properties.GetValueOrDefault( "waypointName" ) is string name && name == $"Player_{player}_Start" );
		return start is null ? throw new System.IO.InvalidDataException( $"The map has no start for player {player}" ) : new( start.X, start.Y );
	}

	void AddSquad( int team, Vector2 center, float angle, string tank, string soldier )
	{
		for ( var i = 0; i < 4; i++ ) battle.Add( files.Objects[tank], team, center + new Vector2( 0, (i - 1.5f) * 45 ), angle );
		var front = MathF.Cos( angle ) * 45;
		for ( var i = 0; i < 6; i++ ) battle.Add( files.Objects[soldier], team, center + new Vector2( front, (i - 2.5f) * 25 ), angle );
	}

	void AddView( Unit unit )
	{
		var (template, name, team, angle) = (unit.Template, unit.Template.Name, unit.Team, unit.Angle);
		Vector2 position = unit.Position;
		// Trees and the like make way for buildings
		if ( unit.IsUnderConstruction )
		{
			foreach ( var prop in props.Where( x => unit.DistanceTo( x.Position ) < 5 ) ) prop.Object.Destroy();
			props.RemoveAll( x => unit.DistanceTo( x.Position ) < 5 );
		}
		var ground = GroundPoint( position );
		var model = files.ModelOf( template.Model );
		var view = model is null ? AddModel( name, Model.Load( "models/dev/box.vmdl" ), ground, angle ) : AddModel<SkinnedModelRenderer>( name, model, ground, angle, template.Scale );
		if ( model is null )
		{
			// The dev box is 50 units wide and centred on its middle
			view.LocalScale = new Vector3( template.MajorRadius * 2, template.MinorRadius * 2, template.Height ) / 50;
			view.GetComponent<ModelRenderer>().Tint = TeamColor( team );
		}
		var unitModel = model is null ? null : new UnitModel( unit, files, view.GetComponent<SkinnedModelRenderer>(), team == 0 ? null : TeamColor( team ) );
		unitModel?.ShowColor();
		unitModel?.Update( battle.Frame );
		views[unit] = new View { Object = view, Model = unitModel, From = ground, To = ground, FromAngle = angle, ToAngle = angle };
	}

	void AddMine( Mine mine )
	{
		// Lies flat on the slope
		Vector2 at = mine.Position;
		var step = MapFile.CellSize;
		var normal = Vector3.Cross( GroundPoint( at + new Vector2( step, 0 ) ) - GroundPoint( at - new Vector2( step, 0 ) ), GroundPoint( at + new Vector2( 0, step ) ) - GroundPoint( at - new Vector2( 0, step ) ) ).Normal;
		mines[mine] = new MineLights( mine, files, GameObject, GroundPoint( at ), Rotation.FromToRotation( Vector3.Up, normal ) * Rotation.FromYaw( mine.Angle.RadianToDegree() ), battle.Frame );
	}

	/// <summary>A whole ring is found at once, so this speaks up only now and then.</summary>
	void TellOfMine( Mine mine )
	{
		const int quiet = 10;
		if ( Time.Now < nextMineNotice ) return;
		nextMineNotice = Time.Now + quiet;
		var isOurs = mine.Team == Player;
		Tell( files.Words( isOurs ? "MESSAGE:StealthNeutralized" : "MESSAGE:StealthDiscovered" ) );
		sounds.Play( files.CommonSounds.GetValueOrDefault( isOurs ? "StealthNeutralizedSound" : "StealthDiscoveredSound" ), Player, GroundPoint( mine.Position ) );
	}

	/// <summary>Leaves a unit's body or a building's ruins behind when the original has them.</summary>
	// shortcut: bodies vanish after a few seconds, the original sinks them into the ground
	void Bury( View view, float stay )
	{
		view.Model?.Update( battle.Frame );
		if ( view.Model?.Shows( "RUBBLE" ) == true ) return;
		if ( view.Model?.Shows( "DYING" ) == true ) dead.Add( (view.Model, view.Object, Time.Now + 5) );
		else if ( view.Model is not null ) dead.Add( (view.Model, view.Object, Time.Now + stay) );
		else view.Object.Destroy();
	}

	GameObject AddModel( string name, Model model, Vector3 position, float angle, float scale = 1 ) => AddModel<ModelRenderer>( name, model, position, angle, scale );

	GameObject AddModel<T>( string name, Model model, Vector3 position, float angle, float scale ) where T : ModelRenderer, new()
	{
		var item = new GameObject( GameObject, true, name ) { WorldPosition = position, WorldRotation = Rotation.FromYaw( angle.RadianToDegree() ), LocalScale = scale };
		item.AddComponent<T>().Model = model;
		return item;
	}

	public Color TeamColor( int team ) => team switch { Player => files.Colors.GetValueOrDefault( "ColorBlue", new Color( 0.25f, 0.5f, 1 ) ), Enemy => files.Colors.GetValueOrDefault( "ColorRed", new Color( 1, 0.3f, 0.2f ) ), _ => new Color( 0.7f, 0.7f, 0.65f ) };

	Vector3 GroundPoint( Vector2 position ) => new( position.x, position.y, files.Map.GroundAt( position.x, position.y ) );

	protected override void OnUpdate()
	{
		if ( !Camera.IsValid() ) return;
		if ( message != "" ) Camera.Hud.DrawText( message, 20, Color.White, new Rect( 0, 24, Screen.Width, 30 ), TextFlag.Center );
		if ( battle is null ) return;

		Mouse.Visibility = MouseVisibility.Visible;
		MoveCamera();
		radar.Update();
		bar.Update( selected );
		TakeOrders();

		// The rules run at the original's 30 steps a second whatever the frame rate, never more than a few to catch up
		behind = MathF.Min( behind + Time.Delta * IniFile.FramesPerSecond, 5 );
		for ( ; behind >= 1; behind-- )
		{
			battle.Step();
			opponent?.Step();
			WarnOfLowPower();
			foreach ( var (unit, view) in views )
			{
				(view.From, view.FromAngle) = (view.To, view.ToAngle);
				(view.To, view.ToAngle) = (GroundPoint( unit.Position ), unit.Angle);
				view.Model?.Update( battle.Frame );
			}
		}

		CheckForEnd();

		hovered = UnitAt( Mouse.Position );
		foreach ( var (unit, view) in views ) Show( unit, view );
		foreach ( var (mine, view) in mines ) view.Show( mine.Left > 0 && battle.IsSeenBy( mine, Player ), battle.Frame + behind );
		ShowRally();
		ShowWords();
		bar.Draw( Camera, Mouse.Position );

		foreach ( var body in dead.Where( x => x.Until < Time.Now ) ) body.Object.Destroy();
		dead.RemoveAll( x => x.Until < Time.Now );

		tracers.RemoveAll( x => x.Until < Time.Now );
		foreach ( var tracer in tracers ) DebugOverlay.Line( tracer.From, tracer.To, new Color( 1, 0.85f, 0.4f ) );
	}

	/// <summary>The side's officer says so every couple of minutes, as in the original.</summary>
	void WarnOfLowPower()
	{
		if ( battle.Frame < nextPowerWarning || battle.HasPower( Player ) ) return;
		nextPowerWarning = battle.Frame + files.LowPowerWait;
		sounds.Play( files.LowPowerSpeech, Player, Vector3.Zero );
	}

	void Show( Unit unit, View view )
	{
		view.Object.Enabled = unit.Inside is null;
		if ( unit.Inside is not null ) return;
		var position = Vector3.Lerp( view.From, view.To, behind );
		var angle = view.FromAngle + MathF.IEEERemainder( view.ToAngle - view.FromAngle, MathF.Tau ) * behind;
		var place = view.Object.WorldTransform.WithRotation( Rotation.FromYaw( angle.RadianToDegree() ) );
		if ( view.Model is not null ) view.Model.Show( place.WithPosition( position ), unit.TurretAngle, battle.Frame );
		else view.Object.WorldTransform = place.WithPosition( position + Vector3.Up * unit.Template.Height / 2 );

		// Test units are plain boxes, so their turret is a line
		if ( view.Model is null && unit.Template.HasTurret )
		{
			var barrel = Rotation.FromYaw( (angle + unit.TurretAngle).RadianToDegree() ).Forward;
			var top = position + Vector3.Up * (unit.Template.Height + 2);
			DebugOverlay.Line( top, top + barrel * 20, Color.White );
		}

		if ( unit is { Team: Player, IsUnderConstruction: true } )
		{
			var middle = Camera.PointToScreenPixels( position + Vector3.Up * unit.Template.Height / 2, out var hidden );
			if ( !hidden ) Write( files.Words( "CONTROLBAR:UnderConstructionDesc", (int)unit.Construction ), middle, "Times New Roman", 12, Color.White, isCentered: true );
		}

		var isSelected = selected.Contains( unit );
		if ( isSelected || (unit == hovered && unit.Team != 0) ) ShowHealth( unit, position );
		if ( unit.IsUnpowered ) ShowStopped( unit, position );
	}

	/// <summary>Where the health bar goes on the screen, or null when it's behind the camera.</summary>
	Rect? HealthArea( Unit unit, Vector3 position )
	{
		var above = Camera.PointToScreenPixels( position + Vector3.Up * (unit.Template.Height + 10), out var isBehind );
		if ( isBehind || !unit.Alive ) return null;
		// Wider when closer, as wide as the original's at the height it starts at
		var width = Math.Clamp( unit.Template.MajorRadius + unit.Template.MinorRadius, 20, 150 ) * 2 / viewpoint.Zoom;
		return new Rect( MathF.Floor( above.x - width * 0.45f ), MathF.Floor( above.y - 1.5f ), width, 3 );
	}

	/// <summary>Lightning over a building without power.</summary>
	void ShowStopped( Unit unit, Vector3 position )
	{
		if ( files.StoppedIcon.Length == 0 || HealthArea( unit, position ) is not { } bar ) return;
		if ( files.Picture( files.StoppedIcon[(int)(Time.Now / files.StoppedIconDelay) % files.StoppedIcon.Length] ) is not { } icon ) return;
		Camera.Hud.DrawTexture( icon, new Rect( bar.Left, bar.Top - icon.Height, icon.Width, icon.Height ) );
	}

	void ShowHealth( Unit unit, Vector3 position )
	{
		if ( HealthArea( unit, position ) is not { } bar ) return;
		var share = unit.Health / unit.Template.MaxHealth;
		float red, green, blue = 0;
		if ( unit.IsUnderConstruction ) (red, green, blue) = (0, share, 1);
		else
		{
			(red, green) = (MathF.Min( 1, 2 - share * 2 ), MathF.Min( 1, share * 2 ));
			if ( share <= 0.1f ) (red, green) = ((1 + red) / 2, green / 2);
			else if ( share > 0.5f ) (red, green) = (red / 2, (1 + green) / 2);
		}
		var outline = unit.IsUnderConstruction ? new Color( 0, share / 2, 0.5f ) : new Color( MathF.Min( 1, 2 - share * 2 ) / 2, MathF.Min( 1, share * 2 ) / 2, 0 );
		Camera.Hud.DrawRect( bar, outline );
		Camera.Hud.DrawRect( new Rect( bar.Left + 1, bar.Top + 1, (bar.Width - 2) * share, 1 ), new Color( red, green, blue ) );
	}

	/// <summary>Text in the original's size, with its shadow one pixel off.</summary>
	void Write( string text, Vector2 at, string font, int points, Color color, bool isBold = false, bool isCentered = false )
	{
		var size = files?.FontPixels( points ) ?? points;
		var flag = isCentered ? TextFlag.CenterTop : TextFlag.LeftTop;
		foreach ( var (offset, tint) in new[] { (1, Color.Black.WithAlpha( color.a )), (0, color) } )
			Camera.Hud.DrawText( new TextRendering.Scope( text, tint, size, font, isBold ? 700 : 400 ), at + offset, flag );
	}

	void MoveCamera()
	{
		DragView( Mouse.Position );
		viewpoint.Update( Camera, new Vector2( -Input.AnalogMove.y, Input.AnalogMove.x ), Input.MouseWheel.y, FurthestZoom, Time.Delta );
		sounds.Listen( viewpoint.Focus, Camera.WorldPosition );
	}

	/// <summary>The middle button pulls the ground along, or turns the view with Alt. As in the original, a quick click puts the view back.</summary>
	void DragView( Vector2 mouse )
	{
		const string MiddleButton = "mouse3";
		const float TurnPerPixel = 0.01f, ClickPixels = 5, ClickSeconds = 5f / 30;
		if ( Input.Keyboard.Pressed( MiddleButton ) && !bar.IsOver( mouse ) ) (viewMouse, viewStart, viewSince, isHolding) = (mouse, mouse, Time.Now, false);
		if ( viewMouse is not { } last ) return;

		if ( !Input.Keyboard.Down( MiddleButton ) )
		{
			viewMouse = null;
			if ( Time.Now - viewSince < ClickSeconds && MathF.Abs( mouse.x - viewStart.x ) <= ClickPixels && MathF.Abs( mouse.y - viewStart.y ) <= ClickPixels ) viewpoint.Reset();
			return;
		}
		viewMouse = mouse;
		if ( Input.Down( "Walk" ) )
		{
			isHolding = false;
			viewpoint.Turn( (mouse.x - last.x) * TurnPerPixel );
			return;
		}
		if ( !isHolding && GroundUnder( mouse ) is { } point )
		{
			viewpoint.Hold( point );
			isHolding = true;
		}
		if ( isHolding ) viewpoint.Drag( Camera, mouse );
	}

	void TakeOrders()
	{
		var mouse = Mouse.Position;
		if ( placing is not null )
		{
			Placing( mouse );
			return;
		}
		if ( dragStart is null && bar.IsOver( mouse ) )
		{
			var isRight = Input.Pressed( "attack2" );
			if ( !isRight && !Input.Pressed( "attack1" ) ) return;
			if ( bar.OnRadar( mouse ) is { } place ) UseRadar( place, isRight );
			else if ( !isRight ) bar.Click( mouse );
			return;
		}
		if ( settingRally )
		{
			if ( Input.Pressed( "attack1" ) && GroundUnder( mouse ) is { } gather ) SetRally( gather );
			if ( Input.Pressed( "attack1" ) || Input.Pressed( "attack2" ) ) settingRally = false;
			return;
		}
		if ( attackMoving )
		{
			if ( Input.Pressed( "attack1" ) && GroundUnder( mouse ) is { } there ) Order( there, isAttack: true );
			if ( Input.Pressed( "attack1" ) || Input.Pressed( "attack2" ) ) attackMoving = false;
			return;
		}
		if ( clearing )
		{
			if ( Input.Pressed( "attack1" ) && GroundUnder( mouse ) is { } minefield ) ClearMines( minefield );
			if ( Input.Pressed( "attack1" ) || Input.Pressed( "attack2" ) ) clearing = false;
			return;
		}
		if ( Input.Pressed( "attack1" ) ) dragStart = mouse;
		if ( dragStart is { } start )
		{
			var box = new Rect( MathF.Min( start.x, mouse.x ), MathF.Min( start.y, mouse.y ), MathF.Abs( start.x - mouse.x ), MathF.Abs( start.y - mouse.y ) );
			var dragged = box.Width + box.Height > 12;
			if ( dragged ) Camera.Hud.DrawRect( box, Color.Transparent, borderWidth: new Vector4( 2 ), borderColor: new Color( 0.2f, 1, 0.2f, 0.6f ) );

			if ( !Input.Down( "attack1" ) )
			{
				dragStart = null;
				Select( dragged ? battle.Units.Where( x => x.Team == Player && !x.IsStructure && x.Inside is null && box.IsInside( OnScreen( x ) ) ) : new[] { UnitAt( mouse ) }.Where( x => x is { Team: Player, IsSold: false } ) );
			}
		}

		if ( !Input.Pressed( "attack2" ) || selected.Count == 0 ) return;
		if ( UnitAt( mouse ) is { } unit && Order( unit ) ) return;
		if ( GroundUnder( mouse ) is { } goal ) Order( goal );
	}

	/// <summary>Looks at a place on the radar, or sends the selected units there with the button that gives orders.</summary>
	public void UseRadar( Vector2 place, bool isOrder )
	{
		if ( !isOrder || selected.Count == 0 )
		{
			viewpoint.LookAt( place );
			return;
		}
		Order( GroundPoint( place ), attackMoving );
		attackMoving = false;
	}

	public void Select( IEnumerable<Unit> units )
	{
		var chosen = units.ToArray();
		selected.Clear();
		selected.UnionWith( chosen );
		Say( "VoiceSelect" );
	}

	public void Deselect() => selected.Clear();

	/// <summary>One unit answers for the whole group.</summary>
	void Say( string voice )
	{
		if ( selected.FirstOrDefault( x => x.Template.Sounds.ContainsKey( voice ) ) is { } unit ) sounds.PlayOwn( unit, voice, GroundPoint( unit.Position ) );
	}

	/// <summary>Attacks, repairs, finishes or hauls, whichever fits what was clicked. False when none does.</summary>
	public bool Order( Unit target )
	{
		var trucks = selected.Count( x => battle.Haul( x, target ) );
		if ( trucks > 0 ) Say( "VoiceSupply" );
		if ( selected.Where( x => battle.Enter( x, target ) ).ToArray() is { Length: > 0 } entering )
		{
			sounds.PlayOwn( entering[0], "VoiceGarrison", GroundPoint( entering[0].Position ) );
			return true;
		}
		if ( target.Team == Player )
		{
			// Only one dozer can work on a building
			var helped = selected.Any( x => battle.Help( x, target ) );
			if ( helped ) Say( "VoiceRepair" );
			return helped || trucks > 0;
		}
		if ( target.Template.Economy.IsSupplySource ) return trucks > 0;

		var fighters = selected.Where( x => x.Guns.Length > 0 || x.Garrison.Count > 0 ).ToArray();
		foreach ( var unit in fighters ) battle.Attack( unit, target );
		if ( fighters.Length > 0 ) Say( "VoiceAttack" );
		return fighters.Length > 0;
	}

	/// <summary>Selects a unit and moves the camera to it.</summary>
	public void SelectAndShow( Unit unit )
	{
		Select( [unit] );
		viewpoint.LookAt( new Vector2( unit.Position.X, unit.Position.Y ) );
	}

	/// <summary>Shows a line of text at the top left for a while.</summary>
	public void Tell( string text )
	{
		const int most = 6, seconds = 8;
		notices.Add( (text, Time.Now + seconds) );
		if ( notices.Count > most ) notices.RemoveAt( 0 );
	}

	public void StartPlacing( Unit dozer, ObjectTemplate what )
	{
		StopPlacing();
		(builder, placing, placeAngle) = (dozer, what, what.PlacementAngle);
		ghost = files.ModelOf( what.Model ) is { } model ? AddModel( what.Name, model, Vector3.Zero, placeAngle, what.Scale ) : null;
	}

	void StopPlacing()
	{
		ghost?.Destroy();
		(ghost, placing, builder, placeAt) = (null, null, null, null);
	}

	/// <summary>The building follows the mouse. Pressing puts it down, and dragging before letting go turns it.</summary>
	void Placing( Vector2 mouse )
	{
		if ( Input.Pressed( "attack2" ) || !builder.IsReady )
		{
			StopPlacing();
			return;
		}

		var under = GroundUnder( mouse );
		if ( Input.Pressed( "attack1" ) && !bar.IsOver( mouse ) ) placeAt = under;
		if ( placeAt is { } fixedAt && under is { } towards && fixedAt.Distance( towards ) > 15 ) placeAngle = MathF.Atan2( towards.y - fixedAt.y, towards.x - fixedAt.x );
		if ( (placeAt ?? under) is not { } at ) return;

		var answer = battle.CanPlace( placing, new Vector2( at.x, at.y ), placeAngle, Player );
		if ( ghost.IsValid() )
		{
			ghost.WorldPosition = GroundPoint( new Vector2( at.x, at.y ) );
			ghost.WorldRotation = Rotation.FromYaw( placeAngle.RadianToDegree() );
			ghost.GetComponent<ModelRenderer>().Tint = answer == PlaceAnswer.Ok ? new Color( 0.5f, 1, 0.5f, 0.7f ) : new Color( 1, 0.4f, 0.4f, 0.7f );
		}
		if ( placeAt is null || Input.Down( "attack1" ) ) return;
		if ( !Construct( at ) ) placeAt = null;
	}

	/// <summary>Puts the building being placed here. False when it can't stand here, so the player can try again.</summary>
	public bool Construct( Vector3 at )
	{
		var answer = battle.Construct( builder, placing, new Vector2( at.x, at.y ), placeAngle );
		if ( answer != PlaceAnswer.Ok )
		{
			Tell( answer switch
			{
				PlaceAnswer.NotFlat => files.Words( "GUI:CantBuildNotFlatEnough" ),
				PlaceAnswer.InTheWay => files.Words( "GUI:CantBuildObjectsInTheWay" ),
				PlaceAnswer.NearSupplies => files.Words( "GUI:CantBuildTooCloseToSupplies" ),
				PlaceAnswer.NoWay => files.Words( "GUI:CantBuildNoClearPath" ),
				PlaceAnswer.BadGround => files.Words( "GUI:CantBuildRestrictedTerrain" ),
				_ => files.Words( "GUI:CantBuildThere" )
			} );
			return false;
		}
		sounds.PlayOwn( builder, "VoiceBuildResponse", GroundPoint( builder.Position ) );
		StopPlacing();
		return true;
	}

	public void StartRally() => settingRally = true;
	public void StartAttackMove() => attackMoving = true;
	public void StartClearing() => clearing = true;

	public void ClearMines( Vector3 at )
	{
		if ( selected.Count( x => battle.ClearMines( x, new Vector2( at.x, at.y ) ) ) > 0 ) Say( "VoiceDisarm" );
	}

	public void SetRally( Vector3 at )
	{
		foreach ( var building in selected.Where( x => x.Template.Economy.CreatePoint is not null ) ) building.Rally = new Vector2( at.x, at.y );
	}

	void ShowRally()
	{
		foreach ( var building in selected.Where( x => x.Rally is not null ) )
		{
			var at = GroundPoint( building.Rally.Value );
			DebugOverlay.Line( GroundPoint( building.Position ) + Vector3.Up * 5, at + Vector3.Up * 5, Color.Green );
			DebugOverlay.Line( at, at + Vector3.Up * 25, Color.Green );
		}
	}

	void ShowWords()
	{
		const float life = 1.5f;
		floating.RemoveAll( x => Time.Now - x.From > life );
		foreach ( var (text, at, from) in floating )
		{
			var age = (Time.Now - from) / life;
			var pixel = Camera.PointToScreenPixels( at + Vector3.Up * age * 20, out var hidden );
			if ( !hidden ) Write( text, pixel, "Times New Roman", 12, TeamColor( Player ).WithAlpha( 1 - age ), isCentered: true );
		}

		notices.RemoveAll( x => x.Until < Time.Now );
		foreach ( var (text, i) in notices.Select( ( x, i ) => (x.Text, i) ) )
			Write( text, new Vector2( 10, 10 + i * files.FontPixels( 10 ) * 1.2f ), "Arial", 10, i % 2 == 0 ? Color.White : new Color( 180 / 255f, 180 / 255f, 1 ), isBold: true );
	}

	/// <summary>Sends the group in a block, so they don't all head for one point.</summary>
	public void Order( Vector3 goal, bool isAttack = false )
	{
		if ( selected.All( x => x.IsStructure ) )
		{
			SetRally( goal );
			return;
		}

		if ( isAttack ) battle.AttackMoveGroup( selected, new( goal.x, goal.y ) );
		else battle.MoveGroup( selected, new( goal.x, goal.y ) );
		Say( "VoiceMove" );
	}

	Vector2 OnScreen( Unit unit )
	{
		var point = Camera.PointToScreenPixels( GroundPoint( unit.Position ) + Vector3.Up * unit.Template.Height / 2, out var isBehind );
		return isBehind ? new Vector2( -1000, -1000 ) : point;
	}

	Unit UnitAt( Vector2 pixel ) => battle.Units.Where( x => x.Inside is null ).Select( x => (Unit: x, Distance: OnScreen( x ).Distance( pixel )) )
		.Where( x => x.Distance < MathF.Max( 14, x.Unit.Radius * Screen.Width / Vector3.DistanceBetween( Camera.WorldPosition, GroundPoint( x.Unit.Position ) ) ) )
		.OrderBy( x => x.Distance ).FirstOrDefault().Unit;

	/// <summary>Where the mouse meets the ground, found by stepping along its ray.</summary>
	Vector3? GroundUnder( Vector2 pixel )
	{
		var ray = Camera.ScreenPixelToRay( pixel );
		for ( var distance = 0f; distance < 6000; distance += 3 )
		{
			var point = ray.Position + ray.Forward * distance;
			if ( point.z <= files.Map.GroundAt( point.x, point.y ) ) return point;
		}
		return null;
	}
}