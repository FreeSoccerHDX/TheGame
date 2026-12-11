using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.36 store history (rules in src/Game/StockHistory.cs): every StockHistoryRules.SampleSeconds one sample of every team's
// stockpile (a pass over the few stock keys per team, no per-unit work); StockHistoryCommand asks for one ware and window
// and the series goes back to the asking player only (StockHistoryEvent). Needs the team's research "Lagerbuch".
// Not saved: after loading the curve starts again.
public sealed partial class GameAuthority
{
    readonly Dictionary<int, StockHistoryBuffer> _stockHistory = new();
    double _stockHistoryTimer;
    VillageStore _stockHistoryFor;

    /// <summary>0.36 tests: samples taken so far (all teams).</summary>
    public int StockHistorySamples { get; private set; }

    /// <summary>The buffer of a team (null = none yet).</summary>
    public StockHistoryBuffer StockHistoryOf(int team) => _stockHistory.TryGetValue(team, out var b) ? b : null;

    void TickStockHistory(double dt)
    {
        if (Village == null) return;
        if (!ReferenceEquals(_stockHistoryFor, Village))
        {
            _stockHistoryFor = Village;
            _stockHistory.Clear();
            _stockHistoryTimer = 0;
        }
        _stockHistoryTimer += dt;
        if (_stockHistoryTimer < StockHistoryRules.SampleSeconds) return;
        _stockHistoryTimer -= StockHistoryRules.SampleSeconds;
        if (_stockHistoryTimer > StockHistoryRules.SampleSeconds) _stockHistoryTimer = 0; // long pause: no burst of samples
        TakeStockSample();
    }

    /// <summary>One sample of every team's stockpile now (also tests).</summary>
    public void TakeStockSample()
    {
        if (Village == null) return;
        foreach (var t in Village.Teams.ToList())
        {
            if (!_stockHistory.TryGetValue(t.Team, out var buf)) _stockHistory[t.Team] = buf = new StockHistoryBuffer();
            var items = Village.Of(t.Team);
            var counts = items.Where(kv => kv.Key != VillageRules.Food).ToList(); // the food change entry is part of Nahrung
            counts.Add(new KeyValuePair<string, int>(VillageRules.Food, Village.Count(t.Team, VillageRules.Food)));
            buf.Record(counts);
            StockHistorySamples++;
        }
    }

    bool HandleStockHistory(int netId, GameCommand command)
    {
        if (command is not StockHistoryCommand c) return false;
        int team = TeamOf(netId);
        if (!StockHistoryRules.Unlocked(Tech?.Of(team)))
        {
            Sink?.Send(netId, new NoticeEvent(StockHistoryRules.TextLocked, true));
            return true;
        }
        if (string.IsNullOrEmpty(c.Item) || c.Item.Length > 64) return true;
        int minutes = StockHistoryRules.Window(c.Minutes);
        var values = StockHistoryOf(team)?.Series(c.Item, minutes) ?? new List<int>();
        Sink?.Send(netId, new StockHistoryEvent(team, c.Item, minutes, StockHistoryRules.SampleSeconds, values));
        return true;
    }
}
