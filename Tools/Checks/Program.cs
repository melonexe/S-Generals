using System.Collections.Generic; using System; using System.IO; using System.Linq; using System.Text; using GeneralsMount; using SGenerals.Data;
var root = args[0];
var big = new BigArchives( Directory.GetFiles( root, "*.big", SearchOption.AllDirectories ).Select( x => Path.GetRelativePath( root, x ) ), x => File.OpenRead( Path.Combine( root, x ) ) );
SoundTests.Run( big ); ScriptTests.Run( root, big );
Console.WriteLine( "default files: " + string.Join( ", ", big.Paths.Where( x => x.StartsWith( "data/ini/default/" ) ) ) );
IniFile.Block[] Load( string n ) => IniFile.Read( Encoding.Latin1.GetString( big.Read( $"data/ini/{n}.ini" ) ) ).ToArray();
var w = Load( "weapon" ); var a = Load( "armor" ); var l = Load( "locomotor" );
foreach ( var (n, b) in new[] { ("weapon", w), ("armor", a), ("locomotor", l) } ) Console.WriteLine( $"{n}: {b.Length} blocks, types {string.Join( "/", b.Select( x => x.Type ).Distinct() )}, distinct names {b.Select( x => x.Name ).Distinct().Count()}" );
var weapons = w.Select( x => new WeaponTemplate( x ) ).ToArray(); var armors = a.ToDictionary( x => x.Name, x => new ArmorTemplate( x ) ); var locos = l.Select( x => new LocomotorTemplate( x ) ).ToArray();
Console.WriteLine( $"weapons without range {weapons.Count( x => x.AttackRange <= 0 )}, locomotors without speed {locos.Count( x => x.Speed <= 0 )}, random delays {weapons.Count( x => x.MinShotDelay != x.MaxShotDelay )}" );
void Check( bool ok, string what ) { if ( !ok ) throw new Exception( "failed: " + what ); }
var t = new WeaponTemplate( IniFile.Read( "Weapon X ; note\r\n DelayBetweenShots = Min:100 Max:201\r\n WeaponSpeed = 300\r\n AntiGround = No\r\nEnd\r\n" ).Single() );
Check( t.MinShotDelay == 3 && t.MaxShotDelay == 7 && t.Speed == 10 && !t.AntiGround, "weapon units" );
var ar = new ArmorTemplate( IniFile.Read( "Armor X\n Armor = CANNON 25%\n Armor = Default 50%\n Armor = FLAME 10%\nEND" ).Single() );
Check( ar.Adjust( "CANNON", 100 ) == 50 && ar.Adjust( "FLAME", 100 ) == 10 && ar.Adjust( "UNRESISTABLE", 100 ) == 100, "armour" );
Console.WriteLine( "checks passed" );

