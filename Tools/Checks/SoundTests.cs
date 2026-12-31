using System; using System.IO; using System.Linq; using System.Text; using System.Collections.Generic; using GeneralsMount; using SGenerals.Data;
static class SoundTests
{
	public static void Run( BigArchives big )
	{
		string T( string p ) => Encoding.Latin1.GetString( big.Read( p ) );
		int ok = 0, packed = 0; var bad = new List<string>(); double jump = 0, step = 0; long jumps = 0, count = 0;
		foreach ( var p in big.Paths.Where( x => x.EndsWith( ".wav" ) ) )
		{
			var raw = big.Read( p );
			try
			{
				var w = new WavFile( raw ); ok++; if ( w.Samples.Length == 0 ) bad.Add( p + " empty" );
				if ( BitConverter.ToUInt16( raw, 20 ) != 17 ) continue;
				packed++; int block = BitConverter.ToUInt16( raw, 32 ), per = 1 + (block - 4 * w.Channels) * 2 / w.Channels; var f = w.Samples.Length / 2 / w.Channels;
				short S( int i ) => BitConverter.ToInt16( w.Samples, i * 2 * w.Channels );
				for ( var i = per; i < f; i += per ) { jump += Math.Abs( S( i ) - S( i - 1 ) ); jumps++; }
				for ( var i = 1; i < f; i++ ) { if ( i % per == 0 ) continue; step += Math.Abs( S( i ) - S( i - 1 ) ); count++; }
			}
			catch ( Exception e ) { bad.Add( $"{p} {e.Message}" ); }
		}
		Console.WriteLine( $"wav read {ok}, packed {packed}, mean change across blocks {jump / jumps:0.0}, inside {step / count:0.0}; bad {bad.Count}: {string.Join( "; ", bad.Take( 8 ) )}" );
		var ev = AudioEvent.ReadAll( new[] { "data/ini/default/soundeffects.ini", "data/ini/soundeffects.ini", "data/ini/voice.ini" }.Select( T ) );
		var names = big.Paths.Where( x => x.StartsWith( "data/audio/sounds/" ) ).Select( Path.GetFileNameWithoutExtension ).ToHashSet();
		var missing = ev.Values.SelectMany( e => e.Sounds.Where( x => !names.Contains( x ) ).Select( x => $"{e.Name}>{x}" ) ).ToArray();
		Console.WriteLine( $"events {ev.Count}; files named {ev.Values.Sum( x => x.Sounds.Length )}, missing {missing.Length}: {string.Join( ", ", missing.Take( 8 ) )}; odd priority {ev.Values.Count( x => x.Priority < 0 )}; control {string.Join( ",", ev.Values.SelectMany( x => x.Control ).GroupBy( x => x ).Select( x => $"{x.Key}={x.Count()}" ) )}" );
		var fx = AudioEvent.ReadEffects( T( "data/ini/fxlist.ini" ) );
		Console.WriteLine( $"effects {fx.Count}, with sound {fx.Values.Count( x => x.Length > 0 )}, unknown sounds {string.Join( ",", fx.Values.SelectMany( x => x ).Where( x => !ev.ContainsKey( x ) ).Distinct().Take( 8 ) )}" );
		var weapons = IniFile.Read( T( "data/ini/weapon.ini" ) ).Select( x => new WeaponTemplate( x ) ).ToArray();
		Console.WriteLine( $"weapons with fire sound {weapons.Count( x => x.FireSound is not null )}, unknown {string.Join( ",", weapons.Select( x => x.FireSound ).Where( x => x is not null && !ev.ContainsKey( x ) ).Distinct() )}; detonation unknown {string.Join( ",", weapons.Select( x => x.DetonationFX ).Where( x => x is not null && !fx.ContainsKey( x ) ).Distinct() )}" );
		var objects = ObjectTemplate.ReadAll( new[] { T( "data/ini/default/object.ini" ) }.Concat( big.Paths.Where( x => x.StartsWith( "data/ini/object/" ) && x.EndsWith( ".ini" ) ).Order( StringComparer.Ordinal ).Select( T ) ) );
		Console.WriteLine( $"object sounds {objects.Values.Sum( x => x.Sounds.Count )}, unknown {string.Join( ",", objects.Values.SelectMany( x => x.Sounds.Values ).Where( x => !ev.ContainsKey( x ) ).Distinct( StringComparer.OrdinalIgnoreCase ).Take( 12 ) )}; deaths {objects.Values.Sum( x => x.Deaths.Count )}" );
		foreach ( var n in new[] { "AmericaTankCrusader", "ChinaTankBattleMaster", "AmericaInfantryRanger", "ChinaInfantryRedguard" } )
			foreach ( var type in new[] { "NORMAL", "BURNED" } )
			{
				var d = Death.Pick( objects[n].Deaths, type, new Random( 1 ) );
				Console.WriteLine( $"{n} {type}: {string.Join( " | ", d.Select( x => $"{x.Delay}f {string.Join( " ", x.Phases.Select( y => $"{y.When}:{string.Join( ",", y.Effects.Select( z => $"{z}[{string.Join( ",", fx.GetValueOrDefault( z ) ?? ["?"] )}]" ) )}" ) )}" ) )}" );
				if ( d.Count( x => x.IsSlow ) != 1 ) throw new Exception( "expected one slow death" );
			}
		var last = -1; var rng = new Random( 2 ); var e0 = ev["CrusaderTankWeapon"]; for ( var i = 0; i < 500; i++ ) { var nx = e0.Next( last, rng ); if ( nx == last ) throw new Exception( "repeated a sound" ); last = nx; }
		if ( !e0.HeardBy( false ) || ev["RangerVoiceSelect"].HeardBy( false ) || !ev["RangerVoiceSelect"].HeardBy( true ) || e0.Volume != 0.9f || e0.Limit != 2 || e0.MinRange != 175 ) throw new Exception( "event read wrong" );
		Console.WriteLine( "sound checks done" );
	}
}