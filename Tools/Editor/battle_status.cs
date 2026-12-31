// Says whether a battle is being played in the editor, and what is in it. Changes nothing. Run this before any test in s&box.
var game = Game.ActiveScene?.GetAllComponents<Component>().FirstOrDefault( x => x.GetType().Name == "BattleGame" );
if ( !Game.IsPlaying || game is null ) return "no battle is running";
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
object Get( object o, string n ) => o.GetType().GetField( n, flags )?.GetValue( o ) ?? o.GetType().GetProperty( n, flags )?.GetValue( o );
var battle = Get( game, "battle" );
if ( battle is null ) return "the scene is playing, but there is no battle";
string Name( object u ) => (string)Get( Get( u, "Template" ), "Name" );
var text = $"frame {Get( battle, "Frame" )}\n";
foreach ( var u in ((System.Collections.IEnumerable)Get( battle, "Units" )).Cast<object>().Where( u => (int)Get( u, "Team" ) != 0 ) )
	text += $"{Get( u, "Team" )} {Name( u )} built {Get( u, "Construction" )} health {Get( u, "Health" )} at {Get( u, "Position" )} target {(Get( u, "Target" ) is { } t ? Name( t ) : "-")}\n";
return text;
