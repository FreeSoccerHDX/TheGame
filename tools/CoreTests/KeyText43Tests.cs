using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.43 key texts: "{key:action}" placeholders (KeyText) resolve to the current binding; every placeholder in the
/// sources and data names a real input action; wiki, loading tips and tooltips name no fixed keys; "Umschalt"/"Strg".
/// </summary>
public static class KeyText43Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("key texts 0.43: {key:action} resolves to the binding, unbound and unknown cases, several in one text", Resolve);
        add("key texts 0.43: every {key:…} in src and data names an action of InputSetup", KnownActions);
        add("key texts 0.43: wiki, loading tips and troop tooltips name no fixed keys; Umschalt/Strg instead of Shift/Ctrl", NoFixedKeys);
    }

    static readonly Dictionary<string, string> Defaults = new()
    {
        ["troop_stance"] = "V", ["troop_hold"] = "G", ["troop_patrol"] = "T", ["select"] = "Linksklick", ["command"] = "Rechtsklick",
        ["move_sprint"] = "Umschalt", ["toggle_inventory"] = "E", ["cam_rot_left"] = "",
    };

    static string Bind(string action) => Defaults.TryGetValue(action, out var k) ? k : "X";

    static void Resolve()
    {
        Assert.Equal("Taste V wechselt die Haltung.", KeyText.Resolve("Taste {key:troop_stance} wechselt die Haltung.", Bind), "one placeholder");
        Assert.Equal("Rechtsklick: hin · T Patrouille · G Stellung", KeyText.Resolve("{key:command}: hin · {key:troop_patrol} Patrouille · {key:troop_hold} Stellung", Bind), "several");
        Assert.Equal("drehen: " + KeyText.Unbound, KeyText.Resolve("drehen: {key:cam_rot_left}", Bind), "unbound action");
        Assert.Equal("Taste [troop_stance]", KeyText.Resolve("Taste {key:troop_stance}", null), "no input system: the action name");
        Assert.Equal("", KeyText.Resolve(null, Bind), "null text");
        const string plain = "Kein Platzhalter {name} hier";
        Assert.True(ReferenceEquals(plain, KeyText.Resolve(plain, Bind)), "a text without {key: comes back unchanged");
        Assert.Equal("{key:} bleibt", KeyText.Resolve("{key:} bleibt", Bind), "malformed placeholder is left alone");
        Assert.True(KeyText.HasPlaceholder("{key:} bleibt") && !KeyText.HasPlaceholder("Taste V"), "HasPlaceholder");
        Assert.True(KeyText.Actions("{key:a_1} und {key:b}").SequenceEqual(new[] { "a_1", "b" }), "Actions lists the names in order");
        var wasd = new Dictionary<string, string> { ["move_forward"] = "W", ["move_left"] = "A", ["move_back"] = "S", ["move_right"] = "D" };
        Assert.Equal("WASD laufen", KeyText.Resolve("{key:move} laufen", a => wasd.GetValueOrDefault(a, "")), "{key:move}: single letters run together");
        wasd["move_forward"] = "Pfeil hoch";
        Assert.Equal("Pfeil hoch/A/S/D laufen", KeyText.Resolve("{key:move} laufen", a => wasd.GetValueOrDefault(a, "")), "{key:move}: longer names joined with /");
        Assert.Equal(KeyText.Unbound, KeyText.Resolve("{key:move}", _ => ""), "{key:move}: all unbound");

        // The global describer (set by InputSetup.Register in the game) is used by Resolve(text) and the troop tips.
        var old = KeyText.Describer;
        try
        {
            KeyText.Describer = Bind;
            Assert.True(MilitaryRules.StanceTip(TroopStance.Defend).EndsWith("Taste V wechselt die Haltung."), "stance tip: " + MilitaryRules.StanceTip(TroopStance.Defend));
            Assert.True(MilitaryRules.HoldTip.StartsWith("Stellung halten (Taste G)"), "hold tip: " + MilitaryRules.HoldTip);
            Assert.True(MilitaryRules.PatrolTip.Contains("mit Linksklick die Wegpunkte") && MilitaryRules.PatrolTip.Contains("\nRechtsklick oder Eingabe"), "patrol tip: " + MilitaryRules.PatrolTip);
            KeyText.Describer = a => a == "troop_stance" ? "Num 5" : Bind(a);
            Assert.True(MilitaryRules.StanceTip(TroopStance.Flee).Contains("Taste Num 5 wechselt"), "a rebound key shows up");
        }
        finally
        {
            KeyText.Describer = old;
        }
    }

    static string Root => Path.GetFullPath(Path.Combine(Program.DataFolder, ".."));

    /// <summary>Action names of InputSetup.Actions, read from its source (InputSetup itself needs Godot).</summary>
    static HashSet<string> ActionNames()
    {
        string src = File.ReadAllText(Path.Combine(Root, "src", "Core", "InputSetup.cs"));
        var set = new HashSet<string>(Regex.Matches(src, "new\\(\"([a-z0-9_]+)\", \"").Select(m => m.Groups[1].Value));
        Assert.True(set.Count >= 30 && set.Contains("troop_stance") && set.Contains("ping"), $"read the actions of InputSetup ({set.Count})");
        return set;
    }

    static IEnumerable<string> TextFiles() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Program.DataFolder, "*.json", SearchOption.AllDirectories));

    static void KnownActions()
    {
        var names = ActionNames();
        names.Add(KeyText.Move); // the four movement keys
        names.Add("action"); // the word in doc comments ("{key:action}")
        int used = 0;
        foreach (var file in TextFiles())
        {
            string text = File.ReadAllText(file);
            foreach (string a in KeyText.Actions(text))
            {
                used++;
                Assert.True(names.Contains(a), $"{Path.GetFileName(file)}: {{key:{a}}} is no input action");
            }
        }
        Assert.True(used >= 40, $"the placeholders are in use ({used})");
    }

    static readonly Regex FixedKey = new(@"(Taste [A-Z0-9.,](?![a-zäöü])|\((?:Taste )?[A-Z]\)|\bF[12]\b|\bWASD\b)", RegexOptions.CultureInvariant);
    static readonly Regex Literal = new("\"(?:[^\"\\\\\\n]|\\\\.)*\"", RegexOptions.CultureInvariant);

    static void NoFixedKeys()
    {
        Program.LoadRealData();
        WikiDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "wiki.json")));
        foreach (var e in WikiDatabase.All.Where(e => e.Source == null))
        {
            Assert.False(FixedKey.IsMatch(e.Text), $"{e.Id}: fixed key in the wiki text ({FixedKey.Match(e.Text).Value})");
            string shown = KeyText.Resolve(e.Text, Bind);
            Assert.False(KeyText.HasPlaceholder(shown), $"{e.Id}: placeholder left after resolving");
        }
        var keys = WikiDatabase.Get("wiki.keys");
        Assert.True(keys != null && keys.Text.Contains("{key:troop_stance}") && keys.Text.Contains("{key:ping}"), "the key page uses placeholders");

        // Loading tips (string literals of LoadingScreen.cs) and the troop texts: no fixed keys, no stale ones.
        foreach (var name in new[] { "UI/LoadingScreen.cs", "World/UnitControlTroops.cs", "UI/UnitStanceGroup.cs", "Game/Military.cs" })
        {
            string src = File.ReadAllText(Path.Combine(Root, "src", name));
            foreach (Match m in Literal.Matches(src))
            {
                string s = m.Value;
                if (s.Contains("Direktsteuerung") || FixedKey.IsMatch(s)) Assert.True(false, $"{name}: fixed or stale key in {s}");
            }
        }

        // German key names in player texts: string literals of src/UI and src/Game (comments and log lines excluded).
        foreach (var dir in new[] { "UI", "Game" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "src", dir), "*.cs"))
            {
                foreach (string line in File.ReadLines(file))
                {
                    string t = line.TrimStart();
                    if (t.StartsWith("//") || t.Contains("GD.Print")) continue;
                    foreach (Match m in Literal.Matches(line))
                        Assert.False(Regex.IsMatch(m.Value, @"\b(Shift|Ctrl)\b"), $"{Path.GetFileName(file)}: Umschalt/Strg instead of {m.Value}");
                }
            }
        }
    }
}
