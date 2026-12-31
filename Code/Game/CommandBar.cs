/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ControlBar.cpp, ControlBarCommand.cpp, ControlBarMultiSelect.cpp, ControlBarPopupDescription.cpp, W3DControlBar.cpp, W3DPushButton.cpp and W3DStaticText.cpp.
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
using Sandbox;
using SGenerals.Data;
using SGenerals.Logic;

namespace SGenerals;

/// <summary>The original's bar along the bottom. Its layout, pictures, colors and words come from the player's own copy of the game.</summary>
// shortcut: no general's points, menus, chat or beacons, add each with what it belongs to
sealed class CommandBar( GameFiles files, Battle battle, BattleGame game, Radar radar )
{
	const int StructureStop = 11, StructureEvacuate = 12, StructureExits = 10;
	const int Slots = 14, QueueSlots = 9, UpgradeSlots = 5, FrontLayers = 3, ShortestTip = 102;
	const float PowerBase = 7, PowerIntervals = 3, YellowRange = 5;

	const string MineClearing = "USES_MINE_CLEARING_WEAPONSET";

	enum Look { Normal, Grey, Dark }

	/// <summary>Missing marks what the original does here and this version can't yet. Job is only for a place in the queue, Soldier for who is inside.</summary>
	readonly record struct Shown( string Window, CommandButton Button, Look Look, bool IsMissing, Unit.Job Job = null, Unit Soldier = null );
	readonly List<Shown> shown = new();
	/// <summary>The small buttons around the bar, by window, with their name in the side's scheme. The order is the original's.</summary>
	static readonly (string Window, string Scheme)[] smallButtons = [("ButtonIdleWorker", "IdleWorker"), ("ButtonPlaceBeacon", "Beacon"), ("PopupCommunicator", "Buddy"), ("ButtonOptions", "Options"), ("ButtonGeneral", "General")];
	/// <summary>Windows a side's scheme can move.</summary>
	static readonly Dictionary<string, string> moved = new()
	{
		["ButtonIdleWorker"] = "Worker", ["ButtonPlaceBeacon"] = "Beacon", ["PopupCommunicator"] = "Chat", ["ButtonOptions"] = "Options", ["ButtonGeneral"] = "General",
		["ButtonLarge"] = "MinMax", ["MoneyDisplay"] = "Money", ["PowerWindow"] = "PowerBar", ["WinUAttack"] = "UAttack"
	};
	Unit[] group = [];
	Unit idleDozer;
	bool isLow;

	/// <summary>The one selected unit, or null for none or several.</summary>
	Unit Single => group.Length == 1 ? group[0] : null;
	bool IsMaking => Single is { IsUnderConstruction: false, Queue.Count: > 0 };

	Rect Area( string window ) => Area( (moved.TryGetValue( window, out var name ) ? files.Bar.Area( name ) : null) ?? files.Windows[window].Area );

	/// <summary>From the original's screen of 800 by 600 to this one, stretched both ways as it does.</summary>
	Rect Area( Edges edges )
	{
		float wide = Screen.Width / 800, high = Screen.Height / 600;
		var down = isLow ? MathF.Floor( Screen.Height * 0.9f ) - MathF.Floor( files.Windows["ControlBarParent"].Area.Top * high ) : 0;
		return Rect.FromPoints( new Vector2( MathF.Floor( edges.Left * wide ), MathF.Floor( edges.Top * high ) + down ), new Vector2( MathF.Floor( edges.Right * wide ), MathF.Floor( edges.Bottom * high ) + down ) );
	}

	Rect RadarArea => Area( "LeftHUD" ).Shrink( 1 );
	/// <summary>Where on the ground the mouse points on the radar, or null.</summary>
	public Vector2? OnRadar( Vector2 mouse ) => files.Bar is null ? null : radar.PlaceAt( RadarArea, mouse );

	public bool IsOver( Vector2 mouse ) => files.SolidAreas.Any( x => Area( x ).IsInside( mouse ) );

