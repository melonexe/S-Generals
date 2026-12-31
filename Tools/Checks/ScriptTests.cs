using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text; using GeneralsMount; using SGenerals.Data;
static class ScriptTests {
  static void Check( bool ok, string what ) { if ( !ok ) throw new Exception( "failed: " + what ); }
  public static void Run( string root, BigArchives big ) {
    var file = new ScriptFile( File.ReadAllBytes( Path.Combine( root, "Data", "Scripts", "SkirmishScripts.scb" ) ) ); var china = file.Players["SkirmishChina"]; var all = china.Scripts.Concat( china.Groups.SelectMany( x => x.Scripts ) ).ToArray();
    Check( file.Players.Count == 14 && all.Length == 316 && china.Teams.Count == 116 && china.Groups.Count == 29 + 2, $"china's scripts {file.Players.Count} {all.Length} {china.Teams.Count} {china.Groups.Count}" );
    Check( all.SelectMany( x => x.Conditions.SelectMany( y => y ).Concat( x.Actions ).Concat( x.Otherwise ) ).All( x => x.Name != "" && !x.Name.StartsWith( "STEP_" ) ), "steps have names" );
    var square = new MapFile.Area( "x", [(0, 0), (100, 0), (100, 100), (0, 100)] ); Check( square.Contains( 50, 50 ) && !square.Contains( 150, 50 ) && !square.Contains( 50, -1 ) && square.Center == (50, 50), "square area" );
    foreach ( var path in big.Paths.Where( x => x.EndsWith( ".map" ) ) ) { var m = new MapFile( big.Read( path ) ); if ( path.Contains( "alpine assault/" ) ) { Console.WriteLine( $"alpine areas: {string.Join( ", ", m.Areas.Select( x => $"{x.Name} at {x.Center} r {x.Radius:0}" ) )}" );
      Console.WriteLine( "paths: " + string.Join( "; ", m.Waypoints.SelectMany( x => x.Paths.Where( p => p != "" ).Select( p => (p, x) ) ).GroupBy( x => x.p ).Select( x => $"{x.Key} {x.Count()} points, {x.Sum( y => y.x.Next.Count )} links" ) ) );
      foreach ( var n in new[] { "InnerPerimeter1", "InnerPerimeter2", "OuterPerimeter1", "OuterPerimeter2" } ) Check( m.Areas.Any( x => x.Name == n ), n ); var home = m.Objects.First( x => (x.Properties.GetValueOrDefault( "waypointName" ) as string) == "Player_2_Start" ); Check( m.Areas.First( x => x.Name == "InnerPerimeter2" ).Contains( home.X, home.Y ), "start 2 is in its own area" ); } }
    var ai = AiRules.Read( Encoding.Latin1.GetString( big.Read( "data/ini/default/aidata.ini" ) ) ); var side = ai.Sides["China"]; Check( side.Defense == "ChinaGattlingCannon" && side.Buildings[0] is { Rebuilds: -1, IsAutomatic: true } && !side.Buildings[1].IsAutomatic && ai.GuardChase == 300 && ai.SafeDistance == 300, "ai settings" );
    Console.WriteLine( "script checks done" ); } }
