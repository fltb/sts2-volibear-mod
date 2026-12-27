using VolibearAudioBridge = Program;
using static Program;

var server = Engine.Server;
if (PlayCue(CuePath, 1) || server.Loads != 1 || server.Creates != 0) throw new Exception("Missing event");
if (BeforeNativeOneShot(CuePath, new(), 1) || server.Creates != 0) throw new Exception("Raw path retry");
if (!BeforeNativeOneShot("event:/game/other", new(), 1)) throw new Exception("Unrelated event");
server.LoadSucceeds = true;
if (!PlayCue(CuePath, 1) || server.Loads != 3 || server.Creates != 1) throw new Exception("Reload");
if (!PlayCue(CuePath, 1) || server.Loads != 3 || server.Creates != 2) throw new Exception("Cached event");
UseNativeBank = false;
if (PlayCue(CuePath, 1) || server.Creates != 2) throw new Exception("Disabled bank");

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
    public bool Ready, LoadSucceeds;
    public bool HasMethod(string name) => name == "check_event_guid";
    public void Set(string key, float value) { }
    public Variant Call(string name, string guid = "")
    {
        if (name == "check_event_guid") return new(Ready);
        if (name == "start") return new(true);
        if (!Ready || name != "create_event_instance_with_guid") throw new Exception("Unsafe native call");
        Creates++;
        return new(true);
    }
}
record Variant(bool Value)
{
    public enum Type { Nil, Object }
    public Type VariantType => Type.Object;
    public bool AsBool() => Value;
    public GodotObject AsGodotObject() => Engine.Server;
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
