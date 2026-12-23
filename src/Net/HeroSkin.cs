using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Gnomeworks.Net;

/// <summary>One adjustable property of the hero's look. The order is the order in the skin code: only ever append.</summary>
public enum SkinSlot
{
    // styles (index into SkinSpec.Options)
    Hat, Hair, Beard, Moustache, Nose, Ears, Eyes, Glasses, Mouth, Feet, Back, Tail, Shoulder,
    // colours (0 = the usual colour of the part, else 1 + index into HeroSkin.Palette)
    SkinColor, HatColor, CoatColor, PantsColor, FeetColor, BeardColor, ExtraColor,
    // sizes in percent, angles in degrees
    Height, HeadSize, Belly, HandSize, FootWidth, FootLength,
    HatSize, HatHeight, BeardLength, BeardWidth, MoustacheSize,
    NoseSize, NoseLength, EarSize, EarLength, EarAngle, EyeSize, EyeDistance, BrowSize, MouthWidth, MouthHeight,
}

public enum SkinKind { Style, Color, Size }

/// <summary>Range, default and German name of a <see cref="SkinSlot"/>.</summary>
public sealed record SkinSpec(SkinSlot Slot, SkinKind Kind, string Label, int Min, int Max, int Default, string[] Options = null);

/// <summary>
/// The look of a hero: one whole number per <see cref="SkinSlot"/>, always inside its range. It travels as a short text
/// (<see cref="Code"/>, "h1:" and the values) in the settings, the Hello and the PlayerInfo. Reading never fails: missing,
/// unknown or impossible values become the default or the nearest allowed value, so a manipulated client cannot send
/// others a broken or giant figure. Godot-free; the figure itself is built by World/CharacterModelSkin.cs.
/// </summary>
public sealed class HeroSkin : IEquatable<HeroSkin>
{
    const string Prefix = "h1:";
    /// <summary>Longer codes are not read at all.</summary>
    public const int MaxCodeLength = 400;

    static SkinSpec Style(SkinSlot s, string label, params string[] options) => new(s, SkinKind.Style, label, 0, options.Length - 1, 0, options);
    static SkinSpec Colour(SkinSlot s, string label) => new(s, SkinKind.Color, label, 0, Palette.Length, 0);
    static SkinSpec Size(SkinSlot s, string label, int min, int max, int def = 100) => new(s, SkinKind.Size, label, min, max, def);

    /// <summary>Colours to choose from (sRGB hex).</summary>
    public static readonly string[] Palette =
    {
        "F6D7BF", "E9AD87", "C68A5E", "8A5636", "5C3A28", "BFE08A", "5FB04A", "2F6B3A",
        "3FB8AF", "7CC8F2", "2F6FC4", "1E2F63", "7A3FB0", "C78BE8", "F28AC0", "D8317A",
        "D0342C", "8C1C1C", "F07A22", "F7C52B", "FFF2A8", "FFFFFF", "A9B0B6", "55595E",
        "1B1B20", "7A4B28", "D9A441", "D8D2C4",
    };

