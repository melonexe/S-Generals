/*
**	Copyright 2025 Electronic Arts Inc.
**	Modified 2026: ported to C# for s&box from Scripts.cpp and SidesList.cpp.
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
using System.IO;
using System.Linq;

namespace SGenerals.Data;

/// <summary>Scripts and the teams they use, for each player a file knows. The skirmish file has one player for each side the computer can play.</summary>
public sealed class ScriptFile
{
	/// <summary>Which of the three values counts depends on what the parameter is for.</summary>
	public readonly record struct Parameter( int Type, int Integer, float Real, string Text );
	/// <summary>A condition or an action, by the original's name for it, such as TEAM_HUNT.</summary>
	public sealed record Step( string Name, Parameter[] Parameters );
	/// <summary>True when every condition of any one row is. Delay is in seconds.</summary>
	public sealed record Script( string Name, bool IsActive, bool IsOneShot, bool[] Difficulties, bool IsSubroutine, int Delay, List<Step[]> Conditions, List<Step> Actions, List<Step> Otherwise );
	public sealed record Group( string Name, bool IsActive, bool IsSubroutine, List<Script> Scripts );
	/// <summary>Scripts are those that aren't in a group.</summary>
	public sealed record Player( string Name, List<Script> Scripts, List<Group> Groups, List<Dictionary<string, object>> Teams );

	public readonly Dictionary<string, Player> Players = new();

	public ScriptFile( byte[] file )
	{
		var read = new ChunkReader( file );
		List<Player> lists = new();
		List<string> names = new();
		List<Dictionary<string, object>> teams = new();
		foreach ( var (name, version, end) in read.Chunks() )
		{
			switch ( name )
			{
				case "PlayerScriptsList":
					foreach ( var list in read.Chunks( end ) ) if ( list.Name == "ScriptList" ) lists.Add( ReadList( read, list.End ) );
					break;
				case "ScriptsPlayers":
					var hasProperties = version >= 2 && read.Int() != 0;
					for ( var left = read.Int(); left > 0; left-- )
					{
						names.Add( read.Text() );
						if ( hasProperties ) read.Properties();
					}
					break;
				case "ScriptTeams":
					while ( read.IsBefore( end ) ) teams.Add( read.Properties() );
					break;
			}
		}
		foreach ( var (list, name) in lists.Zip( names ) ) Players[name] = list with { Name = name, Teams = teams.Where( x => (string)x.GetValueOrDefault( "teamOwner", "" ) == name ).ToList() };
	}

	static Player ReadList( ChunkReader read, int end )
	{
		var player = new Player( "", new(), new(), new() );
		foreach ( var (name, version, next) in read.Chunks( end ) )
		{
			if ( name == "Script" ) player.Scripts.Add( ReadScript( read, version, next ) );
			else if ( name == "ScriptGroup" )
			{
				var group = new Group( read.Text(), read.Flag(), version >= 2 && read.Flag(), new() );
				foreach ( var script in read.Chunks( next ) ) if ( script.Name == "Script" ) group.Scripts.Add( ReadScript( read, script.Version, script.End ) );
				player.Groups.Add( group );
			}
		}
		return player;
	}

	static Script ReadScript( ChunkReader read, int version, int end )
	{
		var name = read.Text();
		// Three comments
		for ( var i = 0; i < 3; i++ ) read.Text();
		var script = new Script( name, read.Flag(), read.Flag(), [read.Flag(), read.Flag(), read.Flag()], read.Flag(), version >= 2 ? read.Int() : 0, new(), new(), new() );
		foreach ( var part in read.Chunks( end ) )
		{
			switch ( part.Name )
			{
				case "OrCondition":
					var row = new List<Step>();
					foreach ( var condition in read.Chunks( part.End ) ) row.Add( ReadStep( read, condition.Version >= 4 ) );
					script.Conditions.Add( row.ToArray() );
					break;
				case "ScriptAction": script.Actions.Add( ReadStep( read, part.Version >= 2 ) ); break;
				case "ScriptActionFalse": script.Otherwise.Add( ReadStep( read, part.Version >= 2 ) ); break;
			}
		}
		return script;
	}

	/// <summary>Older files only number their steps, which the original maps by its own list. The skirmish scripts have names.</summary>
	static Step ReadStep( ChunkReader read, bool hasName )
	{
		var type = read.Int();
		var name = hasName ? read.Key() : $"STEP_{type}";
		var parameters = new Parameter[Math.Clamp( read.Int(), 0, 12 )];
		for ( var i = 0; i < parameters.Length; i++ )
		{
			const int place = 16;
			var kind = read.Int();
			if ( kind != place )
			{
				parameters[i] = new( kind, read.Int(), read.Real(), read.Text() );
				continue;
			}
			read.Take( 12 );
			parameters[i] = new( kind, 0, 0, "" );
		}
		return new( name, parameters );
	}
}
