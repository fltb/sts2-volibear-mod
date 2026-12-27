using VolibearAudioBridge = Program;
using static Program;

var server = Engine.Server;
if (PlayCue(CuePath, 1) || server.Loads != 1 || server.Creates != 0) throw new Exception("Missing event");
if (BeforeNativeOneShot(CuePath, new(), 1) || server.Creates != 0) throw new Exception("Raw path retry");
if (!BeforeNativeOneShot("event:/game/other", new(), 1)) throw new Exception("Unrelated event");
server.LoadSucceeds = true;
if (!PlayCue(CuePath, 1) || server.Loads != 3 || server.Creates != 1) throw new Exception("Reload");
if (!PlayCue(CuePath, 1) || server.Loads != 3 || server.Creates != 2) throw new Exception("Cached event");
server.InvalidDescription = true;
if (PlayCue(CuePath, 1) || server.Creates != 2) throw new Exception("Invalid description");
server.InvalidDescription = false;
server.FailCreation = true;
if (PlayCue(CuePath, 1) || server.Creates != 3) throw new Exception("Missing instance must fall back");
UseNativeBank = false;
if (PlayCue(CuePath, 1) || server.Creates != 3) throw new Exception("Disabled bank");

partial class Program
{
    internal const string CuePath = "event:/volibear/open/lightning_all";
    internal static bool UseNativeBank = true;
    static bool _gainLogged = true;
    static bool IsVolibearEvent(string path) => path.StartsWith("event:/volibear/");
    static string GuidFor(string path) => "lightning";
    static float SfxBusGain() => 1;
    static void LogMixState(GodotObject server, float raw, float applied) { }
    static void EnsureBank()
    {
        Engine.Server.Loads++;
        Engine.Server.Ready = Engine.Server.LoadSucceeds;
    }

    // PRODUCTION_AUDIO_METHODS
}
static class Engine
{
    public static GodotObject Server = new();
    public static GodotObject GetSingleton(string name) => Server;
}
class GodotObject
{
    public int Loads, Creates;
    public bool Ready, LoadSucceeds, InvalidDescription, FailCreation;
    private GodotObject? lastDescription;
    public static bool IsInstanceValid(GodotObject obj) => true;
    public bool HasMethod(string name) => name is "get_event_from_guid" or "create_event_instance_from_description" or "is_valid";
    public void Set(string key, float value) { }
    public Variant Call(string name, object? argument = null)
    {
        if (name == "get_event_from_guid")
        {
            lastDescription = Ready ? new GodotObject { InvalidDescription = InvalidDescription } : null;
            return new(lastDescription);
        }
        if (name == "is_valid") return new(!InvalidDescription);
        if (name == "start") return new(true);
        if (name != "create_event_instance_from_description" || lastDescription is null ||
            !ReferenceEquals(argument, lastDescription) || lastDescription.InvalidDescription)
            throw new Exception("Must create from the checked event description");
        Creates++;
        return new(FailCreation ? null : new GodotObject());
    }
}
record Variant(object? Value)
{
    public enum Type { Nil, Object }
    public Type VariantType => Value is null ? Type.Nil : Type.Object;
    public bool AsBool() => Value is true;
    public GodotObject? AsGodotObject() => Value as GodotObject;
}
class NAudioManager
{
    public static NAudioManager Instance = new();
    public void PlayOneShot(string path, Dictionary<string, float> args, float volume)
    {
        if (Program.BeforeNativeOneShot(path, args, volume)) throw new Exception("Unexpected native retry");
    }
}
static class GD
{
    public static void Print(string msg) { }
    public static void PushWarning(string msg) { }
}
