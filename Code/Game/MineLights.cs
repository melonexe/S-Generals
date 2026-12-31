/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from ParticleSys.cpp and W3DModelDraw.cpp.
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

/// <summary>Shows a patch of mines, which the original draws only as lights that blink at the points of an empty model.</summary>
sealed class MineLights
{
	public readonly GameObject Object;
	readonly List<(SpriteRenderer Sprite, BlinkEffect Effect, float Start, float Luck)> lights = new();

	public MineLights( Mine mine, GameFiles files, GameObject parent, Vector3 position, Rotation rotation, int frame )
	{
		Object = new GameObject( parent, true, mine.Template.Name ) { WorldPosition = position, WorldRotation = rotation, LocalScale = mine.Template.Scale };
		var state = mine.Template.StateFor( [] );
		var bones = files.ModelOf( state?.Model )?.Bones.AllBones ?? [];
		foreach ( var (bone, name) in state?.Particles ?? [] )
		{
			if ( bones.FirstOrDefault( x => x.IsNamed( bone ) ) is not { } at || !files.Particles.TryGetValue( name, out var effect ) || files.WholePicture( effect.Texture ) is not { } picture ) continue;
			var sprite = new GameObject( Object, true, bone ) { LocalPosition = at.LocalTransform.Position }.AddComponent<SpriteRenderer>();
			(sprite.Sprite, sprite.Additive, sprite.Lighting, sprite.Shadows, sprite.Enabled) = (Sprite.FromTexture( picture ), true, false, false, false);
			lights.Add( (sprite, effect, frame + Game.Random.Float( effect.MostDelay ), Game.Random.Float()) );
		}
	}

	public void Show( bool isShown, float frame )
	{
		Object.Enabled = isShown;
		if ( !isShown ) return;
		foreach ( var (sprite, effect, start, luck) in lights )
		{
			var age = frame < start ? float.MaxValue : (frame - start) % effect.Every;
			sprite.Enabled = age < effect.Life;
			if ( !sprite.Enabled ) continue;
			var (r, g, b) = effect.ColorAt( age );
			(sprite.Size, sprite.Color) = (effect.SizeAt( age, luck ), new Color( r, g, b ));
		}
	}
}
