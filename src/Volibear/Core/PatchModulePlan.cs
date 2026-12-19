using System;
using System.Collections.Generic;
using System.Linq;

namespace Volibear.Core;

/// <summary>
/// Dependency and failure policy for startup modules. Harmony itself has no transaction
/// across several methods, so this plan makes the order and the failure boundary explicit.
/// It does not pretend that an already-installed native patch can be atomically rolled back.
/// </summary>
public static class PatchModulePlan
{
    public sealed record Module(string Id, IReadOnlyList<string> Requires, bool Required, Action Install,
        Action? Rollback = null);

    public static IReadOnlyList<Module> Resolve(IEnumerable<Module> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var entries = modules.ToArray();
        var byId = new Dictionary<string, Module>(StringComparer.Ordinal);
        foreach (var module in entries)
        {
            if (string.IsNullOrWhiteSpace(module.Id)) throw new ArgumentException("Patch module id is empty.");
            if (!byId.TryAdd(module.Id, module)) throw new InvalidOperationException("Duplicate patch module: " + module.Id);
        }

        var result = new List<Module>(entries.Length);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string id)
        {
            if (visited.Contains(id)) return;
            if (!byId.TryGetValue(id, out var module))
                throw new InvalidOperationException("Missing patch module dependency: " + id);
            if (!visiting.Add(id)) throw new InvalidOperationException("Patch module dependency cycle at: " + id);
            foreach (var dependency in module.Requires ?? []) Visit(dependency);
            visiting.Remove(id);
            visited.Add(id);
            result.Add(module);
        }
        foreach (var module in entries) Visit(module.Id);
        return result;
    }

    public static IReadOnlyList<string> Execute(IEnumerable<Module> modules, bool diagnostics,
        Action<string, Exception>? onFailure = null, Action<string>? onSuccess = null)
    {
        var failures = new List<string>();
        var failed = new HashSet<string>(StringComparer.Ordinal);
        var committed = new List<Module>();
        void RollbackCommitted()
        {
            for (var index = committed.Count - 1; index >= 0; index--)
            {
                try { committed[index].Rollback?.Invoke(); }
                catch (Exception error) { onFailure?.Invoke(committed[index].Id + ".rollback", error); }
            }
            committed.Clear();
        }
        foreach (var module in Resolve(modules))
        {
            var blocked = (module.Requires ?? []).FirstOrDefault(failed.Contains);
            if (blocked is not null)
            {
                var error = new InvalidOperationException($"Required dependency '{blocked}' failed before '{module.Id}'.");
                failures.Add(module.Id);
                failed.Add(module.Id);
                onFailure?.Invoke(module.Id, error);
                if (module.Required && !diagnostics)
                {
                    RollbackCommitted();
                    throw error;
                }
                continue;
            }
            try
            {
                module.Install();
                committed.Add(module);
                onSuccess?.Invoke(module.Id);
            }
            catch (Exception error)
            {
                failures.Add(module.Id);
                failed.Add(module.Id);
                onFailure?.Invoke(module.Id, error);
                if (module.Required && !diagnostics)
                {
                    RollbackCommitted();
                    throw new InvalidOperationException($"Required patch module failed: {module.Id}", error);
                }
            }
        }
        return failures;
    }
}