	/// <summary>Works out which buttons to show.</summary>
	public void Update( IReadOnlyCollection<Unit> selected )
	{
		shown.Clear();
		if ( files.Bar is null ) return;
		group = selected.Where( x => !x.IsSold && x.Team == BattleGame.Player ).ToArray();
		idleDozer = battle.Units.FirstOrDefault( IsIdleDozer );
		if ( group.Length == 0 ) return;

		if ( Single is { IsUnderConstruction: true } )
		{
			shown.Add( new( "ButtonCancelConstruction", files.Button( "Command_CancelConstruction" ), Look.Normal, false ) );
			return;
		}
		if ( IsMaking )
			foreach ( var (job, i) in Single.Queue.Take( QueueSlots ).Select( ( x, i ) => (x, i) ) )
				shown.Add( new( $"ButtonQueue{i + 1:00}", files.Button( job.Upgrade is null ? "Command_CancelUnitCreate" : "Command_CancelUpgradeCreate" ), Look.Normal, false, job ) );

		// One place for each soldier that fits, empty ones too
		var place = 0;
		for ( var slot = 1; slot <= Slots; slot++ )
		{
			if ( Single is { Template.GarrisonMax: > 0 and var most } holder && CommonButton( slot ) is { Command: "EXIT_CONTAINER" } exit )
			{
				var soldier = holder.Garrison.ElementAtOrDefault( place );
				if ( place++ < most ) shown.Add( new( $"ButtonCommand{slot:00}", exit, soldier is null ? Look.Grey : Look.Normal, false, Soldier: soldier ) );
				continue;
			}
			if ( CommonButton( slot ) is { } button && LookOf( button, out var isMissing ) is { } look ) shown.Add( new( $"ButtonCommand{slot:00}", button, look, isMissing ) );
		}
	}

	/// <summary>A group shows the buttons all its units have, apart from attack move, which one of them is enough for.</summary>
	CommandButton CommonButton( int slot )
	{
		// Houses and the like have no buttons of their own
		if ( Single is { Template: { CommandSet: "", GarrisonMax: > 0 } } )
			return files.Button( slot switch { <= StructureExits => "Command_StructureExit", StructureStop => "Command_Stop", StructureEvacuate => "Command_Evacuate", _ => "" } );
		var first = files.ButtonIn( battle.CommandSetOf( group[0] ), slot );
		if ( group.Length == 1 ) return first;
		var all = group.Select( x => files.ButtonIn( battle.CommandSetOf( x ), slot ) ).ToArray();
		if ( all.FirstOrDefault( x => x?.Command == "ATTACK_MOVE" ) is { } advance ) return advance;
		return first is not null && first.Options.Contains( "OK_FOR_MULTI_SELECT" ) && all.All( x => x == first ) ? first : null;
	}

	/// <summary>Null when the button isn't shown.</summary>
	Look? LookOf( CommandButton button, out bool isMissing )
	{
		isMissing = false;
		if ( button.Options.Contains( "SCRIPT_ONLY" ) || button.Command == "EXIT_CONTAINER" ) return null;
		// Nobody can have a general's points yet
		if ( button.Options.Contains( "NEED_SPECIAL_POWER_SCIENCE" ) && files.IsBought( button.Power ) ) return null;

		var unit = group[0];
		switch ( button.Command )
		{
			case "DOZER_CONSTRUCT" or "UNIT_BUILD":
				if ( !files.Objects.TryGetValue( button.Object, out var makes ) ) return null;
				if ( unit.Work is { IsUnderConstruction: true } ) return Look.Grey;
				return battle.CanMake( unit, makes ) switch { MakeAnswer.Ok => Look.Normal, MakeAnswer.NotFromHere => null, _ => Look.Grey };
			case "PLAYER_UPGRADE" or "OBJECT_UPGRADE" when files.Upgrades.TryGetValue( button.Upgrade, out var upgrade ) && battle.CanResearch( unit, upgrade ) is var answer and not MakeAnswer.NotFromHere:
				return answer switch { MakeAnswer.Ok => Look.Normal, MakeAnswer.AlreadyDone or MakeAnswer.Underway => Look.Dark, _ => Look.Grey };
			case "SELL" or "STOP" or "ATTACK_MOVE": return Look.Normal;
			case "FIRE_WEAPON" when button.Options.Contains( MineClearing ): return Look.Normal;
			case "EVACUATE": return group.Any( x => x.Garrison.Count > 0 ) ? Look.Normal : Look.Grey;
			case "SET_RALLY_POINT" when unit.Template.Economy.CreatePoint is not null: return Look.Normal;
			default:
				isMissing = true;
				return Look.Grey;
		}
	}

	bool IsIdleDozer( Unit unit ) => unit is { Team: BattleGame.Player, IsDozer: true, IsReady: true, Work: null, Clearing: null } && unit.Path.Count == 0;

