using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.19 window "Clans und Diplomatie" (0.30; was "Fraktionen und Diplomatie"; toggled with "toggle_diplomacy", P): found, join and leave a clan,
/// invite players, the stance towards every other faction (Bündnis vorschlagen/annehmen, Krieg erklären, Frieden
/// anbieten), the stockpile of allies, and trade offers between players (one ware against another; 0.31: only what the
/// hero carries or the clan's workers near him carry, never the stockpile).
/// Every button sends a DiplomacyCommand / TradeCommand; the window only shows the mirrored TeamStore.
/// Created by Main.BindDiplomacy as child "Diplomacy" of the HUD.
/// </summary>
public partial class DiplomacyWindow : Control, INeedsMouse
{
    readonly PanelContainer _panel;
    readonly VBoxContainer _body;
    WorldSession _session;
    TeamStore _teams;
    VillageStore _village;
    bool _dirty = true;

    /// <summary>Main: may the key toggle the window now?</summary>
    public Func<bool> CanToggle { get; set; }
    /// <summary>Connected players (empty in single player).</summary>
    public Func<IReadOnlyList<PlayerInfo>> Players { get; set; }
    /// <summary>Net id of the local player.</summary>
    public Func<int> LocalNetId { get; set; }
    /// <summary>Stable player id of the local player.</summary>
    public string LocalPlayerId { get; set; }
    /// <summary>0.31: where the local hero stands (the workers near him carry trade goods too); null = unknown.</summary>
    public Func<(double X, double Z)?> HeroPosition { get; set; }
    public bool IsOpen => Visible;
    /// <summary>The text of every row as shown (tests, screenshots).</summary>
    public string ShownText { get; private set; } = "";

    string _tradeTo, _giveItem, _wantItem;
    int _giveCount = 10, _wantCount = 5;
    string _newName = "";

    public static DiplomacyWindow Find(Control hud) => hud?.GetNodeOrNull<DiplomacyWindow>("Diplomacy");

