using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using SGenerals.Data;
using SGenerals.Logic;

namespace SGenerals;

/// <summary>Runs a battle and shows it: loads the map, takes orders from the mouse and moves the models.</summary>
// shortcut: one player against a side that only defends itself, add an opponent and multiplayer once bases can be built
public sealed class BattleGame : Component
{
	/// <summary>The team this player controls.</summary>
	public const int Player = 1;

	[Property] public string MapName { get; set; } = "alpine assault";
	[Property] public CameraComponent Camera { get; set; }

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
	BattleSounds sounds;
	readonly Dictionary<Unit, View> views = new();
	readonly List<(Vector3 From, Vector3 To, float Until)> tracers = new();
	readonly HashSet<Unit> selected = new();
	readonly List<(UnitModel Model, GameObject Object, float Until)> dead = new();
	string message = "Loading";
	Vector3 focus;
	float zoom = 450, behind;
	Vector2? dragStart;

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

		battle = new Battle( map, files.Weapons, files.Armors, files.Locomotors );
		sounds = new BattleSounds( files, new GameObject( GameObject, true, "Ear" ).AddComponent<AudioListener>() );
		battle.Fired += ( unit, weapon, at ) =>
		{
			var from = GroundPoint( unit.Position );
			tracers.Add( (from + Vector3.Up * unit.Template.Height * 0.8f, GroundPoint( at ) + Vector3.Up * 5, Time.Now + 0.08f) );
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
			AddUnit( "TestBuilding", 0, new( 300, 620 ), 0.4f );
			AddSquad( 1, new( 250, 500 ), 0, "TestTank", "TestSoldier" );
			AddSquad( 2, new( 750, 500 ), MathF.PI, "TestTank", "TestSoldier" );
			focus = GroundPoint( new( 300, 500 ) );
			return;
		}

		foreach ( var item in map.Objects )
		{
			// Roads and bridges are drawn by their own code in the original
			if ( (item.Flags & 0xfe) != 0 || !files.Objects.TryGetValue( item.Name, out var template ) ) continue;
			var position = new Vector2( item.X, item.Y );
			if ( template.KindOf.Contains( "STRUCTURE" ) ) AddUnit( item.Name, 0, position, item.Angle );
			else if ( files.ModelOf( template.Model ) is { } model ) AddModel( item.Name, model, GroundPoint( position ) + Vector3.Up * item.Z, item.Angle, template.Scale );
		}

