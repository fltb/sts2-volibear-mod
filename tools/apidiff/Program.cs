// Dumps the native surface used by Volibear so game channels can be diffed without
// collapsing IEnumerable<Creature> and IEnumerable<DamageTargetData> into the same key.
using System.Reflection;
using System.Text.Json;

var asm = Assembly.LoadFrom(Environment.GetEnvironmentVariable("VOLIBEAR_API_ASSEMBLY")!);
const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
string Vis(MethodBase m) => m.IsPublic ? "public" : m.IsFamily || m.IsFamilyOrAssembly ? "protected" : "internal";
string Display(Type type)
{
    if (type.IsByRef) return Display(type.GetElementType()!) + "&";
    if (type.IsPointer) return Display(type.GetElementType()!) + "*";
    if (type.IsArray) return Display(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
    if (type.IsGenericParameter) return "!" + type.GenericParameterPosition;
    if (type.IsGenericType)
    {
        var name = type.GetGenericTypeDefinition().FullName ?? type.GetGenericTypeDefinition().Name;
        name = name[..name.IndexOf('`')];
        return name + "<" + string.Join(",", type.GetGenericArguments().Select(Display)) + ">";
    }
    return type.FullName ?? type.Name;
}
var surface = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
foreach (var type in asm.GetTypes().Where(t => t.IsPublic || t.IsNestedPublic || t.IsNestedFamily).OrderBy(t => t.FullName, StringComparer.Ordinal))
{
    var members = new SortedDictionary<string, string>(StringComparer.Ordinal);
    foreach (var m in type.GetMethods(Flags).Where(m => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly || m.IsAssembly).OrderBy(m => m.Name, StringComparer.Ordinal))
    {
        var signature = string.Join(",", m.GetParameters().Select(p => (p.IsOut ? "out " : p.ParameterType.IsByRef ? "ref " : "") + Display(p.ParameterType)));
        members["M:" + m.Name + "(" + signature + ")"] = Vis(m) + ":" + Display(m.ReturnType);
    }
    foreach (var p in type.GetProperties(Flags).OrderBy(p => p.Name, StringComparer.Ordinal))
        members["P:" + p.Name] = (p.GetMethod is { } g ? Vis(g) : "?") + ":" + Display(p.PropertyType);
    foreach (var f in type.GetFields(Flags).OrderBy(f => f.Name, StringComparer.Ordinal))
        members["F:" + f.Name] = (f.IsPublic ? "public" : f.IsFamily ? "protected" : "internal") + ":" + Display(f.FieldType);
    if (members.Count > 0) surface[type.FullName!] = members;
}
Console.WriteLine(JsonSerializer.Serialize(surface, new JsonSerializerOptions { WriteIndented = false }));
