using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.17 NPC settlements in the HUD (roadmap stage 42): when the hero reaches a settlement (within VisitReach of the
/// hall) the authority hears of the visit (FactionCommand Visit) and the settlement window opens once; a prompt above
/// the key hints reopens it ("Handeln"). The window shows the faction's name, kind, level, relation to the own team,
/// goal and what it offers; "Tauschen" sends FactionCommand Trade (the authority checks stance, stock and the team's
/// stockpile and answers with FactionStateEvent and VillageEvent, so every player sees the same). Esc or × closes it.
/// </summary>
public partial class FactionHud : Control
{
    WorldView _world;
    WorldSession _session;
    PanelContainer _promptPanel, _window;
    Label _promptText, _title, _subtitle, _desc, _relation, _goal, _hint;
    Button _promptButton, _war;
    Button _annex;
    Label _siege;
    VBoxContainer _rows;
    int _at = -1, _open = -1;
    double _refresh;
    readonly List<OfferRow> _offerRows = new();

    sealed class OfferRow
    {
        public Label Give, Get, Info;
        public AmountSelector Count;
        public Button Button;
    }

    /// <summary>0.49: the amount selector of an offer (tests).</summary>
    public AmountSelector CountOf(int offer) => _offerRows[offer].Count;

    /// <summary>Settlement whose window is open (-1 = none) (tests).</summary>
    public int OpenFaction => _window.Visible ? _open : -1;
    public bool IsOpen => _window.Visible;
    /// <summary>The prompt shown right now ("" = none) (tests).</summary>
    public string PromptShown { get; private set; } = "";
    /// <summary>Commands sent from here (tests).</summary>
    public int CommandsSent { get; private set; }
    /// <summary>Texts of the window right now (tests, logs): relation line and offer rows.</summary>
    public string RelationText => _relation.Text;
    public int OfferCount => _offerRows.Count;
    public bool OfferEnabled(int i) => i >= 0 && i < _offerRows.Count && !_offerRows[i].Button.Disabled;
    public Rect2 PanelRect => _window.Visible ? _window.GetGlobalRect() : new Rect2();
    /// <summary>0.34: the "Krieg erklären" button (tests) and the siege line.</summary>
    public bool WarEnabled => !_war.Disabled;
    public string WarTooltip => _war.TooltipText;
    public string SiegeText => _siege.Visible ? _siege.Text : "";

    public static FactionHud Ensure(Control hud)
    {
        var h = hud.GetNodeOrNull<FactionHud>("FactionHud");
        if (h == null)
        {
            h = new FactionHud { Name = "FactionHud" };
            hud.AddChild(h);
        }
        return h;
    }

    public FactionHud()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _promptPanel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _promptPanel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.86f), 8, new Color(1f, 0.8f, 0.45f, 0.5f), 1, 14, 8));
        _promptPanel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _promptPanel.GrowHorizontal = GrowDirection.Both;
        _promptPanel.GrowVertical = GrowDirection.Begin;
        _promptPanel.OffsetBottom = -70;
        AddChild(_promptPanel);
        var row = UiTheme.HBox(12);
        _promptPanel.AddChild(row);
        _promptText = UiTheme.Label("", 16, UiTheme.Text);
        _promptText.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(_promptText);
        _promptButton = UiTheme.Button(FactionRules.TextTrade, 0, 36, 16);
        _promptButton.Name = "FactionPrompt";
        _promptButton.Pressed += () => Open(_at);
        row.AddChild(_promptButton);

        _window = new PanelContainer { Name = "FactionWindow", Visible = false, MouseFilter = MouseFilterEnum.Stop };
        _window.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.AccentHover with { A = 0.35f }, 1, 0, 0), 18, 0.5f));
        _window.SetAnchorsPreset(LayoutPreset.Center);
        _window.GrowHorizontal = GrowDirection.Both;
        _window.GrowVertical = GrowDirection.Both;
        AddChild(_window);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(20, 14, 18, 18));
        _window.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        col.CustomMinimumSize = new Vector2(690, 0);
        margin.AddChild(col);
        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        _title = CraftingStyle.Text("", 24, UiTheme.Text, bold: true);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(_title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.Name = "Close";
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);
        _subtitle = CraftingStyle.Text("", 15, UiTheme.TextDim);
        col.AddChild(_subtitle);
        _desc = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_desc);
        var info = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        info.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        col.AddChild(info);
        var infoCol = CraftingStyle.Quiet(UiTheme.VBox(4));
        info.AddChild(infoCol);
        _relation = CraftingStyle.Text("", 17, UiTheme.Text, bold: true);
        infoCol.AddChild(_relation);
        _goal = CraftingStyle.Text("", 14, UiTheme.TextDim);
        infoCol.AddChild(_goal);
        // 0.34 sieges: resistance or tribute line.
        var warRow = CraftingStyle.Quiet(UiTheme.HBox(10));
        infoCol.AddChild(warRow);
        _siege = CraftingStyle.Text("", 14, UiTheme.Text);
        _siege.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _siege.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _siege.VerticalAlignment = VerticalAlignment.Center;
        warRow.AddChild(_siege);
        _annex = CraftingStyle.SmallButton(TownRules.TextAnnexButton, 140, 30, 14);
        _annex.Name = "Annex";
        _annex.TooltipText = TownRules.TextAnnexTooltip;
        _annex.Pressed += Annex;
        warRow.AddChild(_annex);
        col.AddChild(CraftingStyle.Text("Angebote – bezahlt wird aus dem Dorflager", 16, UiTheme.Text, bold: true));
        _rows = CraftingStyle.Quiet(UiTheme.VBox(6));
        col.AddChild(_rows);
        _hint = CraftingStyle.Text("Handel verbessert die Beziehung. Freundliche Siedlungen geben mehr; feindliche nehmen nur Tribut.", 12, UiTheme.TextDim);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_hint);
        // 0.51: the declaration of war stands alone at the foot of the window, far from the "Tauschen" buttons.
        col.AddChild(CraftingStyle.Quiet(UiTheme.Spacer(6)));
        col.AddChild(new ColorRect { Color = new Color(1, 1, 1, 0.12f), CustomMinimumSize = new Vector2(0, 1), MouseFilter = MouseFilterEnum.Ignore });
        _war = CraftingStyle.SmallButton(ConquestRules.TextWarButton, 160, 32, 15);
        _war.Name = "DeclareWar";
        _war.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        ConfirmPanel.Danger(_war);
        _war.Pressed += AskWar; // 0.49
        col.AddChild(_war);
    }

    public void Bind(WorldView world, WorldSession session)
    {
        if (_session?.Factions != null) _session.Factions.Changed -= OnState;
        _world = world;
        _session = session;
        _at = -1;
        Close();
        if (_session?.Factions != null) _session.Factions.Changed += OnState;
    }

    public override void _ExitTree()
    {
        if (_session?.Factions != null) _session.Factions.Changed -= OnState;
    }

    void OnState(FactionState s)
    {
        if (s != null && s.Id == _open && _window.Visible) Refresh();
    }

    public void Open(int id)
    {
        var site = _world?.Generator?.Factions?.Get(id);
        if (site == null || _session?.Factions?.Get(id) == null) return;
        bool was = _window.Visible;
        _open = id;
        BuildRows(site);
        _window.Visible = true;
        Refresh();
        if (!was) AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!_window.Visible) return;
        _window.Visible = false;
        AudioManager.Play(Sfx.InventoryClose);
    }

    /// <summary>0.49: the button asks first and names what follows.</summary>
    void AskWar()
    {
        if (_world?.Generator?.Factions?.Get(_open) is not { } site) return;
        ConfirmPanel.Ask(this, $"{site.Name} den Krieg erklären?",
            "Die Siedlung wird feindlich: Sie tauscht nicht mehr mit dir, nimmt nur noch Tribut und kann dein Dorf überfallen.\nDafür können deine Rammböcke und Katapulte sie belagern. Nur mit Tribut verbessert sich die Beziehung wieder.",
            ConquestRules.TextWarButton, DeclareWar);
    }

    /// <summary>The "Tauschen" button of an offer with the chosen amount (tests press it through here).</summary>
    public void Trade(int offer)
    {
        if (_open < 0) return;
        _session?.Actions?.Send(new FactionCommand(_open, FactionAction.Trade, offer, offer >= 0 && offer < _offerRows.Count ? _offerRows[offer].Count.Value : 1));
        CommandsSent++;
    }

    /// <summary>0.34: "Krieg erklären" (tests press it through here).</summary>
    public void DeclareWar()
    {
        if (_open < 0) return;
        _session?.Actions?.Send(new FactionCommand(_open, FactionAction.War));
        CommandsSent++;
    }

    /// <summary>"Übernehmen" (tests press it through here).</summary>
    public void Annex()
    {
        if (_open < 0) return;
        _session?.Actions?.Send(new FactionCommand(_open, FactionAction.Annex));
        CommandsSent++;
    }

    /// <summary>What the settlement is building, what stands and what its stores hold.</summary>
    public static string TownText(SettlementSite site, FactionState s)
    {
        int next = TownRules.Next(site, s);
        string work = next < 0 ? "fertig ausgebaut" : $"{(next < s.Built ? "repariert" : "baut")} {ConquestRules.BuildingName(site.Buildings[next].Kind)} ({TownRules.Progress(site, s) * 100:0} %)";
        var goods = (s.Goods ?? new Dictionary<string, int>()).Where(g => g.Value > 0).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new ItemStack(g.Key, g.Value)).ToList();
        return $"{s.Built} von {site.Buildings.Count} Bauten · {work}\n{TownRules.Villagers(site, s)} Bewohner · {TownRules.Guards(site, s)} Wachen · Lager: {(goods.Count == 0 ? "leer" : ConquestRules.Text(goods))}";
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_window.Visible && e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    void BuildRows(SettlementSite site)
    {
        foreach (var c in _rows.GetChildren()) c.QueueFree();
        _offerRows.Clear();
        var a = FactionDatabase.Archetype(site.Archetype);
        if (a == null) return;
        for (int i = 0; i < a.Offers.Count; i++)
        {
            var o = a.Offers[i];
            int index = i;
            var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
            panel.AddThemeStyleboxOverride("panel", CraftingStyle.Row);
            _rows.AddChild(panel);
            var r = CraftingStyle.Quiet(UiTheme.HBox(8));
            panel.AddChild(UiTheme.Margin(8, 4, 8, 4));
            panel.GetChild<MarginContainer>(0).AddChild(r);
            // 0.49: what is swapped (for the chosen amount) and below it what limits it; then the amount and the button
            var texts = CraftingStyle.Quiet(UiTheme.VBox(1));
            texts.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            r.AddChild(texts);
            var swap = CraftingStyle.Quiet(UiTheme.HBox(8));
            texts.AddChild(swap);
            Label Part(string item, string name)
            {
                swap.AddChild(CraftingStyle.Icon(item, 28));
                var l = CraftingStyle.Text("", 15, UiTheme.Text);
                l.Name = name;
                l.VerticalAlignment = VerticalAlignment.Center;
                swap.AddChild(l);
                return l;
            }
            var give = Part(o.Give, "Give");
            var arrow = CraftingStyle.Text("→", 18, UiTheme.TextDim);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            swap.AddChild(arrow);
            var get = Part(o.Get, "Get");
            var info = CraftingStyle.Text("", 12, UiTheme.TextDim);
            texts.AddChild(info);
            var count = new AmountSelector(compact: true) { SizeFlagsVertical = SizeFlags.ShrinkCenter };
            count.Changed += _ => Refresh();
            r.AddChild(count);
            var b = CraftingStyle.SmallButton(o.Hostile ? "Tribut zahlen" : "Tauschen", 110, 30, 14);
            b.Name = $"Offer{i}";
            b.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            b.Pressed += () => Trade(index);
            r.AddChild(b);
            _offerRows.Add(new OfferRow { Give = give, Get = get, Info = info, Count = count, Button = b });
        }
    }

    void Refresh()
    {
        var site = _world?.Generator?.Factions?.Get(_open);
        var s = _session?.Factions?.Get(_open);
        if (site == null || s == null)
        {
            Close();
            return;
        }
        var a = FactionDatabase.Archetype(site.Archetype);
        int team = VillageRules.LocalTeam; // 0.19: relation of the local player faction
        double rel = FactionRules.Relation(s, team);
        var stance = FactionRules.Stance(s, team); // 0.34: "unterworfen" too
        _title.Text = site.Name;
        _subtitle.Text = Plural.Text(s.Trades, "{1} · {2} · bisher {0} Tausch", "{1} · {2} · bisher {0} Tausche", a?.Name, FactionRules.LevelName(s.Level));
        _desc.Text = a?.Description ?? "";
        _relation.Text = $"Beziehung: {FactionRules.StanceText(stance)} ({rel:0})";
        _relation.AddThemeColorOverride("font_color", FactionView.StanceColor(stance));
        _goal.Text = $"Ziel: {FactionRules.GoalText(s.Goal)} · Stärke {s.Strength:0}" + (s.Raids > 0 ? Plural.Text(s.Raids, " · {0} Überfall", " · {0} Überfälle") : "") + "\n" + TownText(site, s);
        // 0.34 sieges
        var (left, max) = ConquestRules.SettlementHealth(site, s);
        _siege.Text = stance == FactionStance.Subjugated
            ? $"Dir unterworfen: kein Überfall, Handel wie mit Freunden, Tribut alle {ConquestRules.TributeEveryTicks} Minuten ({ConquestRules.Text(ConquestRules.TickTribute(s) is { } t ? new[] { t } : null)})"
            : left < max - 0.5f ? $"Widerstand der Siedlung: {left:0} / {max:0}" + (stance == FactionStance.Hostile ? " – deine Rammböcke belagern sie" : "")
            : stance == FactionStance.Hostile ? "Im Krieg: Rechtsklick mit einem Rammbock auf ein Gebäude belagert die Siedlung" : "";
        _siege.Visible = _siege.Text.Length > 0;
        _siege.AddThemeColorOverride("font_color", stance == FactionStance.Subjugated ? FactionView.StanceColor(stance) : UiTheme.TextDim);
        bool atWar = stance == FactionStance.Hostile;
        _annex.Visible = stance == FactionStance.Subjugated;
        _annex.Disabled = _session.Actions == null;
        _war.Disabled = atWar || _session.Actions == null;
        _war.TooltipText = atWar ? ConquestRules.TextAlreadyWar(site.Name) : ConquestRules.TextWarTooltip;
        if (a == null) return;
        for (int i = 0; i < _offerRows.Count && i < a.Offers.Count; i++)
        {
            var o = a.Offers[i];
            var row = _offerRows[i];
            var button = row.Button;
            int stock = s.Stock != null && i < s.Stock.Count ? s.Stock[i] : 0;
            int have = _session.Village?.Count(team, o.Give) ?? 0;
            int get = FactionRules.GetCount(o, stance);
            string why = FactionRules.TradeRefusal(s, i, team) ?? (have < o.GiveCount ? $"Zu wenig im Lager ({have}/{o.GiveCount})" : null);
            row.Count.SetMax(why != null ? 0 : Math.Min(stock, have / Math.Max(1, o.GiveCount)));
            row.Count.SetEnabled(why == null && _session.Actions != null);
            int n = row.Count.Value;
            row.Give.Text = FactionRules.Amount(o.Give, o.GiveCount * n);
            row.Get.Text = FactionRules.Amount(o.Get, get * n) + (get > o.GetCount ? " ★" : "");
            row.Info.Text = $"{have} im Lager · {(stock == 1 ? "noch 1 Tausch" : $"noch {stock} Tausche")} möglich";
            row.Info.AddThemeColorOverride("font_color", have >= o.GiveCount ? UiTheme.TextDim : CraftingStyle.Missing);
            button.Disabled = why != null || _session.Actions == null;
            button.TooltipText = why ?? $"{row.Give.Text} gegen {FactionRules.Amount(o.Get, get * n)}\nBeziehung +{o.Relation * n:0}"
                + (get > o.GetCount ? "\n★ Freunde bekommen mehr" : "");
        }
    }

    public override void _Process(double delta)
    {
        var p = _world?.Player;
        var sites = _world?.Generator?.Factions;
        if (p == null || sites == null || _session?.Factions == null)
        {
            _promptPanel.Visible = false;
            PromptShown = "";
            return;
        }
        double reach = FactionDatabase.Data.VisitReach;
        var site = p.Downed ? null : sites.SiteAt(p.WorldX, p.WorldZ, Math.Max(0, reach - FactionDatabase.Data.TownRadius));
        var s = site != null ? _session.Factions.Get(site.Id) : null;
        if (s == null || s.Abandoned) site = null;
        int now = site?.Id ?? -1;
        if (now != _at)
        {
            _at = now;
            if (site != null)
            {
                _session.Actions?.Send(new FactionCommand(site.Id, FactionAction.Visit));
                CommandsSent++;
                Open(site.Id); // visiting opens the window once; the prompt reopens it
            }
            else if (_window.Visible) Close();
        }
        if (site != null)
        {
            var a = FactionDatabase.Archetype(site.Archetype);
            var stance = FactionRules.Stance(s, VillageRules.LocalTeam);
            _promptText.Text = $"{site.Name} – {a?.Name} ({FactionRules.StanceText(stance)})";
            _promptPanel.Visible = !_window.Visible;
            _promptPanel.MouseFilter = MouseFilterEnum.Stop;
            PromptShown = _promptPanel.Visible ? FactionRules.TextTrade : "";
        }
        else
        {
            _promptPanel.Visible = false;
            PromptShown = "";
        }
        if (_window.Visible)
        {
            _refresh -= delta;
            if (_refresh <= 0)
            {
                _refresh = 0.5;
                Refresh();
            }
        }
    }
}
