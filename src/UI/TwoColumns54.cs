using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// 0.54: the body of a building window. Wide: parts of the left side (state, work, content) beside those of the right side
/// (settings, power, upgrade). Else, or while one side has nothing to show: all in one column, in the order they were added.
/// The window decides by the room it has (<see cref="WidthOf"/>); switching moves no part to another parent.
/// </summary>
public partial class TwoColumns : Container
{
    const float ColumnGap = 12;

    readonly HashSet<Control> _right = new();
    readonly float _leftLeast, _rightLeast, _oneLeast, _rowGap;
    bool _wide;

    public TwoColumns(float left = 354, float right = 308, float one = 370, float rowGap = 10)
    {
        (_leftLeast, _rightLeast, _oneLeast, _rowGap) = (left, right, one, rowGap);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    /// <summary>Two columns are wanted (used while both sides have something to show).</summary>
    public bool Wide
    {
        get => _wide;
        set
        {
            if (_wide == value) return;
            _wide = value;
            UpdateMinimumSize();
            QueueSort();
        }
    }

    /// <summary>Both sides show at least one part.</summary>
    public bool BothSides => Parts(true).Any() && Parts(false).Any();

    public void Add(Control part, bool right)
    {
        if (right) _right.Add(part);
        AddChild(part);
    }

    IEnumerable<Control> Shown => GetChildren().OfType<Control>().Where(c => c.Visible);
    IEnumerable<Control> Parts(bool right) => Shown.Where(c => _right.Contains(c) == right);

    static float WidthOf(IEnumerable<Control> parts, float least) =>
        parts.Aggregate(least, (w, c) => Mathf.Max(w, c.GetCombinedMinimumSize().X));

    float HeightOf(IEnumerable<Control> parts)
    {
        float h = -_rowGap;
        foreach (var c in parts) h += c.GetCombinedMinimumSize().Y + _rowGap;
        return Mathf.Max(0, h);
    }

    /// <summary>Smallest width with two columns or with one.</summary>
    public float WidthOf(bool wide) => wide
        ? WidthOf(Parts(false), _leftLeast) + ColumnGap + WidthOf(Parts(true), _rightLeast)
        : WidthOf(Shown, _oneLeast);

    public override Vector2 _GetMinimumSize()
    {
        bool two = _wide && BothSides;
        return new Vector2(WidthOf(two), two ? Mathf.Max(HeightOf(Parts(false)), HeightOf(Parts(true))) : HeightOf(Shown));
    }

    public override void _Notification(int what)
    {
        if (what != NotificationSortChildren) return;
        if (!_wide || !BothSides)
        {
            Stack(Shown, 0, Size.X);
            return;
        }
        float right = WidthOf(Parts(true), _rightLeast), left = Size.X - ColumnGap - right;
        Stack(Parts(false), 0, left);
        Stack(Parts(true), left + ColumnGap, right);
    }

    void Stack(IEnumerable<Control> parts, float x, float width)
    {
        float y = 0;
        foreach (var c in parts.ToList())
        {
            float h = c.GetCombinedMinimumSize().Y;
            FitChildInRect(c, new Rect2(x, y, width, h));
            y += h + _rowGap;
        }
    }
}