    // Options are referred to by index here and in CharacterModelSkin.cs: only ever append.
    public static readonly IReadOnlyList<SkinSpec> Specs = new[]
    {
        Style(SkinSlot.Hat, "Kopfbedeckung", "Zipfelmütze", "Keine", "Zauberhut", "Wikingerhelm", "Krone", "Zylinder", "Kochmütze", "Piratenhut",
            "Propellermütze", "Narrenkappe", "Fliegenpilz", "Weihnachtsmütze", "Kürbis", "Antennen", "Einhorn", "Drachenhörner", "Uhrwerkkrone"),
        Style(SkinSlot.Hair, "Haare", "Normal", "Keine", "Lockenkugel", "Irokese"),
        Style(SkinSlot.Beard, "Bart", "Rauschebart", "Keiner", "Zwei Zöpfe", "Ziegenbart"),
        Style(SkinSlot.Moustache, "Schnurrbart", "Normal", "Keiner", "Gezwirbelt"),
        Style(SkinSlot.Nose, "Nase", "Knolle", "Clownsnase", "Hexennase", "Schweinerüssel", "Karotte", "Keine"),
        Style(SkinSlot.Ears, "Ohren", "Spitz", "Rund", "Hase", "Elefant", "Keine"),
        Style(SkinSlot.Eyes, "Augen", "Normal", "Glubschaugen", "Zyklop", "Alien", "Müde"),
        Style(SkinSlot.Glasses, "Brille", "Keine", "Nickelbrille", "Sonnenbrille", "Augenklappe", "Monokel"),
        Style(SkinSlot.Mouth, "Mund", "Versteckt", "Lächeln", "Breites Grinsen", "Staunen", "Zunge raus", "Vampirzähne", "Hasenzähne", "Entenschnabel", "Schmollmund"),
        Style(SkinSlot.Feet, "Füße", "Stiefel", "Barfuß", "Clownsschuhe", "Entenfüße", "Hasenpfoten", "Holzbein"),
        Style(SkinSlot.Back, "Rücken", "Nichts", "Umhang", "Drachenflügel", "Feenflügel", "Rucksack", "Schildkrötenpanzer"),
        Style(SkinSlot.Tail, "Schwanz", "Keiner", "Drache", "Puschel", "Teufel"),
        Style(SkinSlot.Shoulder, "Schulter", "Niemand", "Papagei", "Frosch"),
        Colour(SkinSlot.SkinColor, "Haut"), Colour(SkinSlot.HatColor, "Kopfbedeckung"), Colour(SkinSlot.CoatColor, "Jacke"), Colour(SkinSlot.PantsColor, "Hose"),
        Colour(SkinSlot.FeetColor, "Schuhe"), Colour(SkinSlot.BeardColor, "Bart und Haare"), Colour(SkinSlot.ExtraColor, "Extras (Umhang, Flügel …)"),
        Size(SkinSlot.Height, "Körpergröße", 85, 115), Size(SkinSlot.HeadSize, "Kopf", 75, 150), Size(SkinSlot.Belly, "Bauch", 80, 135),
        Size(SkinSlot.HandSize, "Hände", 80, 200), Size(SkinSlot.FootWidth, "Fußbreite", 80, 125), Size(SkinSlot.FootLength, "Fußlänge", 75, 260),
        Size(SkinSlot.HatSize, "Hutgröße", 85, 150), Size(SkinSlot.HatHeight, "Huthöhe", 50, 180),
        Size(SkinSlot.BeardLength, "Bartlänge", 35, 140), Size(SkinSlot.BeardWidth, "Bartbreite", 70, 140), Size(SkinSlot.MoustacheSize, "Schnurrbart", 60, 190),
        Size(SkinSlot.NoseSize, "Nasengröße", 40, 300), Size(SkinSlot.NoseLength, "Nasenlänge", 60, 400),
        Size(SkinSlot.EarSize, "Ohrengröße", 50, 300), Size(SkinSlot.EarLength, "Ohrenlänge", 50, 250), Size(SkinSlot.EarAngle, "Ohren hängen / stehen", -60, 60, 0),
        Size(SkinSlot.EyeSize, "Augengröße", 60, 260), Size(SkinSlot.EyeDistance, "Augenabstand", 70, 170), Size(SkinSlot.BrowSize, "Augenbrauen", 50, 250),
        Size(SkinSlot.MouthWidth, "Mundbreite", 50, 220), Size(SkinSlot.MouthHeight, "Mundhöhe", 50, 220),
    };

    readonly int[] _v;

    HeroSkin(int[] values) => _v = values;

    /// <summary>The gnome of the logo.</summary>
    public static readonly HeroSkin Default = new(Specs.Select(s => s.Default).ToArray());

    public int this[SkinSlot slot] => _v[(int)slot];
    public static SkinSpec Spec(SkinSlot slot) => Specs[(int)slot];
    public bool IsDefault => Equals(Default);
    /// <summary>A size as a factor (100 % = 1).</summary>
    public float Factor(SkinSlot slot) => this[slot] / 100f;

    /// <summary>The same look with one value changed (kept inside its range).</summary>
    public HeroSkin With(SkinSlot slot, int value)
    {
        var v = (int[])_v.Clone();
        v[(int)slot] = Clamp((int)slot, value);
        return new HeroSkin(v);
    }

    static int Clamp(int slot, int value) => Math.Clamp(value, Specs[slot].Min, Specs[slot].Max);

