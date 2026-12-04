using System;
using System.Globalization;

namespace ModularSandbox.UI;

/// <summary>
/// Parses the address typed in "Mehrspieler": <c>host</c>, <c>host:port</c>, <c>[ipv6]</c>,
/// <c>[ipv6]:port</c> or a bare IPv6 address (several colons, default port). Host names and
/// IPv4 addresses are accepted as typed; the network layer resolves them. Free of Godot types.
/// </summary>
public static class JoinAddress
{
    /// <summary>Longest host name allowed by DNS.</summary>
    const int MaxHostLength = 253;

    /// <summary>
    /// Splits <paramref name="text"/> into host (without brackets) and port. On failure
    /// <paramref name="error"/> is a German message for the dialog and the method returns false.
    /// </summary>
    public static bool TryParse(string text, int defaultPort, out string host, out int port, out string error)
    {
        host = null;
        port = defaultPort;
        error = null;
        text = text?.Trim() ?? "";
        if (text.Length == 0) return Fail("Bitte die Adresse des Hosts eingeben.", out error);
        if (text.Contains("://")) return Fail("Nur die Adresse eingeben, ohne „http://“ o. Ä. – z. B. 192.168.0.12:7777.", out error);

        string portText = null;
        if (text.StartsWith('['))
        {
            // [ipv6] or [ipv6]:port
            int close = text.IndexOf(']');
            if (close < 0) return Fail("Eckige Klammer nicht geschlossen – so schreiben: [fe80::1]:7777", out error);
            host = text[1..close];
            string rest = text[(close + 1)..];
            if (rest.Length > 0)
            {
                if (rest[0] != ':') return Fail("Nach „]“ darf nur „:Port“ folgen.", out error);
                portText = rest[1..];
            }
            if (host.IndexOf(':') < 0) return Fail("In eckigen Klammern steht eine IPv6-Adresse, z. B. [fe80::1]:7777.", out error);
        }
        else
        {
            int first = text.IndexOf(':'), last = text.LastIndexOf(':');
            if (first >= 0 && first == last)
            {
                host = text[..first];
                portText = text[(first + 1)..];
            }
            else host = text; // no colon, or a bare IPv6 address with the default port
        }

        host = host.Trim();
        if (host.Length == 0) return Fail("Vor dem Port fehlt die Adresse.", out error);
        if (host.Length > MaxHostLength || !ValidHost(host))
            return Fail($"„{Shorten(host)}“ ist keine gültige Adresse. Beispiele: 192.168.0.12, 192.168.0.12:7777, meinpc.local", out error);

        if (portText != null)
        {
            portText = portText.Trim();
            if (portText.Length == 0) return Fail("Nach dem Doppelpunkt fehlt der Port, z. B. 192.168.0.12:7777.", out error);
            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
            {
                port = defaultPort;
                return Fail($"Ungültiger Port „{Shorten(portText)}“ – erlaubt sind 1 bis 65535.", out error);
            }
        }
        return true;
    }

    /// <summary>Address for messages: host plus port, IPv6 in brackets ("[::1]:7777").</summary>
    public static string Format(string host, int port) => host.Contains(':') ? $"[{host}]:{port}" : $"{host}:{port}";

    /// <summary>Letters, digits, '.', '-', '_' (host names, IPv4), ':' and '%' (IPv6 with zone).</summary>
    static bool ValidHost(string host)
    {
        foreach (char c in host)
        {
            bool ok = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '-' or '_' or ':' or '%'
                      || (char.IsLetterOrDigit(c) && c > 127); // internationalised host names
            if (!ok) return false;
        }
        return host[0] != '.' && host[0] != '-';
    }

    static string Shorten(string text) => text.Length <= 40 ? text : text[..39] + "…";

    static bool Fail(string message, out string error)
    {
        error = message;
        return false;
    }
}