    public static DiplomacyWindow Ensure(Control hud, WorldSession session)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new DiplomacyWindow { Name = "Diplomacy", Visible = false };
            hud.AddChild(w);
        }
        w.Bind(session);
        return w;
    }

    public DiplomacyWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);
        var header = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(header);
        header.AddChild(CraftingStyle.Text("Clans und Diplomatie", 24, UiTheme.Text, bold: true));
        var sub = CraftingStyle.Text("Taste " + Core.InputSetup.DescribeAction("toggle_diplomacy", 0, shortForm: true), 15, UiTheme.AccentHover);
        sub.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(sub);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);
        _body = CraftingStyle.Quiet(UiTheme.VBox(8));
        _body.CustomMinimumSize = new Vector2(760, 0);
        col.AddChild(_body);
    }

    public void Bind(WorldSession session)
    {
        Unsubscribe();
        _session = session;
        _dirty = true;
        if (Visible) Subscribe();
    }

    void Subscribe()
    {
        if (_teams == _session?.Teams && _village == _session?.Village) return;
        Unsubscribe();
        _teams = _session?.Teams;
        _village = _session?.Village;
        if (_teams != null) _teams.Changed += MarkDirty;
        if (_village != null) _village.Changed += OnVillage;
        _dirty = true;
    }

    void Unsubscribe()
    {
        if (_teams != null) _teams.Changed -= MarkDirty;
        if (_village != null) _village.Changed -= OnVillage;
        _teams = null;
        _village = null;
    }

    void MarkDirty() => _dirty = true;
    void OnVillage(int _) => _carriedTimer = 0; // 0.49: rebuilt only if something shown here changed (ContentKey)

    public override void _ExitTree() => Unsubscribe();

    public void Open()
    {
        Visible = true;
        Subscribe();
        _dirty = true;
        Core.AudioManager.Play(Core.Sfx.InventoryOpen);
    }

    public void Toggle()
    {
        if (Visible) Close();
        else Open();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Core.AudioManager.Play(Core.Sfx.InventoryClose);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("toggle_diplomacy") && !e.IsEcho() && (IsOpen || CanToggle?.Invoke() == true))
        {
            Toggle();
            GetViewport().SetInputAsHandled();
        }
        else if (IsOpen && e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        using var prof = Profiler.Scope("ui");
        if (!Visible) return;
        if (_session?.Actions == null)
        {
            Close();
            return;
        }
        Subscribe();
        _carriedTimer -= delta;
        if (_carriedTimer <= 0) // 0.31: what the hero has with him changes when he picks up items or workers walk by
        {
            _carriedTimer = 0.5;
            string key = StockKey49() + string.Join(",", Carried().Select(kv => $"{kv.Key}={kv.Value.Hero}+{kv.Value.Workers}"))
                         + string.Concat(_teams?.Teams.Where(x => x.Ai != null).Select(x => NearVillage47(x.Id) ? "n" : "f") ?? Enumerable.Empty<string>()); // 0.47: trading reach
            if (key != _carriedKey)
            {
                _carriedKey = key;
                _dirty = true;
            }
        }
        // 0.42: not while a field of the window is typed into (the rebuild took the keyboard away and the keys moved the hero).
        if (_dirty && !(GetViewport().GuiGetFocusOwner() is LineEdit typing && typing.Editable && IsAncestorOf(typing)) && !Busy49) Refresh();
        var size = GetViewportRect().Size;
        _panel.Size = _panel.GetCombinedMinimumSize();
        _panel.Position = new Vector2(Mathf.Round((size.X - _panel.Size.X) * 0.5f), Mathf.Max(60f, Mathf.Round((size.Y - _panel.Size.Y) * 0.4f)));
    }

    readonly List<OptionButton> _choices = new();

    /// <summary>0.49: a list is open or a button is held down: a rebuild would take it away under the mouse.</summary>
    bool Busy49 => _choices.Any(o => IsInstanceValid(o) && o.GetPopup().Visible)
                   || Input.IsMouseButtonPressed(MouseButton.Left) && _panel.GetGlobalRect().HasPoint(GetGlobalMousePosition());

    /// <summary>0.49: what the window shows of the stockpiles: the allies' ones and whether an AI village's offers and gifts can be paid.</summary>
    string StockKey49()
    {
        if (_teams == null) return "";
        int mine = VillageRules.LocalTeam;
        var stock = _session?.Village?.Of(mine);
        int Have(string item) => stock == null ? 0 : VillageRules.CountIn(stock, item);
        var parts = new List<string>();
        foreach (int t in _teams.AllTeams().Where(t => t != mine))
        {
            if (_teams.Stance(mine, t) == DiplomacyStance.Alliance) parts.Add(StockText(t));
            if (_teams.Get(t)?.Ai == null) continue;
            foreach (var o in VillageAi.OffersFor(_teams, t, mine)) parts.Add($"{o.Give}{o.GiveCount}>{o.Get}{o.GetCount}{Have(o.Give) >= o.GiveCount}");
            foreach (string item in AiRelationRules.Currency) parts.Add($"{Have(item) >= GiftCount47}");
        }
        return string.Join("|", parts) + "#";
    }

    void AskWar(int t) => ConfirmPanel.Ask(this, $"{_teams.NameOf(t)} den Krieg erklären?",
        "Ab sofort greifen sich die Truppen beider Clans gegenseitig an, und der Handel untereinander endet.\nFrieden gibt es erst wieder, wenn die andere Seite zustimmt.",
        "Krieg erklären", () => Send(new DiplomacyCommand("war", t)));

    // ---------------------------------------------------------------- content

    void Send(GameCommand c) => _session?.Actions?.Send(c);

    double _carriedTimer;
    string _carriedKey = "";

    /// <summary>0.31: what the local hero has with him for trading: inventory plus the loads of the clan's workers within 10 m.</summary>
    SortedDictionary<string, (int Hero, int Workers)> Carried()
    {
        var pos = HeroPosition?.Invoke();
        var escorts = pos is { } p ? TradeGoods.Escorts(_session?.Units?.All, VillageRules.LocalTeam, p.X, p.Z) : new List<Unit>();
        return TradeGoods.Available(_session?.Inventory, escorts);
    }

    IReadOnlyList<PlayerInfo> PlayerList => Players?.Invoke() ?? Array.Empty<PlayerInfo>();

    int Me => LocalNetId?.Invoke() ?? NetConst.HostNetId;

    string NameOfPlayer(string playerId)
    {
        var p = PlayerList.FirstOrDefault(x => x.PlayerId == playerId || (x.NetId == Me && playerId == LocalPlayerId));
        if (p != null) return p.Name;
        string known = _teams?.MemberName(playerId); // 0.30: names of offline members (and of the host, whose id guests do not see)
        return known != null ? $"{known} (nicht verbunden)" : "(nicht verbunden)";
    }

    string NameOfNet(int netId) => PlayerList.FirstOrDefault(x => x.NetId == netId)?.Name ?? $"#{netId}";

    int TeamOfInfo(PlayerInfo p) => p.NetId == Me ? _teams?.TeamOfPlayer(LocalPlayerId) ?? VillageRules.DefaultTeam
        : _teams?.TeamOfNet(p.NetId, p.PlayerId) ?? VillageRules.DefaultTeam;

    readonly List<string> _shown = new();

    void Refresh()
    {
        _dirty = false;
        _shown.Clear();
        _choices.Clear();
        foreach (var c in _body.GetChildren())
        {
            _body.RemoveChild(c); // 0.42: at once, so the new name field is the only one
            c.QueueFree();
        }
        if (_teams == null) return;
        int mine = VillageRules.LocalTeam;
        var own = _teams.Get(mine);
        var home = mine == VillageRules.DefaultTeam ? _teams.Home : null; // 0.49: the host's village
        bool multi = PlayerList.Count > 0;

        // Own clan (0.30: members are equal; ranks Anführer / Mitglied; invitations, requests, kick, leadership).
        Section("Dein Clan");
        string members = home != null ? HomeMembers49(home) : own == null ? "alle ohne eigenen Clan" : string.Join(", ", own.Members.Select(m => $"{NameOfPlayer(m)} ({TeamRules.RankOf(own, m)})"));
        Line($"{_teams.NameOf(mine)} – Mitglieder: {members}", UiTheme.Text, 16);
        if (home != null && multi) HomeRows49(home); // 0.49 (DiplomacyWindow.Home49.cs)
        Line($"PvP auf diesem Server: {(_teams.Pvp ? "an (nur im Krieg)" : "aus – kein Schaden zwischen Clans")}", UiTheme.TextDim, 14);
        if (!multi) Line("Eigene Clans gibt es im Mehrspieler.", UiTheme.TextDim, 14);
        foreach (var t in _teams.AllClans().Where(t => t.Id != mine && t.Invites.Contains(LocalPlayerId)))
        {
            var r = Row();
            r.AddChild(Text($"Einladung in den Clan „{_teams.NameOf(t.Id)}“", 15, UiTheme.AccentHover));
            Btn(r, "Annehmen und hinreisen", () => ClanMoveAsk.Join(this, _session, LocalPlayerId, t, new DiplomacyCommand("join", t.Id, Travel: true))); // 0.49: asks when a village moves over
            Btn(r, "Annehmen, hier bleiben", () => ClanMoveAsk.Join(this, _session, LocalPlayerId, t, new DiplomacyCommand("join", t.Id)));
            Btn(r, "Ablehnen", () => Send(new DiplomacyCommand("decline-invite", t.Id)));
        }
        if (own == null && multi && !(home != null && TeamRules.IsLeader(home, LocalPlayerId)))
        {
            var row = Row();
            var edit = new LineEdit { Name = "ClanName", PlaceholderText = "Name des Clans", Text = _newName, CustomMinimumSize = new Vector2(280, 34), MaxLength = DiplomacyRules.MaxNameLength };
            edit.TextChanged += t => _newName = t;
            edit.TextSubmitted += _ => Found(); // 0.42: Enter founds
            row.AddChild(edit);
            Btn(row, "Clan gründen", Found); // 0.42: with the chosen colour (DiplomacyWindow.Colors.cs)
            ColorRow("Farbe:", _newColor >= 0 ? _newColor : TeamLook.FreeColor(_teams), 0, c => { _newColor = c; _dirty = true; }, true);
        }
        else if (own != null)
        {
            bool leader = TeamRules.IsLeader(own, LocalPlayerId);
            bool manage = TeamRules.CanControl(_teams, LocalPlayerId, mine, mine, ClanRight.Manage);
            Line(own.MembersMayAll
                    ? "Alle Mitglieder steuern alles im Clan wie der Anführer (Gebäude, Dorf, Berufe, Forschung, Lager, Handel)."
                    : "Nur der Anführer verwaltet den Clan (Abriss, Forschung, Berufe, Lager, Handel); Mitglieder bauen und spielen mit.",
                UiTheme.TextDim, 14);
            foreach (string m in own.Members.Where(m => m != LocalPlayerId))
            {
                var r = Row();
                r.AddChild(Text($"{NameOfPlayer(m)} – {TeamRules.RankOf(own, m)}", 15, UiTheme.Text));
                if (leader) Btn(r, "Zum Anführer machen", () => ConfirmPanel.Ask(this, $"{NameOfPlayer(m)} zum Anführer machen?",
                    "Du gibst die Leitung des Clans ab. Zurück bekommst du sie nur, wenn der neue Anführer sie dir gibt.", "Leitung abgeben", () => Send(new DiplomacyCommand("leader", Target: m)))); // 0.49
                if (manage && !TeamRules.IsLeader(own, m)) Btn(r, "Aus dem Clan entfernen", () => ConfirmPanel.Ask(this, $"{NameOfPlayer(m)} aus dem Clan entfernen?",
                    "Wer entfernt wird, verliert den Zugriff auf Dorf, Lager und Forschung des Clans und kommt nur mit einer neuen Einladung zurück.", "Entfernen", () => Send(new DiplomacyCommand("kick", Target: m)))); // 0.49
            }
            foreach (string q in own.Requests)
            {
                var r = Row();
                r.AddChild(Text($"{NameOfPlayer(q)} möchte beitreten", 15, UiTheme.AccentHover));
                Btn(r, "Aufnehmen", () => Send(new DiplomacyCommand("accept-request", Target: q)), manage);
                Btn(r, "Ablehnen", () => Send(new DiplomacyCommand("decline-request", Target: q)), manage);
            }
            var row = Row();
            Btn(row, "Zum Clan reisen", () => Send(new DiplomacyCommand("travel")));
            Btn(row, "Clan verlassen", () => ClanMoveAsk.Leave(this, _session, LocalPlayerId)); // 0.49: with numbers
            if (leader)
                Btn(row, own.MembersMayAll ? "Mitglieder dürfen alles: an" : "Mitglieder dürfen alles: aus",
                    () => Send(new DiplomacyCommand("setting", Name: own.MembersMayAll ? "all-off" : "all-on")));
            ColorRow("Clanfarbe:", TeamLook.PaletteIndex(mine, _teams), mine, // 0.42
                c => Send(new DiplomacyCommand("color", Name: c.ToString(System.Globalization.CultureInfo.InvariantCulture))), manage);
            var inv = Row();
            foreach (var p in PlayerList.Where(p => p.NetId != Me && TeamOfInfo(p) != mine))
            {
                bool invited = own.Invites.Contains(p.PlayerId);
                Btn(inv, invited ? $"{p.Name} eingeladen" : $"{p.Name} einladen", () => Send(new DiplomacyCommand("invite", Player: p.NetId)), !invited && manage);
            }
        }

        // Other factions.
        var others = _teams.AllTeams().Where(t => t != mine && (t != VillageRules.DefaultTeam || PlayerList.Any(p => TeamOfInfo(p) == t))).ToList();
        if (others.Count > 0) Section("Andere Clans");
        foreach (int t in others)
        {
            var rel = _teams.RelationOf(mine, t);
            var stance = _teams.Stance(mine, t);
            var team = _teams.Get(t);
            string who = team == null ? "" : " – " + (team.Ai != null ? AiVillageRules.Summary(team.Ai) // 0.47: KI-Dorf, Zeitalter, Stärke
                : team.Members.Count == 0 ? "verlassen" : string.Join(", ", team.Members.Select(NameOfPlayer)));
            var row = Row();
            row.AddChild(Text($"{_teams.NameOf(t)}{who}", 16, UiTheme.Text, bold: true));
            row.AddChild(Text(DiplomacyRules.StanceText(stance), 15, StanceColor(stance)));
            if (team?.Ai != null) Line(AiVillageRules.Details(team.Ai), UiTheme.TextDim, 14); // 0.47
            if (team?.Ai != null) AiRows47(t, team, mine); // 0.47 package E: relation, trade, gifts (DiplomacyWindow.AiVillage47.cs)
            bool theyPropose = rel?.ProposedBy == t && rel.Proposal != null;
            bool iPropose = rel?.ProposedBy == mine && rel.Proposal != null;
            var acts = Row();
            if (team != null && team.Ai == null && multi && !team.Members.Contains(LocalPlayerId) && !team.Invites.Contains(LocalPlayerId))
            {
                bool asked = team.Requests.Contains(LocalPlayerId);
                if (ClanRules.IsAbandoned(team)) // 0.43: a resting clan takes back its former members only
                {
                    bool former = ClanRules.IsFormerMember(team, LocalPlayerId);
                    Btn(row, former ? "Zurückkehren" : "Verlassen – kein Beitritt", () => ClanMoveAsk.Join(this, _session, LocalPlayerId, team, new DiplomacyCommand("request", t, Travel: true)), former); // 0.51: asks first
                }
                else Btn(row, asked ? "Anfrage gesendet" : "Beitritt anfragen", () => Send(new DiplomacyCommand("request", t, Travel: true)), !asked);
            }
            if (stance == DiplomacyStance.Neutral)
            {
                if (theyPropose) { Btn(acts, "Bündnis annehmen", () => Send(new DiplomacyCommand("accept", t))); Btn(acts, "Ablehnen", () => Send(new DiplomacyCommand("decline", t))); }
                else Btn(acts, iPropose ? "Bündnis vorgeschlagen" : "Bündnis vorschlagen", () => Send(new DiplomacyCommand("alliance", t)), !iPropose);
                acts.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill })); // 0.49: apart from the friendly ones, and it asks
                ConfirmPanel.Danger(Btn(acts, "Krieg erklären", () => AskWar(t)));
            }
            else if (stance == DiplomacyStance.Alliance)
            {
                acts.AddChild(Text("Lager: " + StockText(t), 14, UiTheme.TextDim));
                acts.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }));
                Btn(acts, "Bündnis beenden", () => ConfirmPanel.Ask(this, $"Das Bündnis mit {_teams.NameOf(t)} beenden?",
                    "Beide Clans sind danach neutral: keine gemeinsame Verteidigung und kein Blick mehr in das Lager des anderen.\nEin neues Bündnis braucht wieder die Zustimmung beider Seiten.",
                    "Bündnis beenden", () => Send(new DiplomacyCommand("peace", t))));
            }
            else
            {
                if (theyPropose) { Btn(acts, "Frieden annehmen", () => Send(new DiplomacyCommand("accept", t))); Btn(acts, "Ablehnen", () => Send(new DiplomacyCommand("decline", t))); }
                else Btn(acts, iPropose ? "Frieden angeboten" : "Frieden anbieten", () => Send(new DiplomacyCommand("peace", t)), !iPropose);
            }
        }

        // Trade.
        var partners = PlayerList.Where(p => p.NetId != Me && TeamOfInfo(p) != mine && _teams.Stance(mine, TeamOfInfo(p)) != DiplomacyStance.War).ToList();
        var trades = _teams.Data.Trades.Where(o => o.FromTeam == mine || o.ToTeam == mine).ToList(); // 0.30: the whole clan's offers
        var carried = Carried();
        if (partners.Count > 0 || trades.Count > 0)
        {
            Section("Handel");
            var hint = Text(TradeGoods.TextSource, 14, UiTheme.TextDim);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            hint.CustomMinimumSize = new Vector2(740, 0);
            _body.AddChild(hint);
            Line("Dabei: " + TradeGoods.AvailableText(carried, TradeGoods.Tradeable), UiTheme.Text, 15);
        }
        foreach (var o in trades)
        {
            var row = Row();
            if (o.ToTeam == mine)
            {
                var missing = o.Want.Where(w => (carried.TryGetValue(w.Item, out var c) ? c.Hero + c.Workers : 0) < w.Count).Select(w => DiplomacyRules.ItemName(w.Item)).ToList();
                row.AddChild(Text($"{NameOfNet(o.FromNet)} bietet {DiplomacyRules.LinesText(o.Give)} für {DiplomacyRules.LinesText(o.Want)}"
                                  + (missing.Count > 0 ? $" – dir fehlt dabei: {string.Join(", ", missing)}" : ""), 15, missing.Count > 0 ? UiTheme.Warning : UiTheme.AccentHover));
                Btn(row, "Annehmen", () => Send(new TradeCommand("accept", o.Id)));
                Btn(row, "Ablehnen", () => Send(new TradeCommand("decline", o.Id)));
            }
            else
            {
                row.AddChild(Text($"{(o.FromNet == Me ? "" : NameOfNet(o.FromNet) + " ")}an {NameOfNet(o.ToNet)}: {DiplomacyRules.LinesText(o.Give)} für {DiplomacyRules.LinesText(o.Want)} (wartet)", 15, UiTheme.TextDim));
                Btn(row, "Zurückziehen", () => Send(new TradeCommand("cancel", o.Id)));
            }
        }
        if (partners.Count > 0)
        {
            if (_tradeTo == null || partners.All(p => p.PlayerId != _tradeTo)) _tradeTo = partners[0].PlayerId;
            var stock = carried.Where(kv => kv.Value.Hero + kv.Value.Workers > 0 && TradeGoods.Tradeable(kv.Key)).Select(kv => kv.Key).ToList(); // 0.31: carried goods only
            var wants = ItemDatabase.All.Where(d => VillageRules.CanDeposit(d.Id)).Select(d => d.Id).OrderBy(k => k).ToList();
            if (_giveItem == null || _giveItem != "" && !stock.Contains(_giveItem)) _giveItem = stock.FirstOrDefault() ?? "";
            if (_wantItem == null || _wantItem != "" && !wants.Contains(_wantItem)) _wantItem = wants.Contains("item.stone") ? "item.stone" : wants.FirstOrDefault();
            var row = Row();
            row.AddChild(Text("Handel mit", 15, UiTheme.Text));
            row.AddChild(Choice(partners.Select(p => (p.PlayerId, p.Name)).ToList(), _tradeTo, v => _tradeTo = v));
            row.AddChild(Text("gib", 15, UiTheme.Text));
            // 0.49: the same amount selector as everywhere; at most what is there. "nichts" makes it a request or a gift.
            int Carries(string k) => k != null && carried.TryGetValue(k, out var c) ? c.Hero + c.Workers : 0;
            var giveAmount = Amount(_giveCount, Carries(_giveItem), v => _giveCount = v);
            row.AddChild(giveAmount);
            row.AddChild(Choice(stock.Select(k => (k, $"{DiplomacyRules.ItemName(k)} ({Carries(k)} dabei)")).Append(("", "nichts")).ToList(), _giveItem, v =>
            {
                _giveItem = v;
                giveAmount.SetMax(Carries(v));
                _giveCount = giveAmount.Value;
            }));
            if (stock.Count == 0) row.AddChild(Text("(du trägst nichts zum Handeln)", 14, UiTheme.Warning));
            var row2 = Row();
            row2.AddChild(Text("und verlange", 15, UiTheme.Text));
            var wantAmount = Amount(_wantCount, _wantItem == "" ? 0 : MaxWant, v => _wantCount = v);
            row2.AddChild(wantAmount);
            row2.AddChild(Choice(wants.Select(k => (k, DiplomacyRules.ItemName(k))).Append(("", "nichts (Geschenk)")).ToList(), _wantItem, v =>
            {
                _wantItem = v;
                wantAmount.SetMax(v == "" ? 0 : MaxWant);
                _wantCount = wantAmount.Value;
            }));
            Btn(row2, "Angebot senden", () =>
            {
                var to = partners.FirstOrDefault(p => p.PlayerId == _tradeTo);
                if (to == null) return;
                var give = !string.IsNullOrEmpty(_giveItem) && _giveCount > 0 ? new List<ItemStack> { new(_giveItem, _giveCount) } : new List<ItemStack>();
                var want = !string.IsNullOrEmpty(_wantItem) && _wantCount > 0 ? new List<ItemStack> { new(_wantItem, _wantCount) } : new List<ItemStack>();
                Send(new TradeCommand("offer", To: to.NetId, Give: give, Want: want));
            });
        }
        ShownText = string.Join("\n", _shown);
    }

    string StockText(int team)
    {
        var items = _session?.Village?.Of(team);
        if (items == null || items.Count == 0) return "leer";
        return string.Join(", ", items.Where(kv => kv.Value > 0 && ItemDatabase.Get(kv.Key) != null).OrderByDescending(kv => kv.Value).Take(6)
            .Select(kv => ItemDatabase.Amount(kv.Key, kv.Value)));
    }

    static Color StanceColor(DiplomacyStance s) => s switch
    {
        DiplomacyStance.Alliance => MapColors.ColorHelp ? MapPaint.Good : new Color(0.45f, 0.85f, 0.45f), // 0.49 colour help
        DiplomacyStance.War => MapColors.ColorHelp ? MapPaint.Bad : new Color(0.95f, 0.4f, 0.35f),
        _ => UiTheme.TextDim,
    };

    void Section(string text)
    {
        _body.AddChild(UiTheme.Spacer(2));
        _body.AddChild(Text(text, 18, UiTheme.AccentHover, bold: true));
    }

    void Line(string text, Color color, int size) => _body.AddChild(Text(text, size, color));

    Label Text(string text, int size, Color color, bool bold = false)
    {
        _shown.Add(text);
        var l = CraftingStyle.Text(text, size, color, bold);
        l.AutowrapMode = TextServer.AutowrapMode.Off;
        return l;
    }

    HBoxContainer Row()
    {
        var r = UiTheme.HBox(8);
        _body.AddChild(r);
        return r;
    }

    Button Btn(HBoxContainer row, string text, Action act, bool enabled = true)
    {
        _shown.Add($"[{text}]");
        var b = CraftingStyle.SmallButton(text, 0, 32, 15);
        b.Disabled = !enabled;
        b.Pressed += () => act();
        row.AddChild(b);
        return b;
    }

    OptionButton Choice(List<(string Key, string Name)> options, string selected, Action<string> changed)
    {
        var o = new OptionButton { CustomMinimumSize = new Vector2(150, 32) };
        for (int i = 0; i < options.Count; i++)
        {
            o.AddItem(options[i].Name, i);
            if (options[i].Key == selected) o.Select(i);
        }
        o.ItemSelected += i => changed(options[(int)i].Key);
        _choices.Add(o);
        return o;
    }

    /// <summary>0.49: most that can be asked for at once.</summary>
    const int MaxWant = 500;

    static AmountSelector Amount(int value, int max, Action<int> changed)
    {
        var s = new AmountSelector();
        s.SetMax(max);
        s.SetValue(value);
        s.Changed += changed;
        return s;
    }
}