	public void Click( Vector2 mouse )
	{
		if ( files.Bar is null ) return;
		if ( shown.FirstOrDefault( x => Area( x.Window ).IsInside( mouse ) ) is { Button: not null } found ) Press( found );
		else if ( Area( "ButtonLarge" ).IsInside( mouse ) ) isLow = !isLow;
		else if ( Area( "ButtonIdleWorker" ).IsInside( mouse ) && idleDozer is not null )
		{
			// The next one after the one selected, then around again
			var idle = battle.Units.Where( IsIdleDozer ).ToArray();
			game.SelectAndShow( idle[(Array.IndexOf( idle, Single ) + 1) % idle.Length] );
		}
	}

	/// <summary>Presses the button in a slot of the selected unit's set.</summary>
	public void Press( int slot )
	{
		if ( shown.FirstOrDefault( x => x.Window == $"ButtonCommand{slot:00}" ) is { Button: not null } found ) Press( found );
	}

	void Press( Shown found )
	{
		if ( found.Look != Look.Normal ) return;
		var button = found.Button;
		if ( found.Job is not null )
		{
			if ( Single is not null && Single.Queue.Contains( found.Job ) ) battle.CancelTraining( Single, found.Job );
			return;
		}
		switch ( button.Command )
		{
			case "EXIT_CONTAINER": battle.Leave( found.Soldier ); break;
			case "EVACUATE":
				foreach ( var unit in group ) battle.Evacuate( unit );
				break;
			case "DOZER_CONSTRUCT_CANCEL": battle.Cancel( Single ); break;
			case "DOZER_CONSTRUCT": game.StartPlacing( group[0], files.Objects[button.Object] ); break;
			case "UNIT_BUILD": battle.Train( group[0], files.Objects[button.Object] ); break;
			case "PLAYER_UPGRADE" or "OBJECT_UPGRADE": battle.Research( group[0], files.Upgrades[button.Upgrade] ); break;
			case "SET_RALLY_POINT": game.StartRally(); break;
			case "ATTACK_MOVE": game.StartAttackMove(); break;
			case "FIRE_WEAPON": game.StartClearing(); break;
			case "STOP":
				foreach ( var unit in group ) battle.Stop( unit );
				break;
			case "SELL":
				battle.Sell( group[0] );
				game.Deselect();
				break;
		}
	}

	public void Draw( CameraComponent camera, Vector2 mouse )
	{
		if ( files.Bar is not { } scheme ) return;
		using var ui = camera.BeginHud();

		// The original's view ends here, so nothing shows through the frame below it
		if ( !isLow ) Fill( ui, new Rect( 0, Screen.Height * 0.8f, Screen.Width, Screen.Height * 0.2f ), Color.Black );
		foreach ( var part in scheme.Parts.Where( x => x.Layer >= FrontLayers ) ) DrawPart( ui, part );

		radar.Draw( ui, RadarArea, camera, isLow ? Screen.Height : Screen.Height * 0.8f );

		if ( IsMaking || group.Length == 0 ) Image( ui, scheme.Image( "RightHUDImage" ), Area( "RightHUD" ) );
		else DrawPortrait( ui, group[0] );

		foreach ( var item in shown ) DrawButton( ui, item, mouse );
		if ( Single is { IsUnderConstruction: true } building ) Text( ui, "UnderConstructionDesc", files.Words( "CONTROLBAR:UnderConstructionDesc", (int)building.Construction ) );

		Image( ui, scheme.Image( "ExpBarForegroundImage" ), Area( "ExpBarForeground" ) );
		foreach ( var (window, name) in smallButtons ) DrawSmall( ui, window, name, window != "ButtonIdleWorker" || idleDozer is not null, mouse );
		var toggle = isLow ? "ToggleButtonUp" : "ToggleButtonDown";
		var large = Area( "ButtonLarge" );
		// The names of these two are the wrong way round in the original's files, and its code expects that
		Image( ui, scheme.Image( toggle + (!large.IsInside( mouse ) ? "On" : Input.Down( "attack1" ) ? "Pushed" : "In") ), large );
		Image( ui, scheme.Image( radar.IsGlowing ? "UAttackButtonHightlited" : "UAttackButtonEnable" ), Area( "WinUAttack" ) );
		Text( ui, "MoneyDisplay", files.Words( "GUI:ControlBarMoneyDisplay", battle.MoneyOf( BattleGame.Player ) ) );
		DrawPower( ui );
		foreach ( var part in scheme.Parts.Where( x => x.Layer < FrontLayers ) ) DrawPart( ui, part );
		DrawTip( ui, mouse );
	}