// ---- objects and maps
string Read( string p ) => Encoding.Latin1.GetString( big.Read( p ) );
var objectFiles = new[] { "data/ini/default/object.ini" }.Concat( big.Paths.Where( x => x == "data/ini/object.ini" ) ).Concat( big.Paths.Where( x => x.StartsWith( "data/ini/object/" ) && x.EndsWith( ".ini" ) ).OrderBy( x => x, StringComparer.Ordinal ) ).ToArray();
var objects = ObjectTemplate.ReadAll( objectFiles.Select( Read ) );
var weaponNames = weapons.Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase ); var locoNames = locos.Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase ); var armorNames = armors.Keys.ToHashSet( StringComparer.OrdinalIgnoreCase );
var badW = objects.Values.SelectMany( o => o.WeaponSets.SelectMany( s => s.Values.Values ) ).Where( n => !n.Equals( "None", StringComparison.OrdinalIgnoreCase ) && !weaponNames.Contains( n ) ).Distinct().ToArray();
var badL = objects.Values.SelectMany( o => o.Locomotors.Values.SelectMany( x => x ) ).Where( n => !n.Equals( "None", StringComparison.OrdinalIgnoreCase ) && !locoNames.Contains( n ) ).Distinct().ToArray();
var badA = objects.Values.SelectMany( o => o.ArmorSets.SelectMany( s => s.Values.Values ) ).Where( n => !n.Equals( "None", StringComparison.OrdinalIgnoreCase ) && !armorNames.Contains( n ) ).Distinct().ToArray();
var badM = objects.Values.Where( o => o.Model != "" && !big.Contains( $"art/w3d/{o.Model.ToLowerInvariant()}.w3d" ) ).ToArray();
Console.WriteLine( $"objects {objects.Count}; unknown weapons {string.Join( ",", badW )}; locomotors {string.Join( ",", badL )}; armours {string.Join( ",", badA )}; no model {objects.Values.Count( o => o.Model == "" )}; model file missing {badM.Length}: {string.Join( ",", badM.Take( 8 ).Select( o => o.Name + ">" + o.Model ) )}" );
foreach ( var n in new[] { "AmericaTankCrusader", "AmericaInfantryRanger", "ChinaTankBattleMaster", "GLAInfantryRebel" } ) { var o = objects[n]; Console.WriteLine( $"{n}: side {o.Side} hp {o.MaxHealth} model {o.Model} weapon {o.WeaponIn( "PRIMARY" )} armour {o.Armor} loco {string.Join( "/", o.Locomotors.GetValueOrDefault( "SET_NORMAL" ) ?? [] )} turret {o.HasTurret} {o.TurretTurnRate:0.000} radius {o.MajorRadius} sets {o.WeaponSets.Count}" ); }
var terrain = IniFile.Read( Read( "data/ini/default/terrain.ini" ) ).Concat( big.Contains( "data/ini/terrain.ini" ) ? IniFile.Read( Read( "data/ini/terrain.ini" ) ) : [] ).GroupBy( x => x.Name ).ToDictionary( x => x.Key, x => x.Last().Fields.FirstOrDefault( f => f.Name == "Texture" ).Values?[0] ?? "" );
int ok = 0, objs = 0, unknown = 0, badTile = 0, cells = 0, wrongSize = 0, sets = 0; var noTex = new HashSet<string>(); var fails = new System.Collections.Generic.List<string>(); var unk = new System.Collections.Generic.Dictionary<string, int>();
foreach ( var m in big.Paths.Where( x => x.EndsWith( ".map" ) ) ) {
  try { var map = new MapFile( big.Read( m ) ); ok++;
    foreach ( var o in map.Objects.Where( o => (o.Flags & 0xfe) == 0 && !o.Properties.ContainsKey( "waypointID" ) ) ) { objs++; if ( !objects.ContainsKey( o.Name.Split( '/' )[^1] ) ) { unknown++; unk[o.Name] = unk.GetValueOrDefault( o.Name ) + 1; } }
    for ( var y = 0; y < map.Height - 1; y++ ) for ( var x = 0; x < map.Width - 1; x++ ) { cells++; var tile = map.Tiles[y * map.Width + x] >> 2; if ( !map.TileSets.Any( s => tile >= s.FirstTile && tile < s.FirstTile + s.Count ) ) badTile++; }
    foreach ( var s in map.TileSets ) { sets++; if ( !terrain.TryGetValue( s.Name, out var f ) || !big.Contains( "art/terrain/" + f.ToLowerInvariant() ) ) noTex.Add( s.Name ); else { var h = big.Read( "art/terrain/" + f.ToLowerInvariant() ); var iw = h[12] | h[13] << 8; if ( iw != s.Width * 64 || s.Count != s.Width * s.Width ) wrongSize++; } }
    if ( m.Contains( "alpine assault" ) ) Console.WriteLine( $"alpine: {map.Width}x{map.Height} border {map.Border} sets {string.Join( ",", map.TileSets.Select( s => $"{s.Name}:{s.Width}" ) )} objects {map.Objects.Count} cliffs {map.Cliffs.Count( c => c )} heights {map.Heights.Min()}..{map.Heights.Max()} starts {string.Join( " ", map.Objects.Where( o => o.Properties.GetValueOrDefault( "waypointName" ) is string s && s.StartsWith( "Player_" ) ).Select( o => $"{o.X:0},{o.Y:0}" ) )}" );
  } catch ( Exception e ) { fails.Add( m + ": " + e.Message ); } }
