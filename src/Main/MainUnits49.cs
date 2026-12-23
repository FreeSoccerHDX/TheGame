using System.IO;
using System.Linq;
using Godot;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 unit control: messages of the unit view, the groups kept per world, names in windows that jump to the gnome.
public partial class Main
{
    /// <summary>A game started (BindHud42).</summary>
    void BindUnits49()
    {
        var units = _world?.Units;
        if (units == null) return;
        units.Notice += (text, warning) => _hud.Feed.Message(text, warning);
        units.KeepGroupsIn(GroupsPath49());
        _hud.Interaction.KeepClear = () => _world?.Units is { } u && IsInstanceValid(u)
            ? new[] { u.Panel?.SelectionPanel is { } s && s.IsVisibleInTree() ? s.GetGlobalRect() : default, u.ShipPanel?.PanelRect ?? default } : System.Array.Empty<Rect2>();
        UnitLinks.Clicked -= ShowUnit49;
        UnitLinks.Clicked += ShowUnit49;
    }

    void ShowUnit49(long id) => _world?.Units?.SelectOnly(id);

    /// <summary>world_state/groups.json of the save; a client keeps one file per server address.</summary>
    string GroupsPath49()
    {
        if (_save != null) return Path.Combine(_save.FolderPath, "world_state", "groups.json");
        if (_client == null) return null;
        string name = new string(_client.Address.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return Path.Combine(ProjectSettings.GlobalizePath("user://groups49"), name + ".json");
    }
}
