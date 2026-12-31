/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ControlBar.cpp, ControlBarCommand.cpp and ControlBarPopupDescription.cpp.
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
using Sandbox.Rendering;
using SGenerals.Data;
using SGenerals.Logic;

namespace SGenerals;

/// <summary>The bar along the bottom: money, power, what's selected and the buttons for it, with the original's pictures and words.</summary>
// shortcut: a plain panel, add the original's frame, radar and portraits with the rest of its interface
sealed class CommandBar( GameFiles files, Battle battle, BattleGame game )
{
	const int Slots = 14, Columns = 7;
	static readonly Color Panel = new( 0.05f, 0.06f, 0.08f, 0.88f ), Edge = new( 0.45f, 0.4f, 0.25f ), Dim = new( 0.35f, 0.35f, 0.35f );

	readonly record struct Shown( CommandButton Button, Rect Area, ObjectTemplate Makes, UpgradeTemplate Upgrade, MakeAnswer Answer );
	readonly List<Shown> shown = new();
	readonly List<(Unit.Job Job, Rect Area)> jobs = new();
	Rect bar, cancel;
	Unit owner;

	float Scale => Screen.Height / 1080;
	public bool IsOver( Vector2 mouse ) => bar.IsInside( mouse );

	/// <summary>Works out what to show. Nothing is drawn for a mixed group, as it has no buttons in common.</summary>
	public void Update( IReadOnlyCollection<Unit> selected )
	{
		var scale = Scale;
		bar = new Rect( 0, Screen.Height - 160 * scale, Screen.Width, 160 * scale );
		shown.Clear();
		jobs.Clear();
		cancel = default;
		owner = selected.Select( x => x.Template.Name ).Distinct().Count() == 1 ? selected.First() : null;
		if ( owner is null || owner.IsSold ) return;

		var size = new Vector2( 80, 64 ) * scale;
		var corner = new Vector2( Screen.Width / 2 - size.x * Columns / 2, bar.Top + 14 * scale );
		if ( owner.IsUnderConstruction )
		{
			cancel = new Rect( corner.x, corner.y, 220 * scale, 44 * scale );
			return;
		}

		for ( var slot = 1; slot <= Slots; slot++ )
		{
			if ( files.ButtonIn( owner.Template.CommandSet, slot ) is not { } button || !IsUsable( button, out var makes, out var upgrade ) ) continue;
			// Slots run down the first column, then down the next
			var area = new Rect( corner.x + (slot - 1) / 2 * size.x, corner.y + (slot - 1) % 2 * size.y, size.x - 4 * scale, size.y - 4 * scale );
			shown.Add( new( button, area, makes, upgrade, makes is not null ? battle.CanMake( owner, makes ) : upgrade is not null ? battle.CanResearch( owner, upgrade ) : MakeAnswer.Ok ) );
		}
		shown.RemoveAll( x => x.Answer == MakeAnswer.NotFromHere );

		foreach ( var (job, i) in owner.Queue.Select( ( x, i ) => (x, i) ) )
			jobs.Add( (job, new Rect( corner.x + (Columns + 0.4f + i % 5) * size.x, corner.y + i / 5 * size.y, size.x - 4 * scale, size.y - 4 * scale )) );
	}

	// shortcut: special powers, mines, radar and other upgrades that do nothing yet have no button, add each with its feature
	bool IsUsable( CommandButton button, out ObjectTemplate makes, out UpgradeTemplate upgrade )
	{
		upgrade = button.Command == "PLAYER_UPGRADE" ? files.Upgrades.GetValueOrDefault( button.Upgrade ) : null;
		makes = button.Command is "DOZER_CONSTRUCT" or "UNIT_BUILD" ? files.Objects.GetValueOrDefault( button.Object ) : null;
		return makes is not null || upgrade is not null || button.Command == "SELL" || (button.Command == "SET_RALLY_POINT" && owner.Template.Economy.CreatePoint is not null);
	}

	public void Click( Vector2 mouse )
	{
		if ( owner is null ) return;
		if ( cancel.Width > 0 && cancel.IsInside( mouse ) ) battle.Cancel( owner );
		else if ( jobs.FirstOrDefault( x => x.Area.IsInside( mouse ) ).Job is { } job ) battle.CancelTraining( owner, job );
		else if ( shown.FirstOrDefault( x => x.Area.IsInside( mouse ) ) is { Button: not null } found ) Press( found );
	}

	/// <summary>Presses the button in a slot of the selected unit's set.</summary>
	public void Press( int slot )
	{
		if ( files.ButtonIn( owner?.Template.CommandSet, slot ) is { } button && shown.FirstOrDefault( x => x.Button == button ) is { Button: not null } found ) Press( found );
	}

	void Press( Shown found )
	{
		if ( found.Answer != MakeAnswer.Ok )
		{
			game.Tell( Problem( found ) );
			return;
		}
		switch ( found.Button.Command )
		{
			case "DOZER_CONSTRUCT": game.StartPlacing( owner, found.Makes ); break;
			case "UNIT_BUILD": battle.Train( owner, found.Makes ); break;
			case "PLAYER_UPGRADE": battle.Research( owner, found.Upgrade ); break;
			case "SET_RALLY_POINT": game.StartRally(); break;
			case "SELL":
				battle.Sell( owner );
				game.Deselect();
				break;
		}
	}