Console.WriteLine( $"maps read {ok}, failed {fails.Count} {string.Join( " | ", fails.Take( 5 ) )}; objects {objs}, unknown {unknown} ({string.Join( ",", unk.OrderByDescending( x => x.Value ).Take( 6 ).Select( x => $"{x.Key}={x.Value}" ) )}); cells {cells}, bad tile {badTile}; sets {sets}, size differs {wrongSize}, no texture {string.Join( ",", noTex )}" );
Check( ok > 0 && fails.Count == 0, "maps" );
Console.WriteLine( "object and map checks done" );

// ---- battle
{
  Console.WriteLine( $"ground locomotors without acceleration {string.Join( ",", locos.Where( l => l.Acceleration <= 0 ).Select( l => l.Name ).Take( 6 ) )}; without turn rate {string.Join( ",", locos.Where( l => l.TurnRate <= 0 ).Select( l => l.Name ).Take( 6 ) )}" );
  var wd = weapons.ToDictionary( x => x.Name, StringComparer.OrdinalIgnoreCase ); var ad = new Dictionary<string, ArmorTemplate>( armors, StringComparer.OrdinalIgnoreCase ); var ld = locos.ToDictionary( x => x.Name, StringComparer.OrdinalIgnoreCase );
  var hs = new byte[80 * 80]; for ( var y = 0; y < 80; y++ ) for ( var x = 0; x < 80; x++ ) if ( x == 40 && y < 60 ) hs[y * 80 + x] = 100; // a ridge with a gap at the top
  var flat = new MapFile( 80, 80, hs );
  SGenerals.Logic.Battle New( MapFile m ) => new( m, wd, ad, ld ); InterfaceTests.Run( big, objects ); UpgradeTests.Run( big, objects, wd, ad, ld ); BaseTests.Run( big, objects, wd, ad, ld ); OpponentTests.Run( root, big, objects, wd, ad, ld );
  var b = New( flat ); var t1 = b.Add( objects["AmericaTankCrusader"], 1, new( 205, 105 ) ); b.Move( t1, new( 605, 105 ) );
  int f = 0; float minY = 0; var crossed = false; while ( t1.Path.Count > 0 && f++ < 6000 ) { b.Step(); minY = Math.Max( minY, t1.Position.Y ); if ( !b.Paths.IsOpen( t1.Position ) ) crossed = true; }
  Console.WriteLine( $"tank went round the ridge in {f} frames, top y {minY:0}, ended {t1.Position.X:0},{t1.Position.Y:0}, on a cliff {crossed}" );
  Check( System.Numerics.Vector2.Distance( t1.Position, new( 605, 105 ) ) < 15 && minY > 580 && !crossed, "path round ridge" );
  // straight-line time matches the unit's listed speed
  b = New( new MapFile( 200, 40, new byte[200 * 40] ) ); t1 = b.Add( objects["AmericaTankCrusader"], 1, new( 105, 205 ) ); b.Move( t1, new( 1505, 205 ) ); f = 0; while ( t1.Path.Count > 0 && f++ < 6000 ) b.Step();
  var ideal = 1400 / t1.Locomotor.Speed; Console.WriteLine( $"1400 units in {f} frames, at full speed {ideal:0}" ); Check( f >= ideal && f < ideal * 1.15f, "speed" );
  // everyone gets to a spot behind them, wheels swing wide, treads turn where they are, and hurt units slow down
  (int Frames, float Aside, float Backwards) Trip( string name, System.Numerics.Vector2 way, float health = 1 ) {
    var q = New( new MapFile( 200, 80, new byte[200 * 80] ) ); var from = new System.Numerics.Vector2( 1005, 405 ); var u = q.Add( objects[name], 1, from ); u.Health *= health; q.Move( u, from + way );
    int n = 0; float aside = 0, back = 0; while ( (u.Path.Count > 0 || u.Speed > 0) && n++ < 3000 ) { var was = u.Position; q.Step(); aside = Math.Max( aside, Math.Abs( u.Position.Y - 405 ) ); back += Math.Max( 0, -System.Numerics.Vector2.Dot( u.Position - was, u.Facing ) ); }
    var arrived = n; for ( var i = 0; i < 60; i++ ) q.Step(); Check( arrived < 3000 && System.Numerics.Vector2.Distance( u.Position, from + way ) < 0.5f, $"{name} gets to {way} at {health}, is {System.Numerics.Vector2.Distance( u.Position, from + way ):0.0} off after {arrived}" ); return (arrived, aside, back); }
  foreach ( var name in new[] { "ChinaVehicleSupplyTruck", "ChinaVehicleDozer", "ChinaTankBattleMaster", "ChinaTankGattling", "ChinaTankOverlord", "ChinaVehicleTroopCrawler", "ChinaInfantryRedguard" } ) {
    var lo = ld[objects[name].Locomotors["SET_NORMAL"][0]]; var ahead = Trip( name, new( 600, 0 ) ); var behind = Trip( name, new( -300, 0 ) ); var near = Trip( name, new( -40, 0 ) ); var hurt = Trip( name, new( 600, 0 ), 0.3f );
    Console.WriteLine( $"{name} {lo.Appearance}{(lo.CanReverse ? " can reverse" : "")}: ahead {ahead.Frames} frames, at full speed {600 / lo.Speed:0}, hurt {hurt.Frames}, at full speed {600 / lo.SpeedDamaged:0}; behind {behind.Frames}, {behind.Aside:0.0} aside, {behind.Backwards:0} backwards; just behind {near.Frames}, {near.Backwards:0} backwards" );
    Check( ahead.Frames < 600 / lo.Speed * 1.3f && hurt.Frames >= 600 / lo.SpeedDamaged * 0.9f && hurt.Frames < 600 / lo.SpeedDamaged * 1.3f, name + " speed" );
    Check( lo.Appearance != "FOUR_WHEELS" || behind.Aside > 5, name + " swings wide" ); Check( !lo.CanReverse || near.Backwards > 10, name + " backs up" ); }
  // one tank kills another in the number of shots its damage and armour give
  b = New( new MapFile( 200, 40, new byte[200 * 40] ) ); t1 = b.Add( objects["AmericaTankCrusader"], 1, new( 105, 205 ) ); var v = b.Add( objects["ChinaTankBattleMaster"], 0, new( 605, 205 ) );
  int shots = 0; b.Fired += ( _, _, _ ) => shots++; b.Attack( t1, v ); f = 0; while ( v.Alive && f++ < 6000 ) b.Step();
  var gun = t1.Guns[0].Template; var expect = (int)Math.Ceiling( v.Template.MaxHealth / v.Armor.Adjust( gun.DamageType, gun.PrimaryDamage ) );
  Console.WriteLine( $"kill took {shots} shots, expected {expect}, {f} frames, stopped at x {t1.Position.X:0} (range {gun.AttackRange})" ); Check( !v.Alive && shots >= expect && shots <= expect + 1 && t1.Position.X < 605 - gun.AttackRange + 40, "kill" );
  // two sides with a building between them, run to the end twice with the same result
  string Run() { var q = New( flat ); foreach ( var i in Enumerable.Range( 0, 8 ) ) { q.Add( objects["AmericaTankCrusader"], 1, new( 100 + i * 5, 650 + i * 12 ) ); q.Add( objects["GLAInfantryRebel"], 2, new( 600, 650 + i * 12 ), MathF.PI ); } foreach ( var u in q.Units.Where( u => u.Team == 1 ) ) q.Attack( u, q.Units.First( e => e.Team == 2 ) ); for ( var i = 0; i < 3000; i++ ) q.Step(); return string.Join( " ", q.Units.Select( u => $"{u.Id}:{u.Team}:{u.Health:0.0}:{u.Position.X:0.00}" ) ); }
  var sw = System.Diagnostics.Stopwatch.StartNew(); var r1 = Run(); Console.WriteLine( $"8v8 left: {r1} in {sw.ElapsedMilliseconds}ms" ); Check( r1 == Run(), "same result twice" );
  var real = new MapFile( big.Read( "maps/alpine assault/alpine assault.map" ) ); b = New( real ); t1 = b.Add( objects["AmericaTankCrusader"], 1, new( 1063, 428 ) ); sw.Restart(); b.Move( t1, new( 1363, 1966 ) ); Console.WriteLine( $"alpine base to base: {t1.Path.Count} points in {sw.ElapsedMilliseconds}ms, ends {t1.Path.LastOrDefault()}" ); Check( t1.Path.Count > 0 && System.Numerics.Vector2.Distance( t1.Path[^1], new( 1363, 1966 ) ) < 20, "alpine path" );
  f = 0; while ( t1.Path.Count > 0 && f++ < 20000 ) b.Step(); Console.WriteLine( $"drove it in {f} frames, at {t1.Position}" ); Check( f < 20000, "alpine drive" );
  Console.WriteLine( "battle checks done" );
}

