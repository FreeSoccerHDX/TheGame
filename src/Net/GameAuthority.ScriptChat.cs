using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.31 script API for chat commands and rich chat (docs/MODDING.md "Chat-Befehle"):
//   game.register_command({ name = "tanz", description = "…", usage = "/tanz [Stil]", aliases = {"dance"},
//                           permission = "mymod.command.tanz", public = true,
//                           args = { { name = "Stil", options = {"wild", "ruhig"}, optional = true } } },
//                         function(player, args) … return "Antwort" end)
//     Registers /tanz for the mod. The permission must start with "<modid>." (default "<modid>.command.<name>");
//     public = true lets every player use it unless a group denies it. The handler gets the player table
//     { id = netId, name = "Udo" } and the argument list; a returned text is the reply (error with a second value true).
//   game.chat(parts [, player]) sends a line to everybody or one net id: parts is a text or a list of part tables
//     { text = "…", color = "#e8c860" | "gold", bold = true, italic = true, hover = "…",
//       click = "url" | "run" | "suggest" | "copy", value = "https://…" | "/hilfe" | "…" }.
//     Scripts cannot make "run as server" parts.
public sealed partial class GameAuthority
{
    /// <summary>Most commands one mod may register.</summary>
    public const int ScriptCommandLimit = 16;

    void InstallChatApi(ScriptUnit unit, ScriptTable g)
    {
        string mod = unit.Source.ModId;
        void Def(string name, Func<ScriptVm, object[], object[]> body) => g.Set(name, ScriptVm.Fn("game." + name, body));

        Def("register_command", (v, a) =>
        {
            Scripts.CountAction("register_command");
            var t = ScriptVm.TableArg(a, 0, "game.register_command");
            var fn = ScriptVm.Arg(a, 1) as ScriptFunction ?? throw new ScriptError("game.register_command: Argument 2 muss eine Funktion sein");
            string name = Str(t, "name") ?? throw new ScriptError("game.register_command: name fehlt");
            if (Commands.All.Count(c => string.Equals(c.Owner, mod, StringComparison.OrdinalIgnoreCase)) >= ScriptCommandLimit && Commands.Find(name)?.Owner != mod)
                throw new ScriptError($"game.register_command: höchstens {ScriptCommandLimit} Befehle je Mod");
            var args = new List<CommandArg>();
            if (t.Get("args") is ScriptTable at)
                for (int i = 1; i <= Math.Min(at.Length, 8); i++)
                    if (at.Get((double)i) is ScriptTable x)
                        args.Add(new CommandArg(Str(x, "name") ?? $"Arg{i}", Str(x, "completer"), ScriptVm.Truthy(x.Get("optional")),
                            x.Get("options") is ScriptTable ot ? List(ot, 40) : null, ScriptVm.Truthy(x.Get("rest"))));
            var spec = new CommandSpec
            {
                Name = name,
                Aliases = t.Get("aliases") is ScriptTable al ? List(al, 4) : new List<string>(),
                Usage = Str(t, "usage") ?? "/" + name,
                Description = Str(t, "description") ?? "",
                Details = Str(t, "details") ?? "",
                Permission = Str(t, "permission"),
                Public = ScriptVm.Truthy(t.Get("public")),
                Args = args,
                Owner = mod,
                Handler = ctx => RunScriptCommand(unit, fn, ctx),
            };
            string problem = Commands.Register(spec);
            if (problem != null) throw new ScriptError("game.register_command: " + problem);
            Acted(unit, "register_command", $"/{name} ({Commands.Find(name)?.Permission})");
            return ScriptVm.One(true);
        });

        Def("chat", (v, a) =>
        {
            Scripts.CountAction("chat");
            var parts = new List<ChatPart>();
            var first = ScriptVm.Arg(a, 0);
            if (first is string s) parts.Add(new ChatPart(s));
            else if (first is ScriptTable list)
            {
                for (int i = 1; i <= Math.Min(list.Length, ChatParts.MaxParts); i++)
                {
                    v.Charge(2);
                    if (list.Get((double)i) is string ps) parts.Add(new ChatPart(ps));
                    else if (list.Get((double)i) is ScriptTable p)
                        parts.Add(new ChatPart(Str(p, "text") ?? "", Str(p, "color"), ScriptVm.Truthy(p.Get("bold")), ScriptVm.Truthy(p.Get("italic")),
                            Str(p, "hover"), ClickOf(Str(p, "click")), Str(p, "value")));
                }
            }
            else throw new ScriptError("game.chat: Argument 1 muss ein Text oder eine Liste von Teilen sein");
            int to = ScriptVm.Arg(a, 1) == null ? -1 : (int)ScriptVm.NumArg(a, 1, "game.chat");
            if (to >= 0 && !_players.ContainsKey(to)) return ScriptVm.One(false);
            string text = SendChat(to, ChatParts.Clean(parts), ChatKind.Server, unit.ModName);
            Acted(unit, "chat", $"{(to < 0 ? "all" : "#" + to)} '{text}'");
            return ScriptVm.One(text.Length > 0);
        });
    }

    static ChatClick ClickOf(string s) => (s ?? "").ToLowerInvariant() switch
    {
        "url" or "open_url" => ChatClick.OpenUrl,
        "run" or "run_command" => ChatClick.Run,
        "suggest" or "suggest_command" => ChatClick.Suggest,
        "copy" or "copy_to_clipboard" => ChatClick.Copy,
        _ => ChatClick.None,
    };

    static string Str(ScriptTable t, string key) => t.Get(key) switch
    {
        string s => s,
        double d => ScriptVm.NumberText(d),
        _ => null,
    };

    static List<string> List(ScriptTable t, int max)
    {
        var list = new List<string>();
        for (int i = 1; i <= Math.Min(t.Length, max); i++)
            if (t.Get((double)i) is string s) list.Add(s);
            else if (t.Get((double)i) is double d) list.Add(ScriptVm.NumberText(d));
        return list;
    }

    (string Reply, bool Error) RunScriptCommand(ScriptUnit unit, object fn, CommandContext ctx)
    {
        if (Scripts == null || unit.Disabled) return ($"/{ctx.Line.Split(' ')[0].TrimStart('/')} ist abgeschaltet (Skript „{unit.ModName}“ läuft nicht).", true);
        var r = Scripts.Invoke(unit, fn, vm =>
        {
            var player = ScriptObject(vm, ("id", ctx.NetId), ("name", ctx.Name));
            var args = vm.NewTable();
            for (int i = 0; i < ctx.Args.Count; i++) vm.Put(args, i + 1, ctx.Args[i]);
            return new object[] { player, args };
        }, $"im Befehl {ctx.Line.Split(' ')[0]}");
        if (r == null) return ($"Der Befehl ist fehlgeschlagen (Skript „{unit.ModName}“ wurde abgeschaltet).", true);
        string reply = r.Length > 0 && r[0] != null ? CleanNotice(ScriptVm.ToText(r[0])) : "";
        bool error = r.Length > 1 && ScriptVm.Truthy(r[1]);
        return (reply, error);
    }
}
