using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// Installs a plugin this one works with, only when the player asks. Dalamud has no public way to do it: this goes
/// through its internals (names checked on Dalamud 15.0.4.3), so any of them may change; the player is then sent to
/// Dalamud's own installer. The plugin is only taken from the repository listed in <see cref="PluginNeeds"/>, never from
/// another one offering the same name.
/// </summary>
public sealed class PluginInstaller(IPluginLog log)
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly TimeSpan RepositoriesTimeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, bool> _running = new();
    private readonly ConcurrentDictionary<string, string> _errors = new();

    public bool IsInstalling(PluginNeed need) => _running.ContainsKey(need.InternalName);

    /// <summary>Why the last try failed, or null.</summary>
    public string? ErrorOf(PluginNeed need) => _errors.GetValueOrDefault(need.InternalName);

    public void Install(PluginNeed need)
    {
        if (!_running.TryAdd(need.InternalName, true))
        {
            return;
        }

        _errors.TryRemove(need.InternalName, out _);
        log.Info($"installing {need.InternalName}, asked by the player");
        Task.Run(async () =>
        {
            try
            {
                await InstallAsync(need);
                log.Info($"{need.InternalName} installed");
            }
            catch (Exception e)
            {
                var cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
                log.Error(cause, $"{need.InternalName} could not be installed");
                _errors[need.InternalName] = cause.Message;
            }
            finally
            {
                _running.TryRemove(need.InternalName, out _);
            }
        });
    }

    private async Task InstallAsync(PluginNeed need)
    {
        var manager = Service("Dalamud.Plugin.Internal.PluginManager");
        if (Find(manager, need) is not { } manifest)
        {
            if (need.Repositories.Count > 0)
            {
                AddRepository(need);
            }

            await (Task)Call(manager, "SetPluginReposFromConfigAsync", true)!;
            var until = DateTime.UtcNow + RepositoriesTimeout;
            while ((manifest = Find(manager, need)!) is null && DateTime.UtcNow < until)
            {
                await Task.Delay(500);
            }

            if (manifest is null)
            {
                throw new InvalidOperationException("not found in its repository (offline, or not updated for this game version?)");
            }
        }

        await (Task)Call(manager, "InstallPluginAsync", manifest, false, PluginLoadReason.Installer)!;
    }

    /// <summary>The plugin as offered by its own repository.</summary>
    private static object? Find(object manager, PluginNeed need) =>
        ((IEnumerable)Get(manager, "AvailablePlugins")!).Cast<object>().ToList().FirstOrDefault(manifest =>
            (string?)Get(manifest, "InternalName") == need.InternalName
            && Get(manifest, "SourceRepo") is { } repository
            && (need.Repositories.Count == 0
                ? !(bool)Get(repository, "IsThirdParty")!
                : need.Repositories.Contains((string?)Get(repository, "PluginMasterUrl"))));

    private void AddRepository(PluginNeed need)
    {
        var configuration = Service("Dalamud.Configuration.Internal.DalamudConfiguration");
        var list = (IList)Get(configuration, "ThirdRepoList")!;
        var known = list.Cast<object>().FirstOrDefault(r => need.Repositories.Contains((string?)Get(r, "Url")));
        if (known is null)
        {
            known = Activator.CreateInstance(DalamudType("Dalamud.Configuration.ThirdPartyRepoSettings"))!;
            Set(known, "Url", need.Repositories[0]);
            list.Add(known);
            log.Info($"repository {need.Repositories[0]} added to Dalamud for {need.InternalName}");
        }

        Set(known, "IsEnabled", true);
        Call(configuration, "QueueSave");
    }

    private static Type DalamudType(string name) =>
        typeof(IDalamudPluginInterface).Assembly.GetType(name) ?? throw new MissingMemberException($"Dalamud has no {name} any more");

    private static object Service(string type) =>
        DalamudType("Dalamud.Service`1").MakeGenericType(DalamudType(type))
            .GetMethod("Get", BindingFlags.Public | BindingFlags.Static, [])?.Invoke(null, null)
        ?? throw new MissingMemberException($"Dalamud does not give its {type} any more");

    private static object? Call(object target, string method, params object[] arguments) =>
        (target.GetType().GetMethods(Instance).FirstOrDefault(m => m.Name == method && m.GetParameters().Length == arguments.Length)
         ?? throw new MissingMethodException(target.GetType().Name, method)).Invoke(target, arguments);

    private static PropertyInfo Property(object target, string name) =>
        target.GetType().GetProperty(name, Instance) ?? throw new MissingMemberException(target.GetType().Name, name);

    private static object? Get(object target, string name) => Property(target, name).GetValue(target);

    private static void Set(object target, string name, object value) => Property(target, name).SetValue(target, value);
}
