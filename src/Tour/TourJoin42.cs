using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.42 checks of agent E: the guest's wall line preview, typing does not move the hero, clan colour and the banners
// of the town centres. MP role "pw" (group join42 of tools/mp_test.ps1: a password server), tour step "typing42".
public partial class Main
{
    bool _join42Done;

    /// <summary>
    /// MP role "pw" (joined with a password): a palisade line dragged on the guest shows its preview (also after the
    /// pieces were freed as by a new world); typing into the clan name field does not move the hero; a clan founded
    /// with a colour shows it on its town centre's banner ("Dein Clan „…“"), the colour can be changed and a colour of
    /// another team is refused. Prints "[mp] join42: … ok=…".
    /// </summary>
    async Task MpJoin42()
    {
        try
        {
            await MpLinePreview42();
            if (!InGame) return;
            await MpTyping42();
            if (!InGame) return;
            await MpClanColour42();
        }
        finally
        {
            _join42Done = true;
        }
    }

    async Task MpLinePreview42()
    {
        var p = _world.Player;
        var menu = _hud.Build;
        _session.Actions.Send(new DebugGrantCommand("item.wood", 60));
        var rig = _world.Rig;
        rig.ZoomTo(30f, 58f);
        rig.SnapToTarget();
        await Wait(0.5);
        await WaitUntil(() => !InGame || _world.Terrain.IsSettled, 20);
        if (!InGame) return;
        var cam = GetViewport().GetCamera3D();
        Vector2 Screen(double x, double z)
        {
            float g = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, x, z), 0f);
            return cam.UnprojectPosition(new Vector3((float)(x - _world.OriginX), g, (float)(z - _world.OriginZ)));
        }
        int x0 = (int)Math.Floor(p.WorldX) - 3, z0 = (int)Math.Floor(p.WorldZ) + 4, x1 = x0 + 5;
        async Task<(int All, int Visible)> Drag()
        {
            menu.PointerOverride = Screen(x0 + 0.5, z0 + 0.5);
            await Frames(3);
            menu.BeginWallLine(x0, z0);
            menu.PointerOverride = Screen(x1 + 0.5, z0 + 0.5);
            await Frames(4);
            return (menu.WallPreviewCount, menu.WallPreviewVisible);
        }
        menu.Open();
        menu.Select(DefenseRules.Palisade);
        await Frames(2);
        var first = await Drag();
        menu.PointerOverride = null;
        menu.Close();
        await Frames(2);
        // As a new world does (a client's world is built again): the pieces under the old view are gone.
        foreach (var n in _world.Buildings.GetChildren().OfType<MeshInstance3D>().Where(n => n.Name.ToString().StartsWith("WallPreview")).ToList())
            n.Free();
        int rebuiltBefore = menu.WallPreviewRebuilt;
        menu.Open();
        menu.Select(DefenseRules.Palisade);
        await Frames(2);
        var second = await Drag();
        int rebuilt = menu.WallPreviewRebuilt - rebuiltBefore;
        menu.PointerOverride = null;
        menu.Close();
        int want = x1 - x0 + 1;
        GD.Print($"[mp] join42: guest line preview {first.All} cells, {first.Visible} pieces seen; after freed pieces {second.All} cells, {second.Visible} seen ({rebuilt} made again) ok={first.All == want && first.Visible >= want && second.All == want && second.Visible >= want && rebuilt > 0}");
    }

    /// <summary>A text field has the keyboard: the move keys do not move the hero; without focus they do.</summary>
    async Task<(double Typing, double Free)> TypingCheck42(LineEdit field)
    {
        var p = _world.Player;
        field.GrabFocus();
        await Frames(2);
        double x = p.WorldX, z = p.WorldZ;
        Input.ActionPress("move_forward");
        await Wait(0.8);
        Input.ActionRelease("move_forward");
        double typing = Dist(x, z, p.WorldX, p.WorldZ);
        field.ReleaseFocus();
        await Frames(2);
        x = p.WorldX;
        z = p.WorldZ;
        Input.ActionPress("move_forward");
        await Wait(0.8);
        Input.ActionRelease("move_forward");
        await Frames(2);
        return (typing, Dist(x, z, p.WorldX, p.WorldZ));
    }

    async Task MpTyping42()
    {
        var win = DiplomacyWindow.Find(_hud);
        win?.Open();
        await Frames(3);
        var field = win?.NameField;
        if (field == null)
        {
            win?.Close();
            GD.Print("[mp] join42: typing: no clan name field ok=False");
            return;
        }
        var (typing, free) = await TypingCheck42(field);
        // The window is rebuilt while it is open (stock, clans): a field typed into stays.
        field.GrabFocus();
        win.MarkDirtyForTest();
        await Frames(3);
        bool kept = IsInstanceValid(field) && field.HasFocus();
        field.ReleaseFocus();
        win.Close();
        GD.Print(Inv($"[mp] join42: typing in the clan name moved the hero {typing:0.00} m, without focus {free:0.00} m, field kept while the window wants a rebuild {kept} ok={typing < 0.05 && free > 0.5 && kept}"));
    }

    async Task MpClanColour42()
    {
        var teams = _session.Teams;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            string me = Core.GameSettings.Current.PlayerId;
            var win = DiplomacyWindow.Find(_hud);
            win?.Open();
            await Frames(2);
            win?.FoundForTest("Rotkappen", 3);
            bool founded = await WaitFor(() => !InGame || teams.TeamOfPlayer(me) != VillageRules.DefaultTeam && TeamLook.PaletteIndex(teams.TeamOfPlayer(me)) == 3, 20);
            int mine = teams.TeamOfPlayer(me);
            var tc = await TownCentreOf42(mine);
            var banners = _world.GetNodeOrNull<TownBanners>("TownBanners");
            await Frames(3);
            string text = tc == null ? null : banners?.TextOf(tc.Id);
            int flag = tc == null ? -1 : banners?.ColorOf(tc.Id) ?? -1;
            var shared = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == VillageRules.DefaultTeam);
            string sharedText = shared == null ? null : banners?.TextOf(shared.Id);
            bool told = notices.Any(n => n.Contains("Rotkappen") && n.Contains("Clanhaus steht"));
            GD.Print($"[mp] join42: clan founded with colour 3 {founded}, banner '{text}' colour {flag}, shared village '{sharedText}', notice with direction {told} ok={founded && text == "Dein Clan „Rotkappen“" && flag == 3 && sharedText == $"{DiplomacyRules.DefaultTeamName} (ohne Clan)" && told}");

            _session.Actions.Send(new DiplomacyCommand("color", Name: "5"));
            bool changed = await WaitFor(() => !InGame || TeamLook.PaletteIndex(mine) == 5, 15);
            await Frames(3);
            int flag2 = tc == null ? -1 : banners?.ColorOf(tc.Id) ?? -1;
            int taken = TeamLook.PaletteIndex(VillageRules.DefaultTeam);
            int before = notices.Count;
            _session.Actions.Send(new DiplomacyCommand("color", Name: taken.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            bool refused = await WaitFor(() => !InGame || notices.Skip(before).Any(n => n.Contains("trägt schon")), 10);
            await Frames(2);
            win?.Close();
            GD.Print($"[mp] join42: colour changed to 5 {changed}, banner colour {flag2}, colour {taken} of the shared village refused {refused}, still {TeamLook.PaletteIndex(mine)} ok={changed && flag2 == 5 && refused && TeamLook.PaletteIndex(mine) == 5}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
        }
    }

    async Task<Building> TownCentreOf42(int team)
    {
        Building tc = null;
        await WaitFor(() => !InGame || (tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team)) != null, 15);
        return tc;
    }

    /// <summary>
    /// Tour step "typing42": a text field with the keyboard focus keeps the move keys from the hero and the camera; a
    /// click into the world takes the focus away. Prints "[auto] typing42: … ok=…".
    /// </summary>
    async Task TourTyping42(string dir)
    {
        if (_world?.Player == null || _hud == null)
        {
            GD.Print("[auto] typing42: setup ok=False");
            return;
        }
        var field = new LineEdit { Name = "Typing42", Position = new Vector2(40, 40), Size = new Vector2(220, 34) };
        _hud.AddChild(field);
        await Frames(2);
        var (typing, free) = await TypingCheck42(field);
        // A press outside the field gives the focus back to the game.
        field.GrabFocus();
        await Frames(1);
        var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(600, 500), GlobalPosition = new Vector2(600, 500) };
        GetNodeOrNull<TextFocus>("TextFocus")?._Input(click);
        await Frames(2);
        bool released = !field.HasFocus() && !TextFocus.Typing;
        field.QueueFree();
        GD.Print(Inv($"[auto] typing42: typing moved the hero {typing:0.00} m, without focus {free:0.00} m, a click outside released the field {released} ok={typing < 0.05 && free > 0.5 && released}"));
    }
}
