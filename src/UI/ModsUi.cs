using System;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Roadmap stage 5 in the interface: a quiet "Mods: 1 geladen – Mein Mod 1.0" line in the
/// bottom right corner of the main menu, only with own mods (0.49; tooltip: details and warnings) and the sections "Mods"
/// and "Statistik" in the debug window (F2).
/// </summary>
public static class ModsUi
{
    /// <summary>The menu label (for tests).</summary>
    public static Label MenuLabel { get; private set; }

    public static void Attach(MainMenu menu, DebugPanel debug, Func<WorldSession> session)
    {
        MenuLabel = UiTheme.Label("", 14, UiTheme.TextDim);
        MenuLabel.Name = "ModsInfo";
        MenuLabel.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        MenuLabel.GrowHorizontal = Control.GrowDirection.Begin;
        MenuLabel.GrowVertical = Control.GrowDirection.Begin;
        MenuLabel.OffsetRight = -24;
        MenuLabel.OffsetBottom = -18;
        MenuLabel.HorizontalAlignment = HorizontalAlignment.Right;
        MenuLabel.MouseFilter = Control.MouseFilterEnum.Pass;
        // Readable over bright sand and water of the demo world.
        MenuLabel.AddThemeColorOverride("font_color", UiTheme.Text);
        MenuLabel.AddThemeColorOverride("font_outline_color", new Color(0.02f, 0.05f, 0.07f, 0.85f));
        MenuLabel.AddThemeConstantOverride("outline_size", 5);
        menu.AddChild(MenuLabel);
        RefreshMenuLabel();

        debug.AddLine("Mods", "mods", () => ModLoader.Summary);
        debug.AddLine("Mods", "warnings", () => ModLoader.Warnings.Count == 0 ? null : Plural.Text(ModLoader.Warnings.Count, "{0} Warnung (siehe Log)", "{0} Warnungen (siehe Log)"));
        debug.AddLine("Statistik", "stats", () =>
        {
            var s = session();
            if (s == null) return null;
            return s.Stats == null ? "Statistik wird nur beim Host geführt" : s.Stats.Summary();
        });
        debug.AddLine("Statistik", "entities", () =>
        {
            var s = session();
            return s?.Entities == null ? null : $"Objekte {s.Entities.All.Count} · Ereignisse {GameEvents.Bus.Published}";
        });
    }

    /// <summary>0.18: the mod manager window (main menu "Mods" and "Neue Welt" → "Mods wählen …").</summary>
    public static ModManagerWindow Manager { get; private set; }

    /// <summary>0.18: adds the mod manager to the UI root and connects it to the menu and the new-world dialog.</summary>
    public static void AttachManager(Control root, MainMenu menu, NewWorldDialog newWorld)
    {
        Manager = new ModManagerWindow { Name = "ModManager" };
        ModLoader.Changed += RefreshMenuLabel;
        root.AddChild(Manager);
        bool fromNewWorld = false;
        menu.ModsRequested += () =>
        {
            fromNewWorld = false;
            menu.Visible = false;
            Manager.OpenFromMenu();
        };
        newWorld.ModsRequested += () =>
        {
            fromNewWorld = true;
            newWorld.Visible = false;
            Manager.OpenForNewWorld(newWorld.Mods, newWorld.SetMods);
        };
        Manager.Closed += () =>
        {
            if (fromNewWorld) newWorld.Visible = true;
            else
            {
                menu.Visible = true;
                menu.ShowTop();
            }
            RefreshMenuLabel();
        };
    }

    /// <summary>0.49: the player's own mods, empty without any (then the menu shows no line).</summary>
    public static string MenuText()
    {
        var own = ModLoader.Mods.Where(m => m.Source?.Origin == "user").ToList();
        int broken = ModLoader.Resolution.Entries.Count(e => e.Source?.Origin == "user" && e.Status == ModStatus.Error);
        string errors = broken == 0 ? "" : Plural.Text(broken, "{0} Mod mit Fehlern", "{0} Mods mit Fehlern");
        return own.Count == 0 ? errors : broken == 0 ? ModRules.Summary(own) : $"{ModRules.Summary(own)} · {errors}";
    }

    /// <summary>The menu line after the profile or the loaded set changed.</summary>
    public static void RefreshMenuLabel()
    {
        if (MenuLabel == null) return;
        MenuLabel.Text = MenuText();
        MenuLabel.Visible = MenuLabel.Text.Length > 0;
        MenuLabel.TooltipText = Details();
    }

    /// <summary>Tooltip text: every mod with id, version, description and folder; then the warnings.</summary>
    static string Details()
    {
        var lines = ModLoader.Mods.Select(m => $"{m.Manifest.Name} {m.Manifest.Version} ({m.Id}, {(m.Source.Origin == "res" ? "mitgeliefert" : "Mod-Ordner")}): {m.Manifest.Description}").ToList();
        if (ModLoader.Disabled.Count > 0) lines.Add("Ausgeschaltet: " + string.Join(", ", ModLoader.Disabled.Select(d => d.Name)));
        lines.Add($"Eigene Mods: {ModLoader.UserFolder}");
        int broken = ModLoader.Resolution.Entries.Count(e => e.Status == ModStatus.Error);
        if (broken > 0) lines.Add(Plural.Text(broken, "{0} Mod mit Fehlern – mehr dazu im Hauptmenü unter „Mods“", "{0} Mods mit Fehlern – mehr dazu im Hauptmenü unter „Mods“"));
        foreach (var w in ModLoader.Warnings.Take(8)) lines.Add("Warnung: " + w);
        return string.Join("\n", lines);
    }
}
