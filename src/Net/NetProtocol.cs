using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Wire protocol of the multiplayer layer (docs/MULTIPLAYER.md, "Protokoll"). Godot-free: compiled
// into tools/CoreTests. Every message is one NetMessage as UTF-8 JSON (camelCase, discriminator
// "$m"); messages above NetCodec.CompressAbove bytes are sent deflate-compressed with a 0x01 prefix.
// Channel 0 (reliable, ordered): everything except movement. Channel 1 (unreliable, ordered): Move, Moves.

/// <summary>One message between client and server.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$m")]
[JsonDerivedType(typeof(HelloMsg), "hello")]
[JsonDerivedType(typeof(WelcomeMsg), "welcome")]
[JsonDerivedType(typeof(RejectMsg), "reject")]
[JsonDerivedType(typeof(PlayerJoinedMsg), "joined")]
[JsonDerivedType(typeof(PlayerLeftMsg), "left")]
[JsonDerivedType(typeof(MoveMsg), "move")]
[JsonDerivedType(typeof(MovesMsg), "moves")]
[JsonDerivedType(typeof(CorrectionMsg), "correct")]
[JsonDerivedType(typeof(CommandMsg), "cmd")]
[JsonDerivedType(typeof(EventMsg), "evt")]
[JsonDerivedType(typeof(PingMsg), "ping")]
[JsonDerivedType(typeof(PongMsg), "pong")]
[JsonDerivedType(typeof(ByeMsg), "bye")]
[JsonDerivedType(typeof(PasswordAskMsg), "pwask")] // 0.42: JoinPassword.cs
[JsonDerivedType(typeof(LookMsg), "look")] // 0.49
[JsonDerivedType(typeof(StatusAskMsg), "ask")] // 0.49: ServerStatus49.cs
[JsonDerivedType(typeof(StatusMsg), "status")]
[JsonDerivedType(typeof(SlotsMsg), "slots")]
[JsonDerivedType(typeof(JoinWaitMsg), "wait")]
public abstract record NetMessage;

/// <summary>
/// The world a client joins: enough to generate the same terrain and to compute regrowth like the
/// server (<paramref name="RegenMultiplier"/>, <paramref name="Unlimited"/> = WorldChanges settings of the server).
/// </summary>
public sealed record WorldInfo(string Name, int Seed, string SeedText, int Width, int Height, int GeneratorVersion,
    float RegenMultiplier = 1f, bool Unlimited = false, string MapType = null, bool LandBridges = true);

/// <summary>Stored state of one player as the server sends it on join (position, facing, inventory, food and water).</summary>
public sealed record NetPlayerState(double X, double Z, float Facing, List<SlotData> Inventory, PlayerVitals Vitals = null, List<SlotData> Gear = null); // 0.34: Gear = weapon and tool slots

/// <summary>Client → server, first message after connecting.</summary>
/// <param name="PlayerId">The id the player had on this server (public; the server only trusts it together with the key).</param>
/// <param name="Key">0.43: the player's secret key for this server (ClientSecrets; the server keeps only a hash, PlayerIdentities).</param>
/// <param name="Password">0.19: join password of the server (null = none given).</param>
/// <param name="Skin">Look of the figure (<see cref="HeroSkin"/> code; null = the usual gnome).</param>
/// <param name="Proof">0.49: instead of the key, on a server the player knows (<see cref="ServerProof"/>).</param>
/// <param name="Data">0.49: checksum of the base data, with <paramref name="Generator"/> compared by the server (<see cref="JoinFit"/>).</param>
public sealed record HelloMsg(int ProtocolVersion, string GameVersion, string PlayerId, string Key, string Name, string Password = null, string Skin = null,
    string Proof = null, string Data = null, int Generator = 0) : NetMessage;

/// <summary>
/// Server → client: accepted. <paramref name="Players"/> includes the joining player (ordered by join
/// time); <paramref name="ServerTime"/> is the world's game time (WorldChanges.Now).
/// </summary>
public sealed record WelcomeMsg(int NetId, string GameVersion, WorldInfo World, WorldSnapshot Snapshot, NetPlayerState Player,
    List<PlayerInfo> Players, double ServerTime, ServerSession Server = null) : NetMessage; // 0.49: Server

/// <summary>Why a join was refused.</summary>
public enum RejectReason : byte
{
    Version = 1,
    Full = 2,
    NoName = 3,
    NameTaken = 4,
    AlreadyConnected = 5,
    BadPlayerId = 6,
    Protocol = 7,
    /// <summary>0.19: the player is banned (bans.json).</summary>
    Banned = 8,
    /// <summary>0.19: wrong or missing server password.</summary>
    Password = 9,
    /// <summary>0.49: other base data or world generator (JoinFit).</summary>
    Data = 10,
    /// <summary>0.49: the host did not let the player in (ServerAccess).</summary>
    Access = 11,
}