    /// <summary>Text form; trailing defaults are left out. Null for the default look (nothing to send).</summary>
    public string Code
    {
        get
        {
            int n = _v.Length;
            while (n > 0 && _v[n - 1] == Specs[n - 1].Default) n--;
            return n == 0 ? null : Prefix + string.Join(",", _v.Take(n).Select(i => i.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Reads a code from anywhere; whatever is wrong with it falls back to the default.</summary>
    public static HeroSkin Parse(string code)
    {
        code = code?.Trim();
        if (string.IsNullOrEmpty(code) || code.Length > MaxCodeLength || !code.StartsWith(Prefix, StringComparison.Ordinal)) return Default;
        var v = (int[])Default._v.Clone();
        var parts = code[Prefix.Length..].Split(',');
        for (int i = 0; i < parts.Length && i < v.Length; i++)
            if (int.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)) v[i] = Clamp(i, value);
        return new HeroSkin(v);
    }

    /// <summary>A code as it may be stored and passed on to others (null = default look).</summary>
    public static string Clean(string code) => Parse(code).Code;

    /// <summary>0.49: the hat of the wonder's costume; the editor offers it once a wonder was finished (GameSettings.WonderFinished).</summary>
    public const int WonderHat = 16;
    public const string WonderCostume = "Weltenuhr";
    /// <summary>A part only players with a finished wonder can choose. Others see it on them like everything else.</summary>
    public static bool Reward(SkinSlot slot, int value) => slot == SkinSlot.Hat && value == WonderHat;
    public bool HasReward => Reward(SkinSlot.Hat, this[SkinSlot.Hat]);

    /// <summary>A random funny look: every style and colour may come up, sizes stay moderate most of the time.</summary>
    public static HeroSkin Random(Random rng)
    {
        var v = new int[Specs.Count];
        for (int i = 0; i < v.Length; i++)
        {
            var s = Specs[i];
            v[i] = s.Kind switch
            {
                SkinKind.Style => s.Slot is SkinSlot.Glasses or SkinSlot.Back or SkinSlot.Tail or SkinSlot.Shoulder && rng.Next(2) == 0 ? 0 : rng.Next(s.Slot == SkinSlot.Hat ? WonderHat : s.Max + 1), // not the reward
                SkinKind.Color => rng.Next(s.Max + 1),
                _ => rng.Next(3) == 0 ? rng.Next(s.Min, s.Max + 1) : (s.Default * 2 + rng.Next(s.Min, s.Max + 1)) / 3,
            };
        }
        return new HeroSkin(v);
    }

    public bool Equals(HeroSkin other) => other != null && _v.AsSpan().SequenceEqual(other._v);
    public override bool Equals(object obj) => Equals(obj as HeroSkin);
    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (int i in _v) h.Add(i);
        return h.ToHashCode();
    }

    // ---------------------------------------------------------------- costumes

    /// <summary>1 + palette index of a colour (compile-time names would only repeat the hex values).</summary>
    static int C(string hex) => Array.IndexOf(Palette, hex) is >= 0 and var i ? i + 1 : throw new ArgumentException(hex);

    static HeroSkin Of(params (SkinSlot Slot, int Value)[] set)
    {
        var v = (int[])Default._v.Clone();
        foreach (var (slot, value) in set)
            v[(int)slot] = Clamp((int)slot, value) == value ? value : throw new ArgumentOutOfRangeException(slot.ToString());
        return new HeroSkin(v);
    }

    static int O(SkinSlot slot, string option) => Array.IndexOf(Spec(slot).Options, option) is >= 0 and var i ? i : throw new ArgumentException(option);
    static (SkinSlot, int) S(SkinSlot slot, string option) => (slot, O(slot, option));
    static (SkinSlot, int) K(SkinSlot slot, string hex) => (slot, C(hex));

    /// <summary>The ready-made costumes of the skin editor.</summary>
    public static readonly IReadOnlyList<(string Name, HeroSkin Skin)> Costumes = new[]
    {
        ("Gnom", Default),
        ("Zauberer", Of(S(SkinSlot.Hat, "Zauberhut"), S(SkinSlot.Back, "Umhang"), S(SkinSlot.Glasses, "Nickelbrille"), K(SkinSlot.HatColor, "7A3FB0"), K(SkinSlot.CoatColor, "7A3FB0"),
            K(SkinSlot.PantsColor, "1E2F63"), K(SkinSlot.BeardColor, "FFFFFF"), K(SkinSlot.ExtraColor, "1E2F63"), (SkinSlot.BeardLength, 135), (SkinSlot.BrowSize, 200), (SkinSlot.NoseLength, 150))),
        ("Wikinger", Of(S(SkinSlot.Hat, "Wikingerhelm"), S(SkinSlot.Beard, "Zwei Zöpfe"), K(SkinSlot.BeardColor, "F07A22"), K(SkinSlot.CoatColor, "7A4B28"), K(SkinSlot.PantsColor, "55595E"),
            (SkinSlot.Belly, 115), (SkinSlot.HandSize, 135), (SkinSlot.MoustacheSize, 150), (SkinSlot.BrowSize, 170))),
        ("Pirat", Of(S(SkinSlot.Hat, "Piratenhut"), S(SkinSlot.Glasses, "Augenklappe"), S(SkinSlot.Feet, "Holzbein"), S(SkinSlot.Shoulder, "Papagei"), S(SkinSlot.Beard, "Ziegenbart"),
            S(SkinSlot.Moustache, "Gezwirbelt"), S(SkinSlot.Mouth, "Lächeln"), K(SkinSlot.HatColor, "1B1B20"), K(SkinSlot.CoatColor, "8C1C1C"), K(SkinSlot.BeardColor, "1B1B20"), K(SkinSlot.PantsColor, "D8D2C4"))),
        ("Clown", Of(S(SkinSlot.Hat, "Keine"), S(SkinSlot.Hair, "Lockenkugel"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Nose, "Clownsnase"), S(SkinSlot.Eyes, "Glubschaugen"),
            S(SkinSlot.Mouth, "Breites Grinsen"), S(SkinSlot.Feet, "Clownsschuhe"), K(SkinSlot.SkinColor, "FFFFFF"), K(SkinSlot.CoatColor, "F7C52B"), K(SkinSlot.PantsColor, "2F6FC4"),
            K(SkinSlot.FeetColor, "D0342C"), K(SkinSlot.BeardColor, "F07A22"), (SkinSlot.NoseSize, 130), (SkinSlot.MouthWidth, 150), (SkinSlot.FootLength, 170), (SkinSlot.HandSize, 140))),
        ("König", Of(S(SkinSlot.Hat, "Krone"), S(SkinSlot.Back, "Umhang"), S(SkinSlot.Moustache, "Gezwirbelt"), K(SkinSlot.HatColor, "F7C52B"), K(SkinSlot.CoatColor, "1E2F63"), K(SkinSlot.ExtraColor, "D0342C"),
            K(SkinSlot.PantsColor, "FFFFFF"), (SkinSlot.Belly, 130), (SkinSlot.BeardLength, 70))),
        ("Quietscheente", Of(S(SkinSlot.Hat, "Keine"), S(SkinSlot.Hair, "Irokese"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Nose, "Keine"), S(SkinSlot.Ears, "Keine"),
            S(SkinSlot.Eyes, "Glubschaugen"), S(SkinSlot.Mouth, "Entenschnabel"), S(SkinSlot.Feet, "Entenfüße"), S(SkinSlot.Tail, "Puschel"), K(SkinSlot.SkinColor, "F7C52B"), K(SkinSlot.CoatColor, "F7C52B"),
            K(SkinSlot.PantsColor, "F7C52B"), K(SkinSlot.FeetColor, "F07A22"), K(SkinSlot.BeardColor, "F7C52B"), K(SkinSlot.ExtraColor, "F7C52B"), (SkinSlot.Belly, 130), (SkinSlot.HeadSize, 120),
            (SkinSlot.MouthWidth, 130))),
        ("Hase", Of(S(SkinSlot.Hat, "Keine"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Ears, "Hase"), S(SkinSlot.Mouth, "Hasenzähne"), S(SkinSlot.Feet, "Hasenpfoten"),
            S(SkinSlot.Tail, "Puschel"), K(SkinSlot.SkinColor, "FFFFFF"), K(SkinSlot.CoatColor, "F28AC0"), K(SkinSlot.PantsColor, "FFFFFF"), K(SkinSlot.FeetColor, "FFFFFF"), K(SkinSlot.BeardColor, "FFFFFF"),
            K(SkinSlot.ExtraColor, "FFFFFF"), (SkinSlot.NoseSize, 60), (SkinSlot.EyeSize, 150), (SkinSlot.FootLength, 150), (SkinSlot.EarSize, 130))),
        ("Vampir", Of(S(SkinSlot.Hat, "Zylinder"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Mouth, "Vampirzähne"), S(SkinSlot.Back, "Umhang"), S(SkinSlot.Glasses, "Monokel"),
            K(SkinSlot.SkinColor, "A9B0B6"), K(SkinSlot.HatColor, "1B1B20"), K(SkinSlot.CoatColor, "1B1B20"), K(SkinSlot.PantsColor, "1B1B20"), K(SkinSlot.FeetColor, "1B1B20"), K(SkinSlot.BeardColor, "1B1B20"),
            K(SkinSlot.ExtraColor, "8C1C1C"), (SkinSlot.EarSize, 130), (SkinSlot.EarAngle, 25), (SkinSlot.Belly, 82), (SkinSlot.MouthWidth, 130), (SkinSlot.NoseSize, 80), (SkinSlot.BrowSize, 180))),
        ("Koch", Of(S(SkinSlot.Hat, "Kochmütze"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Gezwirbelt"), S(SkinSlot.Mouth, "Lächeln"), K(SkinSlot.HatColor, "FFFFFF"), K(SkinSlot.CoatColor, "FFFFFF"),
            K(SkinSlot.PantsColor, "55595E"), K(SkinSlot.BeardColor, "5C3A28"), (SkinSlot.Belly, 135), (SkinSlot.MoustacheSize, 160), (SkinSlot.NoseSize, 125))),
        ("Hofnarr", Of(S(SkinSlot.Hat, "Narrenkappe"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Mouth, "Zunge raus"), S(SkinSlot.Nose, "Hexennase"), S(SkinSlot.Eyes, "Glubschaugen"),
            K(SkinSlot.HatColor, "D8317A"), K(SkinSlot.CoatColor, "7A3FB0"), K(SkinSlot.PantsColor, "F7C52B"), K(SkinSlot.FeetColor, "5FB04A"), K(SkinSlot.ExtraColor, "F7C52B"),
            (SkinSlot.FootLength, 180), (SkinSlot.EarSize, 160), (SkinSlot.Belly, 90))),
        ("Pilzling", Of(S(SkinSlot.Hat, "Fliegenpilz"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Mouth, "Staunen"), S(SkinSlot.Feet, "Barfuß"), S(SkinSlot.Hair, "Keine"),
            S(SkinSlot.Shoulder, "Frosch"), K(SkinSlot.SkinColor, "F6D7BF"), K(SkinSlot.HatColor, "D0342C"), K(SkinSlot.CoatColor, "D8D2C4"), K(SkinSlot.PantsColor, "D8D2C4"), (SkinSlot.HatSize, 105),
            (SkinSlot.HeadSize, 125), (SkinSlot.NoseSize, 60), (SkinSlot.EyeSize, 150))),
        ("Weihnachtsmann", Of(S(SkinSlot.Hat, "Weihnachtsmütze"), S(SkinSlot.Back, "Rucksack"), S(SkinSlot.Glasses, "Nickelbrille"), K(SkinSlot.HatColor, "D0342C"), K(SkinSlot.CoatColor, "D0342C"),
            K(SkinSlot.PantsColor, "D0342C"), K(SkinSlot.FeetColor, "1B1B20"), K(SkinSlot.BeardColor, "FFFFFF"), K(SkinSlot.ExtraColor, "7A4B28"), (SkinSlot.Belly, 135), (SkinSlot.BeardWidth, 125))),
        ("Kürbiskopf", Of(S(SkinSlot.Hat, "Kürbis"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Mouth, "Breites Grinsen"), S(SkinSlot.Tail, "Teufel"), S(SkinSlot.Back, "Umhang"),
            K(SkinSlot.SkinColor, "BFE08A"), K(SkinSlot.HatColor, "F07A22"), K(SkinSlot.CoatColor, "2F6B3A"), K(SkinSlot.PantsColor, "1B1B20"), K(SkinSlot.ExtraColor, "1B1B20"), (SkinSlot.EyeSize, 160))),
        ("Alien", Of(S(SkinSlot.Hat, "Antennen"), S(SkinSlot.Hair, "Keine"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Nose, "Keine"), S(SkinSlot.Eyes, "Alien"), S(SkinSlot.Ears, "Rund"),
            S(SkinSlot.Mouth, "Staunen"), S(SkinSlot.Feet, "Barfuß"), K(SkinSlot.SkinColor, "5FB04A"), K(SkinSlot.HatColor, "BFE08A"), K(SkinSlot.CoatColor, "A9B0B6"), K(SkinSlot.PantsColor, "55595E"),
            (SkinSlot.HeadSize, 145), (SkinSlot.EyeSize, 150), (SkinSlot.Belly, 80), (SkinSlot.MouthWidth, 60), (SkinSlot.EarSize, 60))),
        ("Einhorn", Of(S(SkinSlot.Hat, "Einhorn"), S(SkinSlot.Hair, "Irokese"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Back, "Feenflügel"), S(SkinSlot.Tail, "Puschel"),
            S(SkinSlot.Mouth, "Lächeln"), K(SkinSlot.SkinColor, "FFFFFF"), K(SkinSlot.HatColor, "F7C52B"), K(SkinSlot.CoatColor, "C78BE8"), K(SkinSlot.PantsColor, "F28AC0"), K(SkinSlot.FeetColor, "D8317A"),
            K(SkinSlot.BeardColor, "D8317A"), K(SkinSlot.ExtraColor, "7CC8F2"), (SkinSlot.EyeSize, 170), (SkinSlot.EarAngle, 35), (SkinSlot.NoseSize, 80))),
        ("Drache", Of(S(SkinSlot.Hat, "Drachenhörner"), S(SkinSlot.Hair, "Irokese"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Nose, "Schweinerüssel"), S(SkinSlot.Mouth, "Vampirzähne"),
            S(SkinSlot.Feet, "Barfuß"), S(SkinSlot.Back, "Drachenflügel"), S(SkinSlot.Tail, "Drache"), K(SkinSlot.SkinColor, "5FB04A"), K(SkinSlot.HatColor, "D8D2C4"), K(SkinSlot.CoatColor, "2F6B3A"),
            K(SkinSlot.PantsColor, "2F6B3A"), K(SkinSlot.BeardColor, "D0342C"), K(SkinSlot.ExtraColor, "F07A22"), (SkinSlot.MouthWidth, 170), (SkinSlot.NoseLength, 160), (SkinSlot.FootLength, 140),
            (SkinSlot.EyeSize, 140))),
        ("Zyklop", Of(S(SkinSlot.Hat, "Propellermütze"), S(SkinSlot.Hair, "Keine"), S(SkinSlot.Beard, "Keiner"), S(SkinSlot.Moustache, "Keiner"), S(SkinSlot.Eyes, "Zyklop"), S(SkinSlot.Ears, "Elefant"),
            S(SkinSlot.Mouth, "Zunge raus"), S(SkinSlot.Back, "Schildkrötenpanzer"), K(SkinSlot.SkinColor, "7CC8F2"), K(SkinSlot.HatColor, "D0342C"), K(SkinSlot.CoatColor, "F07A22"), K(SkinSlot.PantsColor, "1E2F63"),
            K(SkinSlot.ExtraColor, "2F6B3A"), (SkinSlot.HeadSize, 130), (SkinSlot.HandSize, 170), (SkinSlot.MouthWidth, 160), (SkinSlot.NoseSize, 70))),
        (WonderCostume, Of(S(SkinSlot.Hat, "Uhrwerkkrone"), S(SkinSlot.Back, "Umhang"), S(SkinSlot.Glasses, "Monokel"), S(SkinSlot.Moustache, "Gezwirbelt"), K(SkinSlot.HatColor, "F7C52B"), K(SkinSlot.CoatColor, "D9A441"),
            K(SkinSlot.PantsColor, "7A4B28"), K(SkinSlot.FeetColor, "D9A441"), K(SkinSlot.BeardColor, "FFFFFF"), K(SkinSlot.ExtraColor, "F7C52B"), (SkinSlot.MoustacheSize, 140), (SkinSlot.HandSize, 115))), // 0.49
    };
}
