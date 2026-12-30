namespace Rush;

// The program that runs matches, and the part of it every player's game needs.
public sealed record MatchServer(string Name, string Dll, string ClientDll)
{
    public static readonly MatchServer Erbium = new("Erbium", "Erbium.dll", "ErbiumClient.dll");
    public static readonly MatchServer Fracture = new("Fracture", "Fracture.dll", "FractureClient.dll");

    // Fracture is written for this exact version. In any other one it would change
    // the wrong parts of the game's memory and crash it. Erbium finds its way by itself.
    public const string FractureVersion = "23.50";

    // What players read. The files keep their own names.
    public static string Shown(string file) => file == "Tellurium.dll" ? file : "The game server DLL";

    public static MatchServer For(string version) => version == FractureVersion ? Fracture : Erbium;
}