	void DrawPart( Painter ui, BarScheme.Part part ) => Image( ui, part.Image, Area( new Edges( part.X, part.Y, part.X + part.Width, part.Y + part.Height ) ) );

	void DrawSmall( Painter ui, string window, string name, bool isEnabled, Vector2 mouse )
	{
		var area = Area( window );
		// "Hightlited" is how the original's files spell it
		var state = !isEnabled ? "Disabled" : !area.IsInside( mouse ) ? "Enable" : Input.Down( "attack1" ) ? "Pushed" : "Hightlited";
		Image( ui, files.Bar.Image( $"{name}Button{state}" ), area );
	}

	void DrawPortrait( Painter ui, Unit unit )
	{
		var grid = Area( "WinUnitSelected" );
		var line = GameFiles.ToColor( files.Bar.Color( "CommandBarBorderColor" ) );
		Fill( ui, grid.Shrink( 1 ), GameFiles.ToColor( files.Windows["WinUnitSelected"].Fill ) );
		Frame( ui, grid, line );
		foreach ( var part in new[] { 0.33f, 0.66f } )
		{
			Fill( ui, new Rect( grid.Left, MathF.Floor( grid.Top + grid.Height * part ), grid.Width, 1 ), line );
			Fill( ui, new Rect( MathF.Floor( grid.Left + grid.Width * part ), grid.Top, 1, grid.Height ), line );
		}
		Image( ui, unit.Template.Portrait, Area( "CameoWindow" ) );
		for ( var i = 1; i <= UpgradeSlots; i++ )
			if ( unit.Template.ShownUpgrades.TryGetValue( i, out var name ) && files.Upgrades.TryGetValue( name, out var upgrade ) )
				Image( ui, upgrade.Image, Area( $"UnitUpgrade{i}" ), isGrey: !battle.HasUpgrade( unit, name ) );
	}

	void DrawButton( Painter ui, Shown item, Vector2 mouse )
	{
		var area = Area( item.Window );
		var image = item.Job is { } job ? job.Upgrade?.Image ?? job.Template.ButtonImage : item.Soldier?.Template.ButtonImage ?? item.Button.Image;
		Image( ui, image, area, item.Look == Look.Grey, item.Look == Look.Dark ? new Color( 0x90 / 255f, 0x90 / 255f, 0x90 / 255f ) : Color.White );
		if ( item.Window == "ButtonQueue01" ) Clock( ui, area, item.Job.Done );

		var border = item.Button.Border switch { "BUILD" => "Build", "ACTION" => "Action", "UPGRADE" => "Upgrade", "SYSTEM" => "System", _ => null };
		if ( border is not null ) Frame( ui, area.Grow( 1 ), GameFiles.ToColor( files.Bar.Color( $"ButtonBorder{border}Color" ) ) );
		if ( item.Look == Look.Normal && area.IsInside( mouse ) ) Image( ui, Input.Down( "attack1" ) ? "Cameo_push" : "Cameo_hilited", area );
	}

	/// <summary>Darkens what is left to do, clockwise from the top.</summary>
	void Clock( Painter ui, Rect area, float done )
	{
		if ( done >= 1 ) return;
		var center = area.Center;
		// Eighths of a turn are equally long along the edge, as in the original
		float Side( float eighths ) => Math.Clamp( MathF.Abs( eighths % 8 - 4 ) - 2, -1, 1 );
		Vector2 Edge( float turn ) => center + new Vector2( Side( turn * 8 + 6 ) * area.Width / 2, Side( turn * 8 + 4 ) * area.Height / 2 );
		var points = new List<Vector2> { center, Edge( done ) };
		for ( var corner = 0.125f; corner < 1; corner += 0.25f )
			if ( corner > done ) points.Add( Edge( corner ) );
		points.Add( Edge( 1 ) );
		using var scope = ui.Scope();
		ui.Fill = GameFiles.ToColor( files.Bar.Color( "BuildUpClockColor" ) );
		ui.Polygon( points.ToArray() );
	}

