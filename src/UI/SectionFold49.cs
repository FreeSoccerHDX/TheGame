using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: a part of a building window whose details fold away: its heading gets a small arrow, everything below lies in one
/// box that is shown or hidden. Folded parts stay folded for every building until the game ends. <see cref="Slim"/> shows a
/// part with nothing to do ("höchste Stufe", "niemand im Gebäude") as its heading only.
/// </summary>
public sealed class SectionFold
{
    static readonly HashSet<string> _folded = new();

    readonly string _key;
    readonly VBoxContainer _body;
    readonly Button _arrow;
    bool _slim;

    /// <summary>Call at the end of the section's constructor: the first child of <paramref name="col"/> is the heading.</summary>
    public SectionFold(VBoxContainer col, string key)
    {
        _key = key;
        var children = col.GetChildren().OfType<Control>().ToList();
        var title = children[0];
        col.RemoveChild(title);
        var head = CraftingStyle.Quiet(UiTheme.HBox(6));
        head.Name = "FoldHead";
        col.AddChild(head);
        col.MoveChild(head, 0);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(title);
        _arrow = CraftingStyle.SmallButton("▾", 26, 22, 12);
        _arrow.Name = "Fold";
        _arrow.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _arrow.Pressed += () =>
        {
            if (!_folded.Remove(_key)) _folded.Add(_key);
            AudioManager.Play(Sfx.UiClick);
            Update();
        };
        head.AddChild(_arrow);
        _body = CraftingStyle.Quiet(UiTheme.VBox(col.GetThemeConstant("separation")));
        _body.Name = "FoldBody";
        col.AddChild(_body);
        foreach (var c in children.Skip(1))
        {
            col.RemoveChild(c);
            _body.AddChild(c);
        }
        Update();
    }

    /// <summary>Only the heading, without an arrow (nothing to unfold).</summary>
    public bool Slim
    {
        get => _slim;
        set
        {
            _slim = value;
            Update();
        }
    }

    /// <summary>The details are shown (tests).</summary>
    public bool Open => _body.Visible;
    public Button Arrow => _arrow;

    /// <summary>Follows the choice made in another window of the same kind.</summary>
    public void Update()
    {
        bool open = !_folded.Contains(_key);
        _arrow.Visible = !_slim;
        _body.Visible = open && !_slim;
        string text = open ? "▾" : "▸";
        if (_arrow.Text == text) return;
        _arrow.Text = text;
        _arrow.TooltipText = open ? "Einklappen" : "Ausklappen";
    }
}