{ // do stored cliff flags line up with the steep cells?
  foreach ( var n in new[] { "alpine assault", "tournament desert", "tournament island" } ) {
    var map = new MapFile( big.Read( $"maps/{n}/{n}.map" ) ); int both = 0, flagOnly = 0, steepOnly = 0, inside = 0, insideCells = 0;
    for ( var y = 0; y < map.Height - 1; y++ ) for ( var x = 0; x < map.Width - 1; x++ ) { var h = new[] { map.HeightAt( x, y ), map.HeightAt( x + 1, y ), map.HeightAt( x, y + 1 ), map.HeightAt( x + 1, y + 1 ) }; var st = h.Max() - h.Min() > 9.8f; var c = map.Cliffs[y * map.Width + x]; if ( c && st ) both++; else if ( c ) flagOnly++; else if ( st ) steepOnly++;
      if ( x >= map.Border && y >= map.Border && x < map.Width - map.Border && y < map.Height - map.Border ) { insideCells++; if ( c ) inside++; } }
    Console.WriteLine( $"{n}: flagged and steep {both}, flagged only {flagOnly}, steep only {steepOnly}; playable cells {insideCells}, cliffs in them {inside}" ); } }

{ int slash = 0, total = 0, whole = 0; float lo = 1e9f, hi = -1e9f; foreach ( var m in big.Paths.Where( x => x.EndsWith( ".map" ) ) ) foreach ( var o in new MapFile( big.Read( m ) ).Objects ) { total++; if ( o.Name.Contains( '/' ) ) slash++; if ( objects.ContainsKey( o.Name ) ) whole++; lo = Math.Min( lo, o.Angle ); hi = Math.Max( hi, o.Angle ); } Console.WriteLine( $"names with a slash {slash} of {total}, found as written {whole}; angles {lo}..{hi}" ); }


