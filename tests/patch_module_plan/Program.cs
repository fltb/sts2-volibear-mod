using Volibear.Core;

var trace = new List<string>();
var modules = new[]
{
    new PatchModulePlan.Module("content", [], true, () => trace.Add("content")),
    new PatchModulePlan.Module("combat", ["content"], true, () => trace.Add("combat")),
    new PatchModulePlan.Module("optional", ["combat"], false, () => throw new InvalidOperationException("fixture")),
    new PatchModulePlan.Module("consumer", ["optional"], true, () => trace.Add("consumer")),
};
var failures = PatchModulePlan.Execute(modules, diagnostics: true);
if (!trace.SequenceEqual(["content", "combat"])) throw new Exception("dependency order or blocked handling failed");
if (!failures.SequenceEqual(["optional", "consumer"])) throw new Exception("failed dependency was not propagated");
try
{
    _ = PatchModulePlan.Resolve([
        new PatchModulePlan.Module("a", ["b"], true, () => { }),
        new PatchModulePlan.Module("b", ["a"], true, () => { }),
    ]);
    throw new Exception("cycle was accepted");
}
catch (InvalidOperationException error) when (error.Message.Contains("cycle", StringComparison.Ordinal)) { }
Console.WriteLine("PATCH_MODULE_PLAN_PASS checks=3");
