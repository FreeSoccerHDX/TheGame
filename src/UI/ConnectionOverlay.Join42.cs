using System;
using Godot;

namespace Gnomeworks.UI;

// 0.42 joining a server: the password is asked when the server wants one (field, "Passwort speichern", the time left,
// "Verbinden" / "Abbrechen"), and an error can carry one extra button (e.g. "Mods passend machen und verbinden").
public partial class ConnectionOverlay
{
    /// <summary>"Verbinden" in the password dialog: the password and whether to keep it.</summary>
    public event Action<string, bool> PasswordSubmitted;

    VBoxContainer _pwBox;
    LineEdit _pwField;
    CheckBox _pwKeep;
    Label _pwInfo;
    Button _pwSend;
    Button _extra;
    Action _extraAction;
    double _pwLeft;
    int _pwTries;

    /// <summary>The password dialog is open (tests).</summary>
    public bool PasswordShown => Visible && _mode == Mode.Password && _pwBox.Visible;
    /// <summary>Label of the extra button of an error, null = none (tests).</summary>
    public string ExtraLabel => Visible && _extra is { Visible: true } ? _extra.Text : null;

    /// <summary>Asks for the password of <paramref name="address"/>; <paramref name="keep"/> = "Passwort speichern" ticked.</summary>
    public void ShowPassword(string address, string prompt, bool warn, int seconds, int triesLeft, bool keep)
    {
        ClearBlocks();
        EnsureJoin42();
        _mode = Mode.Password;
        _panel.AddThemeStyleboxOverride("panel", _panelNormal);
        _title.Text = prompt ?? "";
        _title.AddThemeColorOverride("font_color", warn ? UiTheme.Warning : UiTheme.Text);
        _bar.Visible = false;
        _detail.Text = string.IsNullOrWhiteSpace(address) ? "" : $"Server {address.Trim()}";
        _pwBox.Visible = true;
        _pwField.Text = "";
        _pwField.Editable = true;
        _pwKeep.ButtonPressed = keep;
        _pwLeft = Math.Max(1, seconds);
        _pwTries = triesLeft;
        _pwSend.Visible = true;
        _pwSend.Disabled = false;
        _cancel.Visible = true;
        _ok.Visible = false;
        UpdatePasswordInfo();
        Present(_cancel);
        _pwField.GrabFocus();
    }

    /// <summary>An error with an extra button left of "OK" that runs <paramref name="action"/>.</summary>
    public void ShowErrorAction(string title, string detail, string label, Action action)
    {
        ShowError(title, detail);
        EnsureJoin42();
        _extra.Text = label;
        _extraAction = action;
        _extra.Visible = true;
        _extra.GrabFocus();
    }

    /// <summary>Tests: types the password and presses "Verbinden".</summary>
    public void SubmitPassword(string password, bool keep)
    {
        if (!PasswordShown) return;
        _pwField.Text = password ?? "";
        _pwKeep.ButtonPressed = keep;
        SendPassword();
    }

    /// <summary>Tests: presses the extra button.</summary>
    public void PressExtra()
    {
        if (ExtraLabel != null) RunExtra();
    }

    /// <summary>0.49: the connection broke: a countdown to the next try, "Jetzt verbinden" and "Abbrechen".</summary>
    public void ShowRetry(string title, string detail, Action now)
    {
        ShowConnecting(null);
        _mode = Mode.Password; // like the password question: no moving dots, Esc cancels
        EnsureJoin42();
        _pwLeft = 0;
        _title.Text = title;
        _title.AddThemeColorOverride("font_color", UiTheme.Warning);
        _retryDetail = detail?.Trim() ?? "";
        _extra.Text = "Jetzt verbinden";
        _extraAction = now;
        _extra.Visible = true;
        Present(_extra);
    }

    string _retryDetail = "";

    public void SetRetryInfo(string info) => _detail.Text = _retryDetail.Length > 0 ? $"{_retryDetail}\n{info}" : info;

    /// <summary>0.49: what the connection does right now (while "Verbinde mit …" shows).</summary>
    public void SetDetail(string text)
    {
        if (_mode != Mode.Connecting) return;
        _detail.Text = text ?? "";
        _detail.Visible = _detail.Text.Length > 0;
    }

    /// <summary>The title shown (tests).</summary>
    public string ShownTitle => Visible ? _title.Text : "";

    void EnsureJoin42()
    {
        if (_pwBox != null) return;
        _pwBox = UiTheme.VBox(8);
        _pwBox.Name = "Password";
        _pwField = new LineEdit
        {
            Name = "PasswordField", PlaceholderText = "Passwort", Secret = true, MaxLength = 64,
            CustomMinimumSize = new Vector2(0, 38), SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _pwField.TextSubmitted += _ => SendPassword();
        _pwBox.AddChild(_pwField);
        _pwKeep = new CheckBox { Name = "Keep", Text = "Passwort speichern", FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
        _pwKeep.TooltipText = "Beim nächsten Beitritt zu diesem Server nicht mehr fragen.";
        _pwBox.AddChild(_pwKeep);
        _pwInfo = UiTheme.Label("", 14, UiTheme.TextDim);
        _pwBox.AddChild(_pwInfo);
        var box = _scroll.GetParent();
        box.AddChild(_pwBox);
        box.MoveChild(_pwBox, _scroll.GetIndex() + 1);

        var buttons = _ok.GetParent();
        _pwSend = UiTheme.Button("Verbinden", 160);
        _pwSend.Pressed += SendPassword;
        buttons.AddChild(_pwSend);
        _extra = UiTheme.Button("", 0);
        _extra.Pressed += RunExtra;
        buttons.AddChild(_extra);
        buttons.MoveChild(_extra, _ok.GetIndex());
        HideJoin42();
    }

    void HideJoin42()
    {
        if (_pwBox == null) return;
        _pwBox.Visible = false;
        _pwSend.Visible = false;
        _extra.Visible = false;
        _extraAction = null;
    }

    void SendPassword()
    {
        if (!PasswordShown || _pwSend.Disabled || _pwField.Text.Length == 0) return;
        string pw = _pwField.Text;
        bool keep = _pwKeep.ButtonPressed;
        _pwField.Text = "";
        PasswordSubmitted?.Invoke(pw, keep);
    }

    void RunExtra()
    {
        var action = _extraAction;
        _extraAction = null;
        action?.Invoke();
    }

    void TickPassword(double delta)
    {
        if (_pwLeft <= 0) return;
        int before = (int)Math.Ceiling(_pwLeft);
        _pwLeft -= delta;
        if ((int)Math.Ceiling(_pwLeft) != before) UpdatePasswordInfo();
    }

    void UpdatePasswordInfo()
    {
        if (_pwLeft <= 0)
        {
            _pwInfo.Text = "Zeit abgelaufen – der Server hat den Beitritt beendet.";
            _pwField.Editable = false;
            _pwSend.Disabled = true;
            return;
        }
        string tries = _pwTries == 1 ? "noch 1 Versuch" : $"noch {_pwTries} Versuche";
        _pwInfo.Text = $"Noch {Math.Ceiling(_pwLeft):0} s · {tries}";
    }
}
