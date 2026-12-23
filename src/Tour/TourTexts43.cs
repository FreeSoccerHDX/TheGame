using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.43 package F: key texts. Tour step "texts43".
public partial class Main
{
    /// <summary>
    /// Tour step "texts43": loading tips, the help wiki and the troop texts show the current bindings ("{key:…}" resolved),
    /// no stale keys (Q/E drehen, R/F neigen, V Direktsteuerung, I Inventar), "Umschalt" instead of "Shift"; a rebound key
    /// shows up at once. Prints "[auto] texts43: … ok=…".
    /// </summary>
    async Task TourTexts43(string dir)
    {
        string sprint = InputSetup.DescribeAction("move_sprint", 0, shortForm: true);
        string stance = InputSetup.DescribeAction("troop_stance", 0, shortForm: true);
        string idle = InputSetup.DescribeAction("select_idle_workers");
        bool names = sprint == "Umschalt" && stance == "V" && InputSetup.DescribeAction("ping") == "Q" && idle == "." && InputSetup.CodeFromName(".") == "key:Period";
        GD.Print($"[auto] texts43: key names sprint '{sprint}', stance '{stance}', idle workers '{idle}' (German, signs, defaults) ok={names}");

        // 1) Loading tips: all placeholders resolved, no stale keys, the sprint and stance tips name the bindings.
        var tips = LoadingScreen.ShownTips();
        string[] stale = { "Direktsteuerung", "Mit Q und E", "mit R und F", "Tipp: I öffnet", "Shift", "{key:" };
        var bad = tips.Where(t => stale.Any(t.Contains)).ToList();
        bool tipKeys = tips.Any(t => t.Contains($"Mit {sprint} rennt")) && tips.Any(t => t.StartsWith($"Tipp: {stance} wechselt die Haltung"))
                       && tips.Any(t => t.StartsWith($"Tipp: {InputSetup.DescribeAction("toggle_inventory")} öffnet das Inventar"));
        GD.Print($"[auto] texts43: {tips.Length} loading tips, stale {bad.Count} ('{bad.FirstOrDefault()}'), keys named {tipKeys} ok={bad.Count == 0 && tipKeys && tips.Length >= 15}");

        // 2) The wiki key page as shown: resolved, the current keys, no "Shift".
        var wiki = WikiWindow.Ensure(_hud);
        bool shown = wiki.Show("wiki.keys");
        await Frames(2);
        string text = wiki.ShownText;
        bool wikiOk = shown && !text.Contains("{key:") && !text.Contains("Shift") && text.Contains($"WASD laufen, {sprint} rennen") && text.Contains($"{idle} untätiger Arbeiter")
                      && text.Contains(InputSetup.DescribeAction("ping") + " Signal")
                      && text.Contains($"{InputSetup.DescribeAction("troop_patrol")}/{InputSetup.DescribeAction("troop_hold")}/{stance} Soldaten");
        int unresolved = WikiDatabase.All.Count(e => KeyText.HasPlaceholder(KeyText.Resolve(e.Text)));
        GD.Print($"[auto] texts43: wiki key page resolved {shown}, unresolved entries {unresolved}, '{text.Replace('\n', '|')}' ok={wikiOk && unresolved == 0}");

        // 3) Rebind "troop_stance" to K: wiki, stance tooltip and troop hint follow at once; then the player's keys again.
        var overrides = new Dictionary<string, List<string>>(GameSettings.Current.KeyBindings) { ["troop_stance"] = new() { "key:K" } };
        bool follows;
        try
        {
            InputSetup.ApplyBindings(overrides);
            string k = InputSetup.DescribeAction("troop_stance");
            wiki.Show("wiki.keys", remember: false);
            await Frames(2);
            follows = k == "K" && wiki.ShownText.Contains("/K Soldaten") && MilitaryRules.StanceTip(TroopStance.Defend).Contains("Taste K wechselt")
                      && UnitView.TroopHintText.Contains("K Haltung") && LoadingScreen.ShownTips().Any(t => t.StartsWith("Tipp: K wechselt"));
            await Shot(dir, "texts43_wiki_rebound");
        }
        finally
        {
            InputSetup.ApplyBindings(GameSettings.Current.KeyBindings);
            wiki.Close();
        }
        bool restored = InputSetup.DescribeAction("troop_stance") == stance;
        GD.Print($"[auto] texts43: rebound stance key shows in wiki, tooltip, hint and tips {follows}, restored {restored} ok={follows && restored}");
    }
}