		var home = StartOf( map, 1 );
		AddSquad( 1, home, 0, "AmericaTankCrusader", "AmericaInfantryRanger" );
		AddSquad( 2, StartOf( map, 2 ), MathF.PI, "ChinaTankBattleMaster", "ChinaInfantryRedguard" );
		focus = GroundPoint( home );
	}

	static Vector2 StartOf( MapFile map, int player )
	{
		var start = map.Objects.FirstOrDefault( x => x.Properties.GetValueOrDefault( "waypointName" ) is string name && name == $"Player_{player}_Start" );
		return start is null ? throw new System.IO.InvalidDataException( $"The map has no start for player {player}" ) : new( start.X, start.Y );
	}

	void AddSquad( int team, Vector2 center, float angle, string tank, string soldier )
	{
		for ( var i = 0; i < 4; i++ ) AddUnit( tank, team, center + new Vector2( 0, (i - 1.5f) * 45 ), angle );
		var front = MathF.Cos( angle ) * 45;
		for ( var i = 0; i < 6; i++ ) AddUnit( soldier, team, center + new Vector2( front, (i - 2.5f) * 25 ), angle );
	}

	void AddUnit( string name, int team, Vector2 position, float angle )
	{
		var template = files.Objects[name];
		var unit = battle.Add( template, team, position, angle );
		var ground = GroundPoint( position );
		var model = files.ModelOf( template.Model );
		var view = model is null ? AddModel( name, Model.Load( "models/dev/box.vmdl" ), ground, angle ) : AddModel<SkinnedModelRenderer>( name, model, ground, angle, template.Scale );
		if ( model is null )
		{
			// The dev box is 50 units wide and centred on its middle
			view.LocalScale = new Vector3( template.MajorRadius * 2, template.MinorRadius * 2, template.Height ) / 50;
			view.GetComponent<ModelRenderer>().Tint = TeamColor( team );
		}
		var unitModel = model is null ? null : new UnitModel( unit, files, view.GetComponent<SkinnedModelRenderer>() );
		unitModel?.Update( battle.Frame );
		views[unit] = new View { Object = view, Model = unitModel, From = ground, To = ground, FromAngle = angle, ToAngle = angle };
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

	static Color TeamColor( int team ) => team switch { 1 => new Color( 0.25f, 0.5f, 1 ), 2 => new Color( 1, 0.3f, 0.2f ), _ => new Color( 0.7f, 0.7f, 0.65f ) };

	Vector3 GroundPoint( Vector2 position ) => new( position.x, position.y, files.Map.GroundAt( position.x, position.y ) );

	protected override void OnUpdate()
	{
		if ( !Camera.IsValid() ) return;
		if ( message != "" ) Camera.Hud.DrawText( message, 20, Color.White, new Rect( 0, 24, Screen.Width, 30 ), TextFlag.Center );
		if ( battle is null ) return;

		Mouse.Visibility = MouseVisibility.Visible;
		MoveCamera();
		TakeOrders();

		// The rules run at the original's 30 steps a second whatever the frame rate, never more than a few to catch up
		behind = MathF.Min( behind + Time.Delta * IniFile.FramesPerSecond, 5 );
		for ( ; behind >= 1; behind-- )
		{
			battle.Step();
			foreach ( var (unit, view) in views )
			{
				(view.From, view.FromAngle) = (view.To, view.ToAngle);
				(view.To, view.ToAngle) = (GroundPoint( unit.Position ), unit.Angle);
				view.Model?.Update( battle.Frame );
			}
		}

		foreach ( var (unit, view) in views ) Show( unit, view );

		foreach ( var body in dead.Where( x => x.Until < Time.Now ) ) body.Object.Destroy();
		dead.RemoveAll( x => x.Until < Time.Now );

		tracers.RemoveAll( x => x.Until < Time.Now );
		foreach ( var tracer in tracers ) DebugOverlay.Line( tracer.From, tracer.To, new Color( 1, 0.85f, 0.4f ) );
	}

	void Show( Unit unit, View view )
	{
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

		if ( !selected.Contains( unit ) ) return;
		var points = Enumerable.Range( 0, 25 ).Select( i => position + new Vector3( MathF.Cos( i * MathF.Tau / 24 ), MathF.Sin( i * MathF.Tau / 24 ), 0 ) * unit.Radius + Vector3.Up * 2 );
		DebugOverlay.Line( points, Color.Green );

		var above = Camera.PointToScreenPixels( position + Vector3.Up * (unit.Template.Height + 8), out var isBehind );
		if ( isBehind ) return;
		Camera.Hud.DrawRect( new Rect( above.x - 20, above.y - 3, 40, 5 ), Color.Black );
		Camera.Hud.DrawRect( new Rect( above.x - 20, above.y - 3, 40 * unit.Health / unit.Template.MaxHealth, 5 ), Color.Green );
	}

	void MoveCamera()
	{
		zoom = Math.Clamp( zoom - Input.MouseWheel.y * 40, 150, 1200 );

		var pan = Input.AnalogMove;
		focus += new Vector3( -pan.y, pan.x, 0 ) * zoom * Time.Delta;
		var map = files.Map;
		focus.x = Math.Clamp( focus.x, 0, (map.Width - 2 * map.Border) * MapFile.CellSize );
		focus.y = Math.Clamp( focus.y, 0, (map.Height - 2 * map.Border) * MapFile.CellSize );
		focus.z = map.GroundAt( focus.x, focus.y );

		var look = Rotation.From( 50, 90, 0 );
		Camera.WorldRotation = look;
		Camera.WorldPosition = focus - look.Forward * zoom;
		sounds.Listen( focus, Camera.WorldPosition );
	}

	void TakeOrders()
	{
		var mouse = Mouse.Position;
		if ( Input.Pressed( "attack1" ) ) dragStart = mouse;
		if ( dragStart is { } start )
		{
			var box = new Rect( MathF.Min( start.x, mouse.x ), MathF.Min( start.y, mouse.y ), MathF.Abs( start.x - mouse.x ), MathF.Abs( start.y - mouse.y ) );
			var dragged = box.Width + box.Height > 12;
			if ( dragged ) Camera.Hud.DrawRect( box, Color.Green.WithAlpha( 0.15f ) );

			if ( !Input.Down( "attack1" ) )
			{
				dragStart = null;
				Select( dragged ? battle.Units.Where( x => x.Team == 1 && box.IsInside( OnScreen( x ) ) ) : new[] { UnitAt( mouse ) }.Where( x => x?.Team == 1 ) );
			}
		}

		if ( !Input.Pressed( "attack2" ) || selected.Count == 0 ) return;
		if ( UnitAt( mouse ) is { Team: not 1 } enemy ) Order( enemy );
		else if ( GroundUnder( mouse ) is { } goal ) Order( goal );
	}

	public void Select( IEnumerable<Unit> units )
	{
		var chosen = units.ToArray();
		selected.Clear();
		selected.UnionWith( chosen );
		Say( "VoiceSelect" );
	}

	/// <summary>One unit answers for the whole group.</summary>
	void Say( string voice )
	{
		if ( selected.FirstOrDefault( x => x.Template.Sounds.ContainsKey( voice ) ) is { } unit ) sounds.PlayOwn( unit, voice, GroundPoint( unit.Position ) );
	}

	void Order( Unit enemy )
	{
		foreach ( var unit in selected ) battle.Attack( unit, enemy );
		Say( "VoiceAttack" );
	}

	/// <summary>Sends the group in a block, so they don't all head for one point.</summary>
	void Order( Vector3 goal )
	{
		var side = (int)MathF.Ceiling( MathF.Sqrt( selected.Count ) );
		var spacing = selected.Max( x => x.Radius ) * 2.2f;
		foreach ( var (unit, i) in selected.Select( ( x, i ) => (x, i) ) )
			battle.Move( unit, new Vector2( goal.x + (i % side - (side - 1) / 2f) * spacing, goal.y + (i / side - (side - 1) / 2f) * spacing ) );
		Say( "VoiceMove" );
	}

	Vector2 OnScreen( Unit unit )
	{
		var point = Camera.PointToScreenPixels( GroundPoint( unit.Position ) + Vector3.Up * unit.Template.Height / 2, out var isBehind );
		return isBehind ? new Vector2( -1000, -1000 ) : point;
	}

	Unit UnitAt( Vector2 pixel ) => battle.Units.Select( x => (Unit: x, Distance: OnScreen( x ).Distance( pixel )) )
		.Where( x => x.Distance < MathF.Max( 14, x.Unit.Radius * Screen.Height / zoom ) )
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