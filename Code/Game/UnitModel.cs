/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from W3DModelDraw.cpp and Drawable.cpp.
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

/// <summary>Shows a unit's original model: picks the model and animation for what it is doing, and turns its turret.</summary>
sealed class UnitModel( Unit unit, GameFiles files, SkinnedModelRenderer renderer, Color? color )
{
	/// <summary>How long a muzzle flash stays, in steps of the rules.</summary>
	const int FlashFrames = 3;

	ModelState state;
	ModelState.Animation animation;
	float speed;
	bool backwards;
	int painted;
	/// <summary>How far it has gone dark for having no power, from 0 to 1.</summary>
	float darkness;

	BoneCollection.Bone turret;
	BoneCollection.Bone[] onTurret = [];
	(char Slot, BoneCollection.Bone Bone)[] flashes = [];

	/// <summary>True when the current state was made for this condition, such as DYING.</summary>
	public bool Shows( string condition ) => state?.Conditions.Any( x => x.Contains( condition ) ) ?? false;

	/// <summary>Called after each step of the rules, because a shot is only FIRING for one of them.</summary>
	public void Update( int frame )
	{
		var next = unit.Template.StateFor( unit.Conditions( frame ) );
		if ( next is not null && next != state )
		{
			if ( state?.Model != next.Model && files.ModelOf( next.Model ) is { } model )
			{
				renderer.Model = model;
				ShowColor();
			}
			state = next;
			renderer.Enabled = state.Model != "";
			FindBones();
			Play();
		}
		else if ( animation.Name is not null && (state.IsIdle || state.Restarts) && Finished )
		{
			Play();
		}
	}

	/// <summary>Paints the parts of the model that show whose it is.</summary>
	public void ShowColor()
	{
		if ( color is not { } side ) return;
		// The last model may have had more materials than this one
		for ( var i = 0; i < Math.Max( renderer.Materials.Count, painted ); i++ )
			renderer.Materials.SetOverride( i, i < renderer.Materials.Count ? files.Colored( renderer.Materials.GetOriginal( i ), side ) : null );
		painted = renderer.Materials.Count;
	}

	public void SetColor( Color side )
	{
		color = side;
		ShowColor();
	}

	bool Finished => renderer.SceneModel.IsValid() && renderer.Sequence.IsFinished;

	void Play()
	{
		var choices = state.Animations.Where( x => state.Animations.Count == 1 || x != animation ).ToArray();
		animation = choices.Length > 0 ? Game.Random.FromArray( choices ) : state.Animations.FirstOrDefault();
		speed = state.Mode == "MANUAL" ? 0 : Game.Random.Float( state.MinSpeed, state.MaxSpeed );
		backwards = state.Mode.EndsWith( "BACKWARDS" );

		renderer.UseAnimGraph = false;
		// shortcut: a few objects borrow another model's animation, which isn't loaded with this one, so they stay still
		renderer.Sequence.Name = animation.Name is { } name && renderer.Sequence.SequenceNames.Contains( name ) ? name : "rest";
		// shortcut: LOOP_PINGPONG plays as a plain loop, add the way back if an object needs it
		renderer.Sequence.Looping = state.Mode.StartsWith( "LOOP" ) && !state.IsIdle;
		renderer.PlaybackRate = backwards ? 0 : speed;
		if ( renderer.SceneModel.IsValid() ) renderer.Sequence.Time = state.RandomStart ? Game.Random.Float( renderer.Sequence.Duration ) : backwards ? renderer.Sequence.Duration : 0;
	}

	void FindBones()
	{
		var bones = renderer.Model?.Bones.AllBones;
		if ( bones is null ) return;

		var data = renderer.Model.GetData<BoneData>();
		var parents = (data?.Parents ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries ).Select( int.Parse ).ToArray();
		var meshes = (data?.Meshes ?? "").Split( '|', StringSplitOptions.RemoveEmptyEntries ).Select( x => x.Split( '=' ) ).Select( x => (Name: x[0], Bone: int.Parse( x[1] )) );
		var named = bones.Select( x => (x.Name, Bone: x.Index) ).Concat( meshes ).Where( x => x.Bone >= 0 && x.Bone < bones.Count ).ToArray();

		turret = state.Turret == "" ? null : bones.FirstOrDefault( x => x.IsNamed( state.Turret ) );
		onTurret = turret is null ? [] : bones.Where( x => IsUnder( x.Index, turret.Index, parents ) ).ToArray();
		flashes = state.MuzzleFlashes.SelectMany( flash => named
			.Where( x => x.Name.StartsWith( flash.Value, StringComparison.OrdinalIgnoreCase ) && x.Name[flash.Value.Length..].All( char.IsAsciiDigit ) )
			.Select( x => (flash.Key.ToUpperInvariant() switch { "PRIMARY" => 'A', "SECONDARY" => 'B', _ => 'C' }, bones[x.Bone]) ) ).Distinct().ToArray();
	}

	static bool IsUnder( int bone, int top, int[] parents )
	{
		while ( bone != top && bone >= 0 && bone < parents.Length ) bone = parents[bone];
		return bone == top;
	}

	/// <summary>Moves the model and sets the bones the rules control, every drawn frame.</summary>
	public void Show( Transform to, float turretAngle, int frame )
	{
		if ( state is not null && renderer.SceneModel.IsValid() ) SetBones( turretAngle, frame );
		if ( state?.Rises == true && unit.Construction >= 0 ) to.Position += Vector3.Down * unit.Template.Height * (1 - unit.Construction / 100);
		renderer.WorldTransform = to;
		if ( unit.IsUnpowered ) renderer.PlaybackRate = 0;
		else if ( darkness >= 1 ) renderer.PlaybackRate = backwards ? 0 : speed;
		if ( unit.IsUnpowered == (darkness >= 1) && darkness is 0 or 1 ) return;
		// shortcut: the original takes half off each color, this halves it
		darkness = Math.Clamp( darkness + (unit.IsUnpowered ? Time.Delta : -Time.Delta), 0, 1 );
		renderer.Tint = Color.Lerp( Color.White, new Color( 0.5f, 0.5f, 0.5f ), darkness );
	}

	void SetBones( float turretAngle, int frame )
	{
		// Walking keeps pace with the ground when the file says how far one round of it goes
		if ( animation.Distance > 0 && unit.Speed > 0 )
			renderer.PlaybackRate = renderer.Sequence.Duration * unit.Speed * IniFile.FramesPerSecond / animation.Distance;
		if ( backwards )
			renderer.Sequence.Time = MathF.Max( 0, renderer.Sequence.Time - Time.Delta * speed );

		// Bones are read in the world but set relative to the model, whatever SetBoneTransform's description says
		var model = renderer.WorldTransform;
		Transform Posed( BoneCollection.Bone bone ) => renderer.TryGetBoneTransformAnimation( bone, out var at ) ? model.ToLocal( at ) : bone.LocalTransform;

		var set = new Dictionary<BoneCollection.Bone, Transform>();
		if ( turret is not null )
		{
			var rest = Posed( turret );
			var turned = rest.WithRotation( rest.Rotation * Rotation.FromYaw( (turretAngle + state.TurretArtAngle).RadianToDegree() ) );
			foreach ( var bone in onTurret ) set[bone] = turned.ToWorld( rest.ToLocal( Posed( bone ) ) );
		}

		foreach ( var (slot, bone) in flashes )
		{
			var shown = unit.Guns.Any( x => x.Slot == slot && x.LastShotFrame >= 0 && frame - x.LastShotFrame < FlashFrames );
			if ( !shown ) set[bone] = (set.TryGetValue( bone, out var at ) ? at : Posed( bone )).WithScale( 0 );
		}

		renderer.ClearPhysicsBones();
		foreach ( var (bone, at) in set ) renderer.SetBoneTransform( bone, at );
	}
}

/// <summary>What the mount stores with a model about its bones.</summary>
[Sandbox.ModelEditor.GameData( "generals_bones" )]
public sealed class BoneData
{
	/// <summary>The bone each bone hangs from, or -1, separated by spaces.</summary>
	public string Parents { get; set; }

	/// <summary>Each mesh and its bone, as NAME=3, separated by |. Muzzle flashes are found by mesh.</summary>
	public string Meshes { get; set; }
}
