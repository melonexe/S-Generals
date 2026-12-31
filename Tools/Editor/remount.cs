// Loads a freshly built mount into the running editor. Stop play mode first. Put the built package.local.generals_mount.dll's full path here, and don't commit it.
var path = @"";
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
var dir = typeof( Sandbox.Mounting.Directory );
if ( Sandbox.Mounting.Directory.Get( "generalszh" ) is { } old ) dir.GetMethod( "RemoveAssembly", flags ).Invoke( null, new object[] { old.GetType().Assembly } );
var assembly = System.Reflection.Assembly.Load( System.IO.File.ReadAllBytes( path ) );
dir.GetMethods( flags ).First( x => x.Name == "LoadAssembly" && x.GetParameters().Length == 2 ).Invoke( null, new object[] { assembly, null } );
var mounted = await Sandbox.Mounting.Directory.Mount( "generalszh" );
return $"mounted {mounted?.IsMounted}";
