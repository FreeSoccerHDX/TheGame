using System;
using System.Linq;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Looks of the hero (Net/HeroSkin.cs): code, limits, costumes, the way over the network.</summary>
public static class SkinTests
{
    public static void Register(Action<string, Action> add)
    {
        add("skin: code round trip, default is null", RoundTrip);
        add("skin: broken and hostile codes stay inside the limits", Hostile);
        add("skin: costumes are valid and all different", Costumes);
        add("skin: hello and player info carry it, older messages have none", Network);
    }

    static void RoundTrip()
    {
        Assert.Equal(null, HeroSkin.Default.Code, "default code");
        Assert.True(HeroSkin.Parse(null).IsDefault && HeroSkin.Parse("").IsDefault, "nothing = default");
        Assert.Equal(Enum.GetValues<SkinSlot>().Length, HeroSkin.Specs.Count, "a spec for every slot");
        for (int i = 0; i < HeroSkin.Specs.Count; i++) Assert.Equal((SkinSlot)i, HeroSkin.Specs[i].Slot, "spec order");
        var rng = new Random(1);
        for (int i = 0; i < 200; i++)
        {
            var skin = HeroSkin.Random(rng);
            Assert.True(HeroSkin.Parse(skin.Code).Equals(skin), $"round trip {skin.Code}");
            Assert.True((skin.Code?.Length ?? 0) <= HeroSkin.MaxCodeLength, "code length");
        }
    }

    static void Hostile()
    {
        foreach (string bad in new[] { "x", "h1", "h1:", "h2:1,2", "h1:a,b,,", new string('9', 5000), "h1:" + new string(',', 390), "h1:99999999999999999999" })
            Assert.True(HeroSkin.Parse(bad).IsDefault, $"'{bad[..Math.Min(20, bad.Length)]}' = default");
        foreach (int v in new[] { int.MinValue, -1, 100000, int.MaxValue })
        {
            var skin = HeroSkin.Parse("h1:" + string.Join(",", Enumerable.Repeat(v, 30)));
            foreach (var s in HeroSkin.Specs) Assert.True(skin[s.Slot] >= s.Min && skin[s.Slot] <= s.Max, $"{s.Slot} clamped");
        }
        Assert.Equal(HeroSkin.Clean("h1:2"), HeroSkin.Clean(" h1:2,0,0\n"), "cleaned text is the short form");
    }

    static void Costumes()
    {
        Assert.True(HeroSkin.Costumes.Count >= 15, "enough costumes");
        Assert.Equal(HeroSkin.Costumes.Count, HeroSkin.Costumes.Select(c => c.Skin).Distinct().Count(), "different looks");
        Assert.Equal(HeroSkin.Costumes.Count, HeroSkin.Costumes.Select(c => c.Name).Distinct().Count(), "different names");
    }

    static void Network()
    {
        string code = HeroSkin.Costumes[1].Skin.Code;
        var hello = new HelloMsg(NetConst.ProtocolVersion, "x", "id", "key", "Anna", null, code);
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(hello), out var m, out string e1), $"hello ({e1})");
        Assert.Equal(code, ((HelloMsg)m).Skin, "hello skin");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new LookMsg(3, code)), out var look, out _) && look is LookMsg { NetId: 3 } l && l.Skin == code, "a changed look round-trips");
        var joined = new PlayerJoinedMsg(new PlayerInfo(3, "id", "Anna", 1, code));
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(joined), out m, out string e2), $"joined ({e2})");
        Assert.Equal(code, ((PlayerJoinedMsg)m).Player.Skin, "joined skin");
        byte[] old = System.Text.Encoding.UTF8.GetBytes("{\"$m\":\"joined\",\"player\":{\"netId\":2,\"playerId\":\"a\",\"name\":\"Ben\",\"colorIndex\":1}}");
        Assert.True(NetCodec.TryDecode(old, out m, out string e3), $"message without a skin ({e3})");
        Assert.True(HeroSkin.Parse(((PlayerJoinedMsg)m).Player.Skin).IsDefault, "no skin = default");
    }
}
