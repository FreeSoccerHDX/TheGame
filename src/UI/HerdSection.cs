using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.14 animal husbandry: the herd part of the building window (StorageWindow) of a pasture or chicken coop.
/// Shows "Schafe 4 / 8", the grass of the pasture, when the next animal comes and what the herd gives; the
/// switch "Überschuss schlachten" and "Schaf kaufen (30 Nahrung)" send HerdCommand. Hidden for other buildings.
/// </summary>
public partial class HerdSection : PanelContainer
{
    readonly Label _count;
    readonly Label _detail;
    readonly CheckBox _slaughter;
    readonly Button _buy;
    WorldSession _session;
    long _buildingId;
    double _update;
    bool _setting;

    public HerdSection()
    {
        Name = "Herd";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(6);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        _count = CraftingStyle.Text("", 18, UiTheme.Text, bold: true);
        col.AddChild(_count);
        _detail = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.CustomMinimumSize = new Vector2(220, 0);
        col.AddChild(_detail);
        _slaughter = new CheckBox { Text = "Überschuss schlachten", FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
        _slaughter.AddThemeFontSizeOverride("font_size", 14);
        _slaughter.Toggled += on =>
        {
            if (_setting) return;
            Send(new HerdCommand(_buildingId, Slaughter: on));
        };
        col.AddChild(_slaughter);
        _buy = CraftingStyle.SmallButton("Kaufen", 0, 30, 14);
        _buy.Pressed += () => Send(new HerdCommand(_buildingId, Buy: true));
        col.AddChild(_buy);
    }

    /// <summary>Text of the count line (tests).</summary>
    public string CountText => _count.Text;
    /// <summary>Text of the detail line (tests).</summary>
    public string DetailText => _detail.Text;
    public bool SlaughterOn => _slaughter.ButtonPressed;

    /// <summary>Shows the herd of a building (hidden for other buildings).</summary>
    public void Show(Building b, WorldSession session)
    {
        _session = session;
        var k = HerdRules.KindOf(b?.Def);
        Visible = k != null && b.Construction == null;
        _buildingId = Visible ? b.Id : 0;
        if (!Visible) return;
        var h = b.Food?.Herd ?? HerdRules.Initial(k);
        _count.Text = $"{k.Animals} {h.Count} / {k.Capacity}";
        string ground = $"{k.Ground}: {HerdRules.GrassStep(h, k) * 10} %" + (HerdRules.Fed(h) ? "" : " – hungrig, Getreide als Futter hilft");
        double birth = HerdRules.SecondsToBirth(h, k);
        string growth = h.Count >= HerdRules.Limit(h, k) ? "Herde voll" + (h.Slaughter ? " – der Hirte schlachtet den Überschuss" : "")
            : h.Count < 2 ? "Zu wenige Tiere für Nachwuchs"
            : double.IsNaN(birth) ? "Kein Nachwuchs (hungrig)"
            : $"Nachwuchs in {CraftingStyle.Seconds(birth)}";
        string product = $"{ItemDatabase.NameOf(k.Product)}: 1 je {k.Animal} alle {k.ProductSeconds:0} s (mit Hirte)"
            + (VillageRules.IsFood(k.Product) ? $" · {VillageRules.FoodValue(k.Product)} Nahrung pro Stück" : ""); // 0.36
        _detail.Text = $"{ground}\n{growth}\n{product}";
        _setting = true;
        _slaughter.ButtonPressed = h.Slaughter;
        _setting = false;
        _slaughter.TooltipText = $"Wächst die Herde über {k.Capacity}, schlachtet der Hirte das überzählige Tier ({k.MeatPerAnimal} Fleisch, {DisplayTexts.FoodPerPiece(HerdRules.Meat)}).";
        _buy.Text = $"{k.Animal} kaufen ({k.BuyCost} Nahrung)";
        string missing = PayRules.Missing(HerdRules.BuyPrice(k), PaySource.Of(session?.Village, VillageRules.TeamOf(b), session?.Inventory)); // 0.39
        _buy.Disabled = h.Count >= k.Capacity || missing != null;
        _buy.TooltipText = h.Count >= k.Capacity ? $"Kein Platz für weitere {k.Animals}" : "Kosten:\n" + UiTables.Rich(TableRules.CostRows(HerdRules.BuyPrice(k), PaySource.Of(session?.Village, VillageRules.TeamOf(b), session?.Inventory).Have));
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (!Visible || _session == null) return;
        _update -= delta;
        if (_update > 0) return;
        _update = 0.5; // the countdown
        Show(_session.Buildings?.Get(_buildingId), _session);
    }

    void Send(GameCommand command)
    {
        if (_session?.Actions == null || _buildingId == 0) return;
        _session.Actions.Send(command);
        AudioManager.Play(Sfx.UiClick);
    }
}
