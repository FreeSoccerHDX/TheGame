using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49: what every world needs and nobody has to wait for: while the main menu is shown and its landscape stands, small jobs
// run, one a frame: the hero's model, the crowd meshes of all troops (a new kind of soldier stood still for 40 ms at its
// first appearance), the cards of the build menu. Whatever is not done when a world starts is made then, as before.
public partial class Main
{
    Queue<Func<bool>> _warmJobs;
    double _warmWait = 0.5;
    /// <summary>Resources kept in memory for the next world.</summary>
    readonly List<Resource> _warmKept = new();

    void ReleaseWarmUp()
    {
        foreach (var kept in _warmKept) kept?.Dispose();
        _warmKept.Clear();
        _warmJobs = null;
    }

    void TickMenuWarmUp(double delta)
    {
        if (_warmJobs is { Count: 0 } || _world?.Terrain is not { IsSettled: true }) return;
        if ((_warmWait -= delta) > 0) return;
        _warmJobs ??= WarmJobs();
        if (_warmJobs.Peek()()) _warmJobs.Dequeue();
    }

    bool _heroWarm;

    /// <summary>
    /// The hero's first moves: the first figure of a session costs 100 ms (compiling, materials), the first blow of the hammer
    /// 40 ms (tool, dust). This figure is never seen. A world started before the menu came to it does it while loading.
    /// </summary>
    IEnumerable<Action> HeroWarmUp()
    {
        if (_heroWarm) yield break;
        CharacterModel figure = null;
        yield return () => AddChild(figure = new CharacterModel { Visible = false });
        foreach (string tool in new[] { "hammer", "axe", "pickaxe", "club", "spear", "sword", "bow", "crossbow" })
            yield return () =>
            {
                figure.SetTool(tool);
                figure.Animate(0.02f, 0f, false, false, 0.5f);
            };
        yield return () => SiteDust.Puff(this, new Vector3(0f, -500f, 0f));
        yield return () =>
        {
            figure.QueueFree();
            _heroWarm = true;
        };
    }

    /// <summary>Each returns true when it is done; called once a frame until then.</summary>
    Queue<Func<bool>> WarmJobs()
    {
        var jobs = new Queue<Func<bool>>();
        var hero = ResourceLoader.LoadThreadedRequest(CharacterModel.ModelPath);
        jobs.Enqueue(() =>
        {
            if (hero != Error.Ok) return true;
            var status = ResourceLoader.LoadThreadedGetStatus(CharacterModel.ModelPath);
            if (status == ResourceLoader.ThreadLoadStatus.InProgress) return false;
            if (status == ResourceLoader.ThreadLoadStatus.Loaded) _warmKept.Add(ResourceLoader.LoadThreadedGet(CharacterModel.ModelPath));
            return true;
        });
        foreach (var job in HeroWarmUp())
            jobs.Enqueue(() =>
            {
                job();
                return true;
            });
        jobs.Enqueue(() => _hud.Build.PrepareCards(5));
        jobs.Enqueue(() =>
        {
            ModelStore.Prepare(); // the models of all buildings, on a worker thread
            return true;
        });
        var looks = new Dictionary<SoldierLook.Style, string> { [SoldierLook.Style.Worker] = null };
        foreach (var troop in TroopDatabase.All) looks.TryAdd(SoldierLook.StyleOf(troop.Id), troop.Tool);
        foreach (var (style, tool) in looks)
        {
            jobs.Enqueue(() => SoldierLook.Crowd(style, tool).Body != null || true);
            jobs.Enqueue(() => SoldierLook.Simple(style, tool).Body != null || true);
        }
        return jobs;
    }
}