{ // ---- animation checks
  var index = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase ); foreach ( var p in big.Paths.Where( x => x.EndsWith( ".w3d" ) ) ) if ( W3dFile.AnimatedHierarchy( big.Read( p, 52 ) ) is { } h ) (index.TryGetValue( h, out var li ) ? li : index[h] = new()).Add( p );
  var tilted = new HashSet<string>(); var damaged = new HashSet<string>(); int models = 0, states = 0, named = 0, found = 0, turrets = 0, turretFound = 0, flash = 0, flashFound = 0, most = 0, dup = 0, off = 0, poses = 0; var missing = new Dictionary<string, int>(); var lostTurrets = new List<string>(); var cache = new Dictionary<string, (HashSet<string> A, List<W3dFile.Pivot> P)>();
  (HashSet<string> A, List<W3dFile.Pivot> P) Info( string m ) { if ( cache.TryGetValue( m, out var v ) ) return v; var f = new W3dFile( big.Read( $"art/w3d/{m}.w3d" ) ); var pv = f.Pivots; var sk = $"art/w3d/{f.HierarchyName?.ToLowerInvariant()}.w3d"; if ( pv.Count == 0 && big.Contains( sk ) ) pv = new W3dFile( big.Read( sk ) ).Pivots;
    var an = f.Animations.Concat( (index.GetValueOrDefault( f.HierarchyName ?? "" ) ?? []).SelectMany( x => { try { return new W3dFile( big.Read( x ) ).Animations; } catch ( InvalidDataException ) { damaged.Add( x ); return []; } } ) ).ToArray(); models++; most = Math.Max( most, pv.Count ); if ( pv.Count > 255 ) Console.WriteLine( $"{m}: {pv.Count} bones" ); if ( pv.Select( x => x.Name.ToLowerInvariant() ).Distinct().Count() != pv.Count ) dup++;
    foreach ( var am in an.Take( 3 ) ) foreach ( var fr in new[] { 0, am.FrameCount / 2, am.FrameCount - 1 } ) { poses++; if ( am.Pose( fr, pv ).Any( x => !float.IsFinite( x.M11 + x.M41 + x.M42 + x.M43 ) || Math.Abs( x.GetDeterminant() - 1 ) > 0.02f ) ) { off++; var w = am.Pose( fr, pv ).Select( ( x, ix ) => (ix, x.Translation.Length(), x.GetDeterminant()) ).First( x => !(Math.Abs( x.Item3 - 1 ) <= 0.02f) ); Console.WriteLine( $"bad pose {m} {am.Name} frame {fr}/{am.FrameCount} bone {pv[w.ix].Name} length {w.Item2} det {w.Item3}, rest det {pv[w.ix].Local.GetDeterminant()}" ); } }
    return cache[m] = (an.Select( x => x.Name.ToLowerInvariant() ).ToHashSet(), pv); }
  foreach ( var o in objects.Values ) foreach ( var st in o.States ) { if ( st.Model == "" || !big.Contains( $"art/w3d/{st.Model}.w3d" ) ) continue; states++; var i = Info( st.Model );
    foreach ( var am in st.Animations ) { named++; if ( i.A.Contains( am.Name ) ) found++; else missing[$"{st.Model}>{am.Name}"] = 1; }
    if ( st.Turret != "" ) { turrets++; if ( i.P.FirstOrDefault( x => x.Name.Equals( st.Turret, StringComparison.OrdinalIgnoreCase ) ) is { Name: not null } tb && tb.World.M33 < 0.999f && tilted.Add( st.Model ) ) Console.WriteLine( $"tilted turret {st.Model} {tb.World.M33:0.000}" ); if ( i.P.Any( x => x.Name.Equals( st.Turret, StringComparison.OrdinalIgnoreCase ) ) ) turretFound++; else lostTurrets.Add( $"{o.Name}:{st.Model}>{st.Turret}" ); }
    foreach ( var m in st.MuzzleFlashes.Values ) { flash++; if ( i.P.Any( x => x.Name.StartsWith( m, StringComparison.OrdinalIgnoreCase ) ) ) flashFound++; } }
  Console.WriteLine( $"models {models}, most bones {most}, repeated bone names {dup}; states {states}; animations {found} of {named} found, missing {missing.Count}: {string.Join( ", ", missing.Keys.Take( 8 ) )}; turrets {turretFound} of {turrets} {string.Join( ", ", lostTurrets.Take( 5 ) )}; flashes {flashFound} of {flash}; poses {poses}, bad {off}, damaged files {damaged.Count}" );
  foreach ( var n in new[] { "AmericaInfantryRanger", "AmericaTankCrusader", "ChinaInfantryRedguard" } ) foreach ( var c in new[] { "", "MOVING", "FIRING_A USING_WEAPON_A", "BETWEEN_FIRING_SHOTS_A USING_WEAPON_A", "DYING", "MOVING REALLYDAMAGED" } ) { var st = objects[n].StateFor( c.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) ); Console.WriteLine( $"{n} [{c}] -> {st.Model} [{string.Join( " ", st.Conditions[0] )}] {st.Mode} {string.Join( ",", st.Animations.Take( 3 ).Select( q => $"{q.Name}/{q.Distance}" ) )} turret {st.Turret}" ); }
  var tc = new W3dFile( big.Read( "art/w3d/avcrusader.w3d" ) ); Check( tc.Pivots.Any( x => x.Name.Equals( objects["AmericaTankCrusader"].States[0].Turret, StringComparison.OrdinalIgnoreCase ) ), "crusader turret bone" );
  Check( off == 0 && found > named * 0.9, "animations" ); Console.WriteLine( "animation checks done" ); }