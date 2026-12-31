/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from GameAudio.cpp, GameSounds.cpp and MilesAudioManager.cpp.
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

/// <summary>Plays the original's sounds by its rules for who hears what, how far and how many at once.</summary>
sealed class BattleSounds( GameFiles files, AudioListener ear )
{
	// From the original's audiosettings.ini
	const float BaseVolume = 0.8f, FlatVolume = 0.9f, ZoomShare = 0.2f, ZoomNear = 130, ZoomFar = 425, EarHeight = 50, EarShare = 0.333f;
	const float GlobalMinRange = 5000, GlobalMaxRange = 500000;
	const int WorldChannels = 25, FlatChannels = 4;

	readonly record struct Playing( AudioEvent Event, SoundHandle Handle, Unit Speaker, bool InWorld );

	/// <summary>Oldest first.</summary>
	readonly List<Playing> playing = new();
	readonly Dictionary<string, int> lastFile = new();
	float zoomVolume = 1;

	/// <summary>Listens from just above the ground the camera looks at, so what's on screen is what's heard.</summary>
	public void Listen( Vector3 ground, Vector3 camera )
	{
		var up = camera - ground;
		ear.WorldPosition = ground + up * (up.z <= EarHeight ? EarShare : MathF.Min( EarShare, EarHeight / up.z ));
		zoomVolume = 1 - ZoomShare * Math.Clamp( (camera.Distance( ear.WorldPosition ) - ZoomNear) / (ZoomFar - ZoomNear), 0, 1 );
	}

	public void PlayEffect( string effect, int team, Vector3 position, float delay = 0 )
	{
		foreach ( var sound in files.Effects.GetValueOrDefault( effect ?? "" ) ?? [] ) Play( sound, team, position, delay: delay );
	}

	/// <summary>Plays one of a unit's own sounds, such as VoiceMove.</summary>
	public void PlayOwn( Unit unit, string sound, Vector3 position ) => Play( unit.Template.Sounds.GetValueOrDefault( sound ), unit.Team, position, unit );

	public void Play( string name, int team, Vector3 position, Unit speaker = null, float delay = 0 )
	{
		if ( !files.Sounds.TryGetValue( name ?? "", out var sound ) || sound.Sounds.Length == 0 || !sound.HeardBy( team == BattleGame.Player ) ) return;

		playing.RemoveAll( x => !x.Handle.IsValid() || x.Handle.IsStopped || x.Handle.Finished );
		var inWorld = sound.Is( "WORLD" );
		var isGlobal = sound.Is( "GLOBAL" );
		if ( inWorld && !isGlobal && sound.Priority < 4 && position.Distance( ear.WorldPosition ) >= sound.MaxRange ) return;
		if ( !MakeRoom( sound, speaker, inWorld ) ) return;

		var pick = sound.Next( lastFile.GetValueOrDefault( sound.Name, -1 ), Random.Shared );
		lastFile[sound.Name] = pick;
		if ( files.SoundFile( sound.Sounds[pick] ) is not { } file ) return;

		var volume = sound.Volume * Game.Random.Float( 1 + sound.VolumeShift, 1 ) * BaseVolume * (inWorld ? zoomVolume : FlatVolume);
		var handle = Sound.PlayFile( file, volume, Game.Random.Float( sound.MinPitch, sound.MaxPitch ), delay + Game.Random.Float( sound.MinDelay, sound.MaxDelay ) );
		if ( !handle.IsValid() ) return;

		(handle.OcclusionEnabled, handle.ReverbEnabled, handle.AirAbsorption, handle.DopplerScale) = (false, false, false, 0);
		(handle.ListenLocal, handle.DistanceAttenuation, handle.SpacialBlend) = (!inWorld, inWorld, inWorld ? 1 : 0);
		if ( inWorld )
		{
			handle.Position = position;
			(handle.MinDistance, handle.Distance) = isGlobal ? (GlobalMinRange, GlobalMaxRange) : (sound.MinRange, sound.MaxRange);
		}
		playing.Add( new Playing( sound, handle, speaker, inWorld ) );
	}

	/// <summary>False when too much is playing already. May stop an older or less important sound.</summary>
	bool MakeRoom( AudioEvent sound, Unit speaker, bool inWorld )
	{
		// A unit says one thing at a time
		if ( sound.Is( "VOICE" ) && speaker is not null && !sound.Interrupts && playing.Any( x => x.Speaker == speaker && x.Event.Is( "VOICE" ) ) ) return false;

		var same = playing.Where( x => x.Event.Name == sound.Name && x.InWorld == inWorld ).ToArray();
		if ( sound.Limit > 0 && same.Length >= sound.Limit )
		{
			if ( !sound.Interrupts ) return false;
			Stop( same[0] );
			return true;
		}

		var channel = playing.Where( x => x.InWorld == inWorld ).ToArray();
		if ( channel.Length < (inWorld ? WorldChannels : FlatChannels) ) return true;
		var least = channel.MinBy( x => x.Event.Priority );
		if ( least.Event.Priority >= sound.Priority ) return false;
		Stop( least );
		return true;
	}

	void Stop( Playing sound )
	{
		sound.Handle.Stop();
		playing.Remove( sound );
	}
}