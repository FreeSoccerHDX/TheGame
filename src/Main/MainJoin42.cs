using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.42 joining a server (player feedback):
//  * the password is asked when the server wants one (NetClient.PasswordRequested → ConnectionOverlay.ShowPassword):
//    field, "Passwort speichern", time left; a wrong one is asked again. Kept passwords per server in the settings
//    (0.43: encrypted in settings.secrets.json, Net.ClientSecrets) are sent with the first Hello; the server list has no password field any more.
//  * a join refused for mods that only need switching (ModCompat.FixFor) offers "Mods passend machen und verbinden":
//    the default profile switches them and the join starts again (nothing is downloaded).
// Tests: --password-answers=a,b (typed one after another), --password-keep, --mod-fix-auto.
public partial class Main
{
    JoinRequest _lastJoin;
    /// <summary>The password dialog was answered in this attempt: "Passwort speichern" ticked (null = not asked).</summary>
    bool? _pwKeep;
    bool _join42Wired;
    int _pwAnswer;

    /// <summary>Called by Join: remembers the request and wires the password dialog. Returns the password to send first.</summary>
    string PrepareJoin42(JoinRequest request)
    {
        _lastJoin = request;
        _pwKeep = null;
        if (!_join42Wired)
        {
            _join42Wired = true;
            _overlay.PasswordSubmitted += OnPasswordTyped;
        }
        _client.PasswordRequested += OnPasswordRequested;
        string saved = GameSettings.Current.PasswordFor(request.Address, request.Port);
        if (saved != null) GD.Print($"[join] using the saved password of {JoinPassword.Key(request.Address, request.Port)}");
        return request.Password ?? _args.Get("password") ?? saved;
    }

    void OnPasswordRequested(bool wrong, int seconds, int triesLeft)
    {
        if (_client == null || _lastJoin == null) return;
        bool saved = GameSettings.Current.PasswordFor(_lastJoin.Address, _lastJoin.Port) != null;
        bool savedWrong = wrong && saved && _client.PasswordAsks == 1;
        GD.Print($"[join] password asked: wrong={wrong} saved-wrong={savedWrong} seconds={seconds} tries={triesLeft}");
        _mp.SetBusy(true, "Passwort nötig …");
        _overlay.ShowPassword(JoinAddressText(), JoinPassword.Prompt(wrong, savedWrong), wrong, seconds, triesLeft, keep: saved);
        if (_args.Get("password-answers") is { Length: > 0 } answers) // tests type the answers one after another
        {
            var list = answers.Split(',');
            if (_pwAnswer < list.Length) _overlay.SubmitPassword(list[_pwAnswer++], _args.Has("password-keep"));
        }
    }

    void OnPasswordTyped(string password, bool keep)
    {
        if (_client == null || !_client.AwaitingPassword) return;
        _pwKeep = keep;
        _client.SubmitPassword(password);
        _overlay.ShowConnecting(JoinAddressText());
        _mp.SetBusy(true, $"Verbinde mit {JoinAddressText()} …");
    }

    string JoinAddressText() => _lastJoin == null ? "" : UI.JoinAddress.Format(_lastJoin.Address, _lastJoin.Port);

    /// <summary>After the Welcome: keeps or forgets the password as the dialog said (nothing changes when it was not asked).</summary>
    void RememberJoinPassword()
    {
        if (_pwKeep is not bool keep || _lastJoin == null || _client == null) return;
        GameSettings.Current.RememberPassword(_lastJoin.Address, _lastJoin.Port, keep ? _client.Password : null);
        GameSettings.Current.Save();
        GD.Print($"[join] password {(keep ? "saved" : "not saved")} for {JoinPassword.Key(_lastJoin.Address, _lastJoin.Port)}");
    }

    /// <summary>
    /// A join refused for mods that only need switching: the error gets "Mods passend machen und verbinden" (or, with
    /// --mod-fix-auto, that happens at once). True = handled (the client is dropped).
    /// </summary>
    bool OfferModFix(string text)
    {
        var fix = _client?.ModFix;
        var server = _client?.ServerMods;
        var request = _lastJoin;
        if (fix == null || server == null || request == null) return false;
        var selection = ModLoader.Profile.Clone();
        foreach (var c in fix) selection.Set(c.Id, c.Enabled);
        var preview = ModLoader.Preview(selection);
        if (ModCompat.Explain(server, preview.Active.Select(m => m.Ref)) != null)
        {
            GD.Print("[join] mod fix not offered: switching is not enough (dependencies or order)");
            return false;
        }
        string list = ModCompat.FixText(fix, ModLoader.InstalledRefs);
        string typed = _client.Password; // a password typed in this attempt is not asked again
        bool? keep = _pwKeep;
        DropClient();
        void Apply()
        {
            ModLoader.SaveProfile(selection);
            GD.Print($"[join] mod fix applied: {list}");
            _overlay.Close();
            _mp.SetBusy(false);
            Join(typed != null ? request with { Password = typed } : request);
            if (_client != null) _pwKeep = keep;
        }
        if (_args.Has("mod-fix-auto"))
        {
            GD.Print($"[join] mod fix offered: {list} (auto)");
            Apply();
            return true;
        }
        GD.Print($"[join] mod fix offered: {list}");
        _lastJoinError = text;
        _mp.ShowError(text);
        _overlay.ShowErrorAction("Mods passen nicht zum Server", $"{text}\n\nPassend machen: {list}. Heruntergeladen wird nichts.",
            "Mods passend machen und verbinden", Apply);
        return true;
    }
}