	/// <summary>Made power is the length of the bar and used power is the marker, both on a scale that gets tighter.</summary>
	void DrawPower( Painter ui )
	{
		var (made, used) = battle.PowerOf( BattleGame.Player );
		var area = Area( "PowerWindow" );
		var point = files.Picture( used > made ? "PowerPointR" : used > made - YellowRange ? "PowerPointY" : "PowerPointG" );
		var slider = files.Picture( "PowerBarSlider" );
		if ( point is null || slider is null ) return;

		float Length( float power ) => power <= 0 ? 0 : MathF.Floor( Math.Clamp( MathF.Log( power, PowerBase ) * MathF.Floor( area.Width / PowerIntervals ), 0, area.Width ) );
		var length = Length( made );
		Tile( ui, point, area with { Width = length }, isAcross: true );
		var needle = Length( used == 1 ? 1.5f : used );
		if ( length <= 0 && needle <= 0 ) return;
		var left = needle >= area.Width ? area.Right - slider.Width : MathF.Max( area.Left, area.Left + needle - slider.Width / 2 );
		ui.Texture( slider, new Rect( left, area.Bottom - slider.Height, slider.Width, slider.Height ) );
	}

	/// <summary>What the mouse is over, in the box above the left of the bar.</summary>
	void DrawTip( Painter ui, Vector2 mouse )
	{
		string name, cost = "", text;
		if ( shown.FirstOrDefault( x => Area( x.Window ).IsInside( mouse ) ) is { Button: not null } over ) (name, cost, text) = Describe( over );
		else if ( Area( "PowerWindow" ).IsInside( mouse ) )
		{
			var (made, used) = battle.PowerOf( BattleGame.Player );
			(name, text) = (files.Words( "CONTROLBAR:Power" ), files.Words( "CONTROLBAR:PowerDescription", made, used ));
		}
		else if ( Area( "MoneyDisplay" ).IsInside( mouse ) ) (name, text) = (files.Words( "CONTROLBAR:Money" ), files.Words( "CONTROLBAR:MoneyDescription" ));
		else if ( Area( "GeneralsExp" ).IsInside( mouse ) ) (name, text) = (files.Words( "CONTROLBAR:GeneralsExp" ), files.Words( "CONTROLBAR:GeneralsExpDescription" ));
		else return;

		// The box grows upwards until the description fits
		Rect box = Area( "Parent" ), body = Area( "StaticTextDescription" );
		var window = files.Windows["StaticTextDescription"];
		using ( ui.Scope() )
		{
			ui.TextStyle = Style( window ) with { Alignment = TextFlag.LeftTop | TextFlag.WordWrap };
			var needed = text == "" ? 0 : ui.MeasureText( text, new Vector2( body.Width - 10, 4000 ) ).y;
			var grow = MathF.Max( needed - body.Height, ShortestTip - box.Height );
			box.Top -= grow;
			body.Top -= grow;
			DrawBox( ui, box );
			Text( ui, "StaticTextName", name, -grow );
			if ( cost != "" ) Text( ui, "StaticTextCost", cost, -grow );
			Words( ui, window, text, body );
		}
	}

	(string Name, string Cost, string Text) Describe( Shown item )
	{
		var button = item.Button;
		string name = files.Words( button.Label ), text = files.Words( button.Description );
		if ( item.Job is not null || button.Command == "DOZER_CONSTRUCT_CANCEL" ) return (name, "", text);
		if ( item.IsMissing ) text += "\n\nThis isn't in S& Generals yet.";

		void Add( string label ) => text += "\n\n" + files.Words( label );
		if ( button.Command is "DOZER_CONSTRUCT" or "UNIT_BUILD" )
		{
			var makes = files.Objects[button.Object];
			switch ( battle.CanMake( group[0], makes ) )
			{
				case MakeAnswer.NoMoney: Add( "TOOLTIP:TooltipNotEnoughMoneyToBuild" ); break;
				case MakeAnswer.QueueFull: Add( "TOOLTIP:TooltipCannotPurchaseBecauseQueueFull" ); break;
				case MakeAnswer.TooMany: Add( makes.KindOf.Contains( "STRUCTURE" ) ? "TOOLTIP:TooltipCannotBuildBuildingBecauseMaximumNumber" : "TOOLTIP:TooltipCannotBuildUnitBecauseMaximumNumber" ); break;
			}
			var needs = battle.Missing( makes, BattleGame.Player ).Select( row => string.Join( $" {files.Words( "CONTROLBAR:OrRequirement" )} ", row.Select( NameOf ) ) ).ToList();
			if ( makes.NeedsScience ) needs.Add( files.Words( "CONTROLBAR:GeneralsPromotion" ) );
			if ( needs.Count > 0 ) text += "\n" + files.Words( "CONTROLBAR:Requirements", string.Join( ", ", needs ) );
			return (name, makes.BuildCost > 0 ? files.Words( "TOOLTIP:Cost", makes.BuildCost ) : "", text);
		}
		if ( button.Command is not ("PLAYER_UPGRADE" or "OBJECT_UPGRADE") || !files.Upgrades.TryGetValue( button.Upgrade, out var upgrade ) ) return (name, "", text);

		if ( battle.HasUpgrade( group[0], upgrade.Name ) ) return (name, "", files.Words( "TOOLTIP:AlreadyUpgradedDefault" ));
		if ( !item.IsMissing )
			switch ( battle.CanResearch( group[0], upgrade ) )
			{
				case MakeAnswer.NoMoney: Add( "TOOLTIP:TooltipNotEnoughMoneyToBuild" ); break;
				case MakeAnswer.QueueFull: Add( "TOOLTIP:TooltipCannotPurchaseBecauseQueueFull" ); break;
			}
		return (name, files.Words( "TOOLTIP:Cost", upgrade.Cost ), text);
	}