/// <summary>Server → client: join refused; <paramref name="Text"/> is shown to the player (German).</summary>
/// <remarks>0.49: with a refusal because of the version <paramref name="Fit"/> says who has to update (the client offers it).</remarks>
public sealed record RejectMsg(RejectReason Reason, string Text, FitKind Fit = FitKind.Ok) : NetMessage;

/// <summary>Server → clients: somebody joined.</summary>
public sealed record PlayerJoinedMsg(PlayerInfo Player) : NetMessage;

/// <summary>0.49, both ways: a player changed the look of the figure in the game (the server ignores a client's <paramref name="NetId"/> and cleans the code).</summary>
public sealed record LookMsg(int NetId, string Skin) : NetMessage;

/// <summary>Server → clients: somebody left (<see cref="LeaveReasons"/>).</summary>
public sealed record PlayerLeftMsg(int NetId, string Reason) : NetMessage;

/// <summary>Client → server: own movement state (channel 1).</summary>
public sealed record MoveMsg(MoveState State) : NetMessage;

/// <summary>Movement state of one player inside a <see cref="MovesMsg"/>.</summary>
public sealed record NetMove(int NetId, MoveState State);

/// <summary>Server → clients: latest movement states and the world's game time (channel 1, NetConst.StateRate per second).</summary>
/// <remarks>0.37: <paramref name="ServerTick"/> = the authority's simulation tick (GameAuthority.SimTick; tests measure on clients in it).</remarks>
public sealed record MovesMsg(double ServerTime, List<NetMove> Moves, long ServerTick = 0) : NetMessage;

/// <summary>Server → client: the last movement was implausible; go back to (X, Z).</summary>
public sealed record CorrectionMsg(double X, double Z) : NetMessage;

/// <summary>Client → server: a request to change shared state.</summary>
public sealed record CommandMsg(GameCommand Command) : NetMessage;

/// <summary>Server → client: a result of the rules.</summary>
public sealed record EventMsg(GameEvent Event) : NetMessage;

/// <summary>Client → server: round trip probe; <paramref name="Stamp"/> is echoed in the Pong.</summary>
public sealed record PingMsg(long Stamp) : NetMessage;

/// <summary>Round trip of one player as the server measures it.</summary>
public sealed record NetPing(int NetId, int Ms);

/// <summary>Server → client: answer to a Ping with the round trip times of all players.</summary>
public sealed record PongMsg(long Stamp, List<NetPing> Pings) : NetMessage;

/// <summary>Either side: the connection is closed on purpose (<paramref name="Reason"/> is shown, German; 0.49: <paramref name="Kind"/> = <see cref="ByeKinds"/>).</summary>
public sealed record ByeMsg(string Reason, string Kind = null) : NetMessage;

/// <summary>Reasons in <see cref="PlayerLeftMsg"/>.</summary>
public static class LeaveReasons
{
    public const string Quit = "quit";
    public const string Lost = "lost";
    public const string Kicked = "kicked";
}

// ---------------------------------------------------------------- encoding

/// <summary>JSON for <see cref="ResourceId"/> as its text form ("T:12,-7"); computed properties are not written.</summary>
public sealed class ResourceIdJsonConverter : JsonConverter<ResourceId>
{
    public override ResourceId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String) throw new JsonException("resource id must be a string");
        string text = reader.GetString();
        return ResourceId.TryParse(text, out var id) ? id : throw new JsonException($"invalid resource id '{text}'");
    }

    public override void Write(Utf8JsonWriter writer, ResourceId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());

    public override ResourceId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string text = reader.GetString();
        return ResourceId.TryParse(text, out var id) ? id : throw new JsonException($"invalid resource id '{text}'");
    }

    public override void WriteAsPropertyName(Utf8JsonWriter writer, ResourceId value, JsonSerializerOptions options) =>
        writer.WritePropertyName(value.ToString());
}

