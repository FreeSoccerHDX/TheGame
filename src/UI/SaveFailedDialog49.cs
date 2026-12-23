using System;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: leaving a world whose last save failed. Nothing is thrown away until the player decides: try again, save at
/// another place, leave without saving, or go back into the game (also Esc). Opened by MainLeave49.cs.
/// </summary>
public partial class SaveFailedDialog : Control
{
    public enum Choice { Retry, Elsewhere, Discard, Back }

    readonly Label _reason, _loss;
    readonly HFlowContainer _buttons;
    FileDialog _files;

    /// <summary>The player's answer; for <see cref="Choice.Elsewhere"/> with the chosen folder.</summary>
    public event Action<Choice, string> Chosen;

    public bool IsOpen => Visible;
    public PanelContainer Panel { get; }
    public Button RetryButton { get; }
    public Button ElsewhereButton { get; }
    public Button DiscardButton { get; }
    public Button BackButton { get; }
    /// <summary>What went wrong, and what would be lost (tests).</summary>
    public string Text => _reason.Text + "\n" + _loss.Text;

    /// <summary>Asks for a folder and calls back with it (tests replace it).</summary>
    public Action<Action<string>> PickFolder { get; set; }

    public SaveFailedDialog()
    {
        Name = "SaveFailed";
        Visible = false;
        ProcessMode = ProcessModeEnum.Always;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var dim = new ColorRect { Color = new Color(0f, 0.02f, 0.04f, 0.68f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        Panel = new PanelContainer { CustomMinimumSize = new Vector2(960, 0), MouseFilter = MouseFilterEnum.Stop };
        Panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 18, 0.45f));
        center.AddChild(Panel);
        var margin = UiTheme.Margin(32, 26, 32, 26);
        Panel.AddChild(margin);
        var box = UiTheme.VBox(12);
        margin.AddChild(box);

        var title = UiTheme.Label("Deine Welt konnte nicht gespeichert werden", 24, UiTheme.Warning, bold: true);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddChild(title);
        _reason = UiTheme.Label("", 16, UiTheme.Text);
        box.AddChild(UiDialogs.ScrollText(_reason, 0.3f));
        _loss = UiTheme.Label("", 16, UiTheme.TextDim);
        _loss.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_loss);
        box.AddChild(UiTheme.Spacer(4));

        _buttons = new HFlowContainer { Alignment = FlowContainer.AlignmentMode.End };
        _buttons.AddThemeConstantOverride("h_separation", 12);
        _buttons.AddThemeConstantOverride("v_separation", 10);
        box.AddChild(_buttons);
        BackButton = Add(UiTheme.Button("Zurück ins Spiel", 0, 44, 17), () => Choose(Choice.Back));
        DiscardButton = Add(UiTheme.Button("Ohne Speichern beenden", 0, 44, 17), () => Choose(Choice.Discard));
        ElsewhereButton = Add(UiTheme.Button("Anderer Ort …", 0, 44, 17), AskFolder);
        ElsewhereButton.TooltipText = "Wähle einen Ordner, zum Beispiel auf einem anderen Laufwerk. Die Welt wird dort vollständig gespeichert und steht danach auch in der Weltenliste.";
        RetryButton = Add(MenuBrowser.Primary("Erneut versuchen"), () => Choose(Choice.Retry));
        DiscardButton.AddThemeColorOverride("font_color", UiTheme.Danger.Lightened(0.35f));

        Button Add(Button b, Action pressed)
        {
            b.Pressed += pressed;
            _buttons.AddChild(b);
            return b;
        }
    }

    /// <summary>Shows the question. <paramref name="lost"/>: what is gone without a save; <paramref name="quits"/>: leaves the game, not only the world.</summary>
    public void Open(string reason, string lost, bool quits)
    {
        _reason.Text = reason;
        _loss.Text = lost;
        DiscardButton.Text = quits ? "Ohne Speichern beenden" : "Ohne Speichern ins Hauptmenü";
        Visible = true;
        RetryButton.GrabFocus();
    }

    void Choose(Choice choice, string folder = null)
    {
        if (!Visible) return;
        Visible = false;
        Chosen?.Invoke(choice, folder);
    }

    void AskFolder()
    {
        void Picked(string dir)
        {
            if (!string.IsNullOrWhiteSpace(dir)) Choose(Choice.Elsewhere, dir);
        }
        if (PickFolder != null)
        {
            PickFolder(Picked);
            return;
        }
        if (_files == null)
        {
            _files = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenDir,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = true,
                Title = "Ordner für die Welt wählen",
                OkButtonText = "Hier speichern",
                CancelButtonText = "Abbrechen",
                CurrentDir = OS.GetSystemDir(OS.SystemDir.Documents),
            };
            _files.DirSelected += Picked;
            AddChild(_files);
        }
        _files.PopupCenteredRatio(0.7f);
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || _files?.Visible == true || !e.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        Choose(Choice.Back);
    }
}