	string NameOf( string name ) => files.Objects.TryGetValue( name, out var template ) ? files.NameOf( template ) : name;

	void DrawBox( Painter ui, Rect box )
	{
		if ( files.Picture( "Helpbox-top" ) is not { } top || files.Picture( "Helpbox-middle" ) is not { } middle || files.Picture( "Helpbox-bottom" ) is not { } bottom ) return;
		Tile( ui, middle, new Rect( box.Left, box.Top + top.Height, box.Width, box.Height - top.Height - bottom.Height ), isAcross: false );
		ui.Texture( bottom, new Rect( box.Left, box.Bottom - bottom.Height, box.Width, bottom.Height ) );
		ui.Texture( top, new Rect( box.Left, MathF.Min( box.Top, box.Bottom - bottom.Height - top.Height ), box.Width, top.Height ) );
	}

	/// <summary>Repeats a picture one way, cutting off the last one, and stretches it the other way.</summary>
	static void Tile( Painter ui, Texture picture, Rect area, bool isAcross )
	{
		if ( area.Width <= 0 || area.Height <= 0 ) return;
		using var scope = ui.Scope();
		ui.Clip( area );
		if ( isAcross )
			for ( var x = area.Left; x < area.Right; x += picture.Width ) ui.Texture( picture, new Rect( x, area.Top, picture.Width, area.Height ) );
		else
			for ( var y = area.Top; y < area.Bottom; y += picture.Height ) ui.Texture( picture, new Rect( area.Left, y, area.Width, picture.Height ) );
	}

	void Image( Painter ui, string name, Rect area, bool isGrey = false, Color? tint = null )
	{
		if ( files.Picture( name, isGrey ) is { } picture ) ui.Texture( picture, area, tint );
	}

	static void Fill( Painter ui, Rect area, Color color )
	{
		using var scope = ui.Scope();
		ui.Fill = color;
		ui.Rect( area );
	}

	/// <summary>A line of one pixel along the inside.</summary>
	static void Frame( Painter ui, Rect area, Color color )
	{
		Fill( ui, new Rect( area.Left, area.Top, area.Width, 1 ), color );
		Fill( ui, new Rect( area.Left, area.Bottom - 1, area.Width, 1 ), color );
		Fill( ui, new Rect( area.Left, area.Top, 1, area.Height ), color );
		Fill( ui, new Rect( area.Right - 1, area.Top, 1, area.Height ), color );
	}

	TextStyle Style( LayoutWindow window ) => new( window.Font == "Generals" ? "Arial" : window.Font, files.FontPixels( window.FontSize ) ) { FontWeight = window.IsBold ? 700 : 400 };

	void Text( Painter ui, string name, string text, float down = 0 )
	{
		var area = Area( name );
		area.Position += new Vector2( 0, down );
		Words( ui, files.Windows[name], text, area );
	}

	/// <summary>Text halfway down its window, with a shadow one pixel off.</summary>
	void Words( Painter ui, LayoutWindow window, string text, Rect area )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		const float margin = 7;
		var inside = window.IsCentered ? area : new Rect( area.Left + margin, area.Top, area.Width - 10, area.Height );
		var style = Style( window ) with { Alignment = (window.IsCentered ? TextFlag.Center : TextFlag.LeftCenter) | TextFlag.WordWrap };
		using var scope = ui.Scope();
		ui.TextStyle = style with { Color = Color.Black };
		ui.Text( text, new Rect( inside.Position + 1, inside.Size ) );
		ui.TextStyle = style with { Color = GameFiles.ToColor( window.TextColor ) };
		ui.Text( text, inside );
	}
}