/// <summary>Turns messages into bytes and back.</summary>
public static class NetCodec
{
    /// <summary>JSON larger than this is deflate-compressed (Welcome with a big snapshot).</summary>
    public const int CompressAbove = 1024;
    /// <summary>Upper limit of a decoded message (protection against garbage and zip bombs).</summary>
    public const int MaxMessageBytes = 32 * 1024 * 1024;
    const byte DeflateMarker = 0x01;

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new ResourceIdJsonConverter() },
    };

    public static byte[] Encode(NetMessage message)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (json.Length <= CompressAbove) return json;
        using var ms = new MemoryStream(json.Length / 3 + 16);
        ms.WriteByte(DeflateMarker);
        using (var z = new DeflateStream(ms, CompressionLevel.Fastest, leaveOpen: true)) z.Write(json, 0, json.Length);
        return ms.Length < json.Length ? ms.ToArray() : json;
    }

    /// <summary>JSON text of a message (for logs and tests).</summary>
    public static string ToJson(NetMessage message) => JsonSerializer.Serialize(message, Options);

    /// <summary>Decodes one packet; false (with a reason) for anything that is not a valid message.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> data, out NetMessage message, out string error) =>
        TryDecode(data, out message, out error, MaxMessageBytes);

    /// <summary>0.43: the same with a lower limit for the packet and its unpacked JSON (server: ConnectionGuard).</summary>
    public static bool TryDecode(ReadOnlySpan<byte> data, out NetMessage message, out string error, int maxBytes)
    {
        message = null;
        error = null;
        maxBytes = Math.Clamp(maxBytes, 1, MaxMessageBytes);
        if (data.Length == 0)
        {
            error = "empty packet";
            return false;
        }
        if (data.Length > maxBytes)
        {
            error = $"packet too large ({data.Length} bytes)";
            return false;
        }
        try
        {
            if (data[0] == DeflateMarker)
            {
                byte[] json = Inflate(data[1..], maxBytes);
                message = JsonSerializer.Deserialize<NetMessage>(json, Options);
            }
            else
            {
                message = JsonSerializer.Deserialize<NetMessage>(data, Options);
            }
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            error = e.Message;
            return false;
        }
        if (message == null)
        {
            error = "null message";
            return false;
        }
        return true;
    }

    static byte[] Inflate(ReadOnlySpan<byte> compressed, int maxBytes)
    {
        using var input = new MemoryStream(compressed.ToArray());
        using var z = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int n;
        while ((n = z.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + n > maxBytes) throw new InvalidDataException("decompressed message too large");
            output.Write(buffer, 0, n);
        }
        return output.ToArray();
    }

    /// <summary>Movement goes unreliable on channel 1; everything else reliable and ordered on channel 0.</summary>
    public static bool IsMovement(NetMessage message) => message is MoveMsg or MovesMsg;
}

// ---------------------------------------------------------------- rules of the network layer

/// <summary>Checks of the network layer that need no Godot (handshake, names, movement, colours, addresses).</summary>
public static class NetRules
{
    public const int MaxNameLength = 24;
    /// <summary>Accepted speed between two movement updates, as a multiple of the run speed.</summary>
    public const double SpeedFactor = 1.6;
    /// <summary>Extra metres allowed on every movement update (jitter of the packet times).</summary>
    public const double MoveSlack = 2.0;
    /// <summary>Longest time a movement budget builds up (a client that went quiet cannot jump far).</summary>
    public const double MaxMoveInterval = 1.5;

    /// <summary>Trimmed name without control characters, inner whitespace collapsed, at most <see cref="MaxNameLength"/> characters.</summary>
    public static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var sb = new StringBuilder(name.Length);
        bool space = false;
        foreach (char c in name.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }
            if (char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        string clean = sb.ToString();
        if (clean.Length > MaxNameLength)
        {
            // Do not cut a surrogate pair in half.
            int cut = MaxNameLength;
            if (char.IsHighSurrogate(clean[cut - 1])) cut--;
            clean = clean[..cut].TrimEnd();
        }
        return clean;
    }

