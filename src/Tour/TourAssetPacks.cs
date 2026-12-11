using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// 0.18 asset packs (roadmap stage 45) in the single-player tour. The step adds the example pack
// tools/testmods_assets/asset_example as a test folder, switches it on for the running world and off again at the end.
public partial class Main
{
    /// <summary>
    /// Tour step "assetpacks": the example pack is active with version and hash; the flint icon comes from
    /// the pack (blue gem), the chopping sound is the pack's ogg, the Moos-Hütte card in the build menu shows
    /// the pack's icon and the placed hut shows the pack's glb model. Prints "[auto] assetpacks: …" lines and
    /// takes the screenshots "assetpacks_menu" and "assetpacks_model" (icon comparison at the top left).
    /// </summary>
    async Task TourAssetPacks(string dir)
    {
        var p = _world.Player;
        var menu = _hud.Build;
        Control panel = null;
        Building hut = null;
        // The step switches the example pack on for itself (the world's own selection leaves test mods out)
        // and restores the world's mod set at the end, so later steps see the game's own assets again.
        var previous = (ModLoader.WorldSelection(_save) ?? ModLoader.Profile).Clone();
        string scope = ModLoader.ActiveScope;
        bool addedFolder = false;
        try
        {
            if (!ModLoader.Resolution.Entries.Any(e => e.Id == "asset_example"))
                addedFolder = ModLoader.AddTestFolder(ProjectSettings.GlobalizePath(ModAssets.TestModsFolder)) > 0;
            var withPack = previous.Clone();
            withPack.Set("asset_example", true);
            ModLoader.Apply(withPack, scope);
            await Frames(3);

            // ---- the pack
            var pack = AssetPackRegistry.Active.FirstOrDefault(a => a.Id == "asset_example");
            var hutDef = BuildingDatabase.Get("building.asset_hut");
            bool loaded = pack != null && pack.Files == 4 && pack.Version == "1.0" && pack.Hash?.Length == 12 && hutDef != null && ModLoader.Mods.Any(m => m.Id == "asset_example");
            GD.Print($"[auto] assetpacks: pack loaded ok={loaded} ({AssetRules.ListText(AssetPackRegistry.Active)}; {pack?.Files} files; building {hutDef?.Name})");

            // ---- icon override: the game's flint icon vs the one in use
            var baseImg = Image.LoadFromFile(ProjectSettings.GlobalizePath(GameData.IconFolder + "flint.png"));
            var used = GameData.Icon("item.flint");
            var usedImg = used?.GetImage();
            Color gem = usedImg != null && usedImg.GetWidth() >= 128 ? usedImg.GetPixel(92, 96) : new Color();
            Color baseAt = baseImg != null && baseImg.GetWidth() >= 128 ? baseImg.GetPixel(92, 96) : new Color();
            bool iconOk = usedImg != null && gem.B > 0.7f && gem.B > gem.R + 0.2f && !baseAt.IsEqualApprox(gem);
            GD.Print($"[auto] assetpacks: icon override ok={iconOk} (item.flint gem pixel {gem.ToHtml(false)}, game {baseAt.ToHtml(false)})");

            // ---- sound override: chop_wood is the pack's single ogg
            var chop = AudioManager.Instance?.StreamsOf(Sfx.ChopWood) ?? Array.Empty<AudioStream>();
            bool soundOk = chop.Length == 1 && chop[0] is AudioStreamOggVorbis ogg && ogg.GetLength() > 0.1;
            GD.Print($"[auto] assetpacks: sound override ok={soundOk} (chop_wood {chop.Length} stream(s): {string.Join(", ", chop.Select(s => s?.GetType().Name))}, {chop.FirstOrDefault()?.GetLength():0.00} s)");

            // ---- the hut in the build menu (card icon from the pack) and placed (model from the pack)
            if (hutDef == null) return;
            _session.Inventory.Add("item.wood", 6);
            var spot = OpenGround(hutDef, p.WorldX + 6, p.WorldZ + 4, half: 4, maxR: 120, noUnits: true);
            if (spot is { } s)
            {
                int cx = (int)Math.Floor(s.X), cz = (int)Math.Floor(s.Z);
                _world.TeleportPlayer(cx + 0.5, cz - 4.0);
                await Frames(3);
                menu.Open();
                menu.Select(hutDef.Id);
                await Frames(3);
                bool cardShown = menu.VisibleCards.Contains(hutDef.Id);
                await Shot(dir, "assetpacks_menu");
                menu.PlaceAt(cx, cz);
                await Frames(3);
                menu.Close();
                hut = _session.Buildings.All.FirstOrDefault(b => b.Def == hutDef.Id && b.X == cx && b.Z == cz);
                if (hut?.Construction != null) _authority.AddBuildWork(hut.Id, 1000);
                GD.Print($"[auto] assetpacks: build card ok={cardShown} (category {hutDef.Category}, icon {hutDef.Icon})");
            }
            await Frames(4);
            var node = hut != null ? _world.Buildings.NodeOf(hut.Id) : null;
            var model = node?.FindChild("Model", true, false) as Node3D;
            int meshes = model?.FindChildren("*", nameof(MeshInstance3D), true, false).Count ?? 0;
            bool modelOk = hut != null && model != null && model.HasMeta("mod_asset") && meshes >= 3;
            GD.Print($"[auto] assetpacks: model from glb ok={modelOk} (hut #{hut?.Id} at ({hut?.X}, {hut?.Z}), model {model?.Name} with {meshes} meshes, from pack {model?.HasMeta("mod_asset")})");

            // ---- screenshot: the hut and both flint icons side by side
            panel = IconPanel(baseImg != null ? ImageTexture.CreateFromImage(baseImg) : null, used, ModAssets.Icon(hutDef.Id, hutDef.Icon));
            _hud.AddChild(panel);
            if (hut != null)
            {
                var f = hut.GetFootprint();
                _world.TeleportPlayer(f.CenterX + 3.0, f.Z0 - 3.5);
                _world.Rig.RotateTo(Mathf.Pi + 0.4f);
                _world.Rig.ZoomTo(9f, 35f);
                _world.Rig.SnapToTarget();
            }
            await Wait(1.0);
            await Shot(dir, "assetpacks_model");
            var packWarnings = ModLoader.Warnings.Where(w => w.Contains("asset_example") || w.Contains("Asset-Beispiel")).ToList();
            GD.Print($"[auto] assetpacks: no new warnings ok={packWarnings.Count == 0} ({ModLoader.Warnings.Count} mod warnings{(packWarnings.Count > 0 ? ": " + string.Join(" / ", packWarnings) : "")})");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] assetpacks: failed ok=False ({e.GetType().Name}: {e.Message})");
        }
        finally
        {
            panel?.QueueFree();
            // ---- clean up: the hut goes again (later steps want free ground), then the world's own mod set
            if (hut != null && _session?.Buildings.Get(hut.Id) != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(hut.Id));
            if (addedFolder) ModLoader.ClearTestFolders();
            ModLoader.Apply(previous, scope);
        }
        await Frames(3);
        var flint = GameData.Icon("item.flint")?.GetImage();
        Color after = flint != null && flint.GetWidth() >= 128 ? flint.GetPixel(92, 96) : new Color();
        bool restored = !AssetPackRegistry.Active.Any(a => a.Id == "asset_example") && BuildingDatabase.Get("building.asset_hut") == null
                        && !ModLoader.Mods.Any(m => m.Id == "asset_example") && !(after.B > 0.7f && after.B > after.R + 0.2f);
        GD.Print($"[auto] assetpacks: pack off again ok={restored} (active {ModRules.ListText(ModRegistry.Active)}; packs {AssetRules.ListText(AssetPackRegistry.Active)}; flint pixel {after.ToHtml(false)})");
    }

    /// <summary>Small panel: "Spiel" icon, "Asset-Paket" icon and the hut's icon, with German captions.</summary>
    static Control IconPanel(Texture2D game, Texture2D pack, Texture2D hut)
    {
        var box = new PanelContainer { Name = "AssetPackIcons", Position = new Vector2(16, 90) };
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 8);
        box.AddChild(margin);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        margin.AddChild(row);
        foreach (var (tex, caption) in new[] { (game, "Spiel"), (pack, "Asset-Paket"), (hut, "Moos-Hütte") })
        {
            var col = new VBoxContainer();
            col.AddChild(new TextureRect { Texture = tex, CustomMinimumSize = new Vector2(96, 96), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered });
            var label = UiTheme.Label(caption, 14, UiTheme.TextDim);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            col.AddChild(label);
            row.AddChild(col);
        }
        return box;
    }
}