	string Problem( Shown item ) => item.Answer switch
	{
		MakeAnswer.NoMoney => "Not enough money",
		MakeAnswer.QueueFull => "The queue is full",
		MakeAnswer.TooMany => "You can't have any more of these",
		MakeAnswer.AlreadyDone => "You already have this upgrade",
		MakeAnswer.Underway => "Already being researched",
		MakeAnswer.Missing when item.Makes.NeedsScience => "Needs a general's promotion",
		MakeAnswer.Missing => "Needs " + string.Join( " and ", battle.Missing( item.Makes, BattleGame.Player ).Select( row => string.Join( " or ", row.Select( NameOf ) ) ) ),
		_ => ""
	};

	string NameOf( string name ) => files.Objects.TryGetValue( name, out var template ) ? files.NameOf( template ) : name;

	public void Draw( CameraComponent camera, Vector2 mouse )
	{
		var hud = camera.Hud;
		var scale = Scale;
		hud.DrawRect( bar, Panel, borderWidth: new Vector4( 0, 2, 0, 0 ), borderColor: Edge );

		var (made, used) = battle.PowerOf( BattleGame.Player );
		var left = 24 * scale;
		hud.DrawText( $"${battle.MoneyOf( BattleGame.Player )}", 30 * scale, new Color( 1, 0.9f, 0.45f ), new Vector2( left, bar.Top + 12 * scale ) );
		hud.DrawText( $"Power {used} of {made}", 18 * scale, made >= used ? Color.Green : Color.Red, new Vector2( left, bar.Top + 52 * scale ) );
		if ( owner is null ) return;

		hud.DrawText( files.NameOf( owner.Template ), 20 * scale, Color.White, new Vector2( left, bar.Top + 82 * scale ) );
		var detail = owner.Boxes > 0 || owner.Template.Economy.IsTruck ? $"{owner.Boxes} supply boxes" : $"{MathF.Ceiling( owner.Health )} of {owner.Template.MaxHealth}";
		hud.DrawText( detail, 16 * scale, Color.White.WithAlpha( 0.7f ), new Vector2( left, bar.Top + 110 * scale ) );

		if ( cancel.Width > 0 )
		{
			hud.DrawRect( cancel, Dim.WithAlpha( cancel.IsInside( mouse ) ? 1 : 0.6f ) );
			hud.DrawText( $"Cancel ({(int)owner.Construction}% built)", 18 * scale, Color.White, cancel, TextFlag.Center );
		}

		foreach ( var item in shown )
		{
			DrawPicture( hud, item.Button.Image, item.Area, files.Words( item.Button.Label ), item.Answer == MakeAnswer.Ok ? Color.White : Dim, item.Area.IsInside( mouse ) );
		}
		foreach ( var (job, area) in jobs )
		{
			DrawPicture( hud, job.Upgrade?.Image ?? job.Template.ButtonImage, area, job.Upgrade is { } upgrade ? files.Words( upgrade.Label ) : files.NameOf( job.Template ), Color.White, area.IsInside( mouse ) );
			hud.DrawRect( new Rect( area.Left, area.Top, area.Width, area.Height * (1 - job.Done) ), Color.Black.WithAlpha( 0.55f ) );
			hud.DrawText( $"{(int)(job.Done * 100)}%", 16 * scale, Color.White, area, TextFlag.Center );
		}

		if ( shown.FirstOrDefault( x => x.Area.IsInside( mouse ) ) is { Button: not null } over ) DrawTip( hud, over );
		else if ( jobs.Any( x => x.Area.IsInside( mouse ) ) ) game.Tell( "Click to cancel and get the money back" );
	}

	void DrawPicture( HudPainter hud, string image, Rect area, string words, Color tint, bool isOver )
	{
		if ( files.Picture( image ) is { } picture ) hud.DrawTexture( picture, area, tint );
		else
		{
			hud.DrawRect( area, Dim );
			hud.DrawText( words, 13 * Scale, tint, area, TextFlag.Center | TextFlag.WordWrap );
		}
		if ( isOver ) hud.DrawRect( area, Color.Transparent, borderWidth: new Vector4( 2 ), borderColor: Edge );
	}

	void DrawTip( HudPainter hud, Shown item )
	{
		var scale = Scale;
		var area = new Rect( Math.Clamp( item.Area.Left, 8, Screen.Width - 490 * scale ), bar.Top - 190 * scale, 480 * scale, 180 * scale );
		hud.DrawRect( area, Panel, borderWidth: new Vector4( 1 ), borderColor: Edge );
		var inside = area.Shrink( 12 * scale );
		var title = files.Words( item.Button.Label );
		if ( item.Makes is { } makes ) title += $"  ${makes.BuildCost}  {battle.FramesToMake( makes, BattleGame.Player ) / IniFile.FramesPerSecond}s";
		if ( item.Upgrade is { } upgrade ) title += $"  ${upgrade.Cost}  {upgrade.Frames / IniFile.FramesPerSecond}s";
		hud.DrawText( title, 18 * scale, new Color( 1, 0.9f, 0.45f ), inside, TextFlag.LeftTop );
		var top = 28 * scale;
		if ( item.Answer != MakeAnswer.Ok )
		{
			hud.DrawText( Problem( item ), 15 * scale, new Color( 1, 0.45f, 0.35f ), new Rect( inside.Left, inside.Top + top, inside.Width, 20 * scale ), TextFlag.LeftTop );
			top += 24 * scale;
		}
		hud.DrawText( files.Words( item.Button.Description ), 15 * scale, Color.White, new Rect( inside.Left, inside.Top + top, inside.Width, inside.Height - top ), TextFlag.LeftTop | TextFlag.WordWrap );
	}
}