    /// <summary>A player id that is safe as a file name: 1–64 of [A-Za-z0-9_-], not "local" (the host's own file).</summary>
    public static bool IsValidPlayerId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
        if (string.Equals(id, "local", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (char c in id)
        {
            bool ok = c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-';
            if (!ok) return false;
        }
        return true;
    }

    /// <summary>
    /// Handshake check of a Hello. <paramref name="connected"/> = players already in the world (including
    /// the host's own player). Null = accepted.
    /// </summary>
    public static RejectMsg CheckHello(HelloMsg hello, IReadOnlyCollection<PlayerInfo> connected, int maxPlayers, string serverGameVersion, bool proven = false, string data = null, int generator = 0)
    {
        if (hello == null) return new RejectMsg(RejectReason.Protocol, "Ungültige Anmeldung.");
        var fit = JoinFit.Check(hello.GameVersion, hello.ProtocolVersion, hello.Generator, hello.Data, serverGameVersion, NetConst.ProtocolVersion, generator, data); // 0.49: base data and generator too
        if (!fit.Ok) return new RejectMsg(hello.ProtocolVersion != NetConst.ProtocolVersion ? RejectReason.Version : RejectReason.Data, fit.Text, fit.Kind);
        if (!IsValidPlayerId(hello.PlayerId)) return new RejectMsg(RejectReason.BadPlayerId, "Ungültige Spieler-Id.");
        if (!proven && !PlayerIdentities.IsValidKey(hello.Key)) return new RejectMsg(RejectReason.BadPlayerId, "Ungültiger Spieler-Schlüssel."); // 0.43
        string name = CleanName(hello.Name);
        if (name.Length == 0) return new RejectMsg(RejectReason.NoName, "Bitte einen Spielernamen eingeben.");
        if (connected.Count >= maxPlayers) return new RejectMsg(RejectReason.Full, $"Der Server ist voll ({connected.Count} von {maxPlayers} Spielern).");
        foreach (var p in connected)
        {
            if (string.Equals(p.PlayerId, hello.PlayerId, StringComparison.OrdinalIgnoreCase))
                return new RejectMsg(RejectReason.AlreadyConnected, "Dieser Spieler ist bereits verbunden.");
        }
        foreach (var p in connected)
        {
            if (string.Equals(CleanName(p.Name), name, StringComparison.OrdinalIgnoreCase))
                return new RejectMsg(RejectReason.NameTaken, $"Der Name „{name}“ ist bereits vergeben.");
        }
        return null;
    }

    /// <summary>
    /// Could a player have moved from (fromX, fromZ) to (toX, toZ) in <paramref name="seconds"/>?
    /// Allows <see cref="SpeedFactor"/> × run speed plus <see cref="MoveSlack"/>; the time counts at most <see cref="MaxMoveInterval"/>.
    /// </summary>
    public static bool MovePlausible(double fromX, double fromZ, double toX, double toZ, double seconds, double runSpeed)
    {
        if (!double.IsFinite(toX) || !double.IsFinite(toZ)) return false;
        double dt = Math.Clamp(seconds, 0, MaxMoveInterval);
        double allowed = runSpeed * SpeedFactor * dt + MoveSlack;
        double dx = toX - fromX, dz = toZ - fromZ;
        return dx * dx + dz * dz <= allowed * allowed;
    }

    /// <summary>
    /// True if two movement states differ visibly (position by more than 1 cm, facing, speed, tool,
    /// swing, swimming); the sequence number is ignored. Unchanged states are only resent as heartbeat.
    /// </summary>
    public static bool MoveDiffers(MoveState a, MoveState b)
    {
        double dx = a.X - b.X, dz = a.Z - b.Z;
        return dx * dx + dz * dz > 1e-4
            || Math.Abs(a.Elevation - b.Elevation) > 0.01f
            || Math.Abs(a.Facing - b.Facing) > 0.005f
            || Math.Abs(a.Speed - b.Speed) > 0.05f
            || Math.Abs(a.WorkPhase - b.WorkPhase) > 0.001f
            || a.Swimming != b.Swimming || a.Airborne != b.Airborne
            || !string.Equals(a.Tool, b.Tool, StringComparison.Ordinal);
    }

    /// <summary>
    /// Colour for a joining player: the lowest index not in use, starting at 1 (0 is the host's
    /// own player and the single-player look; a dedicated server hands it out last).
    /// </summary>
    public static int FreeColor(IEnumerable<int> used)
    {
        var set = new HashSet<int>(used);
        for (int i = 1; i < NetConst.ColorCount; i++)
            if (!set.Contains(i)) return i;
        if (!set.Contains(0)) return 0;
        // More players than colours: repeat the least used one.
        return Enumerable.Range(1, NetConst.ColorCount - 1).OrderBy(i => used.Count(u => u == i)).First();
    }

    /// <summary>
    /// Parses "host", "host:port", "[v6]:port" or a bare IPv6 address. False if the host is empty
    /// or the port is not 1..65535.
    /// </summary>
    public static bool TryParseAddress(string text, int defaultPort, out string host, out int port)
    {
        host = null;
        port = defaultPort;
        text = (text ?? "").Trim();
        if (text.Length == 0) return false;
        string portText = null;
        if (text.StartsWith('['))
        {
            int close = text.IndexOf(']');
            if (close < 0) return false;
            host = text[1..close];
            string rest = text[(close + 1)..];
            if (rest.Length > 0)
            {
                if (rest[0] != ':') return false;
                portText = rest[1..];
            }
        }
        else
        {
            int first = text.IndexOf(':');
            int last = text.LastIndexOf(':');
            if (first >= 0 && first == last)
            {
                host = text[..first];
                portText = text[(first + 1)..];
            }
            else host = text; // no port, or a bare IPv6 address
        }
        host = host.Trim();
        if (host.Length == 0) return false;
        if (portText != null)
        {
            if (!int.TryParse(portText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port)) return false;
        }
        return port is >= 1 and <= 65535;
    }
}
