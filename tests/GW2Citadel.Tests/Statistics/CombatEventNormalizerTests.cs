using System.Text.Json;
using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class CombatEventNormalizerTests
{
    private static readonly DateTimeOffset ReceivedAt =
        new(2026, 8, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DirectDamageNormalizesActorTargetAndPositiveAmount()
    {
        using var json = JsonDocument.Parse(Combat(value: 1840));

        var records = new CombatEventNormalizer().NormalizeArc(json.RootElement, ReceivedAt);

        var damage = Assert.Single(records, x => x.Kind == NormalizedEventKind.Damage);
        Assert.Equal((ulong)10, damage.Actor!.Id);
        Assert.Equal("Semimira", damage.Actor.DisplayName);
        Assert.Equal((ulong)20, damage.Target!.Id);
        Assert.Equal("Veteran Wolf", damage.Target.DisplayName);
        Assert.Equal(1840, damage.Amount);
        Assert.Equal(1000, damage.ProviderTime);
        Assert.Equal("ArcDPS", damage.Source);
    }

    [Theory]
    [InlineData(-400, 0, 0)]
    [InlineData(400, 1, 0)]
    [InlineData(400, 0, 1)]
    public void InvalidStateOrActivationEventsDoNotCreateDamage(
        int value,
        byte stateChange,
        byte activation)
    {
        using var json = JsonDocument.Parse(Combat(value, stateChange, activation));

        var records = new CombatEventNormalizer().NormalizeArc(json.RootElement, ReceivedAt);

        Assert.DoesNotContain(records, x => x.Kind == NormalizedEventKind.Damage);
    }

    [Fact]
    public void LegacyEnvelopeNormalizesConditionDamage()
    {
        using var json = JsonDocument.Parse(Combat(value: 0, buffDamage: 320, legacy: true));

        var damage = Assert.Single(
            new CombatEventNormalizer().NormalizeArc(json.RootElement, ReceivedAt),
            x => x.Kind == NormalizedEventKind.Damage);

        Assert.Equal(320, damage.Amount);
    }

    [Fact]
    public void HealingProviderCreatesHealingRecordWithRecipientAndSkill()
    {
        using var json = JsonDocument.Parse("""
            {"type":"HealingEvent","targetId":42,"targetName":"Raven","amount":900,
             "targetProfession":4,"targetElite":55,"skillName":"Water Spirit","time":1000}
            """);

        var healing = Assert.Single(
            new CombatEventNormalizer().NormalizeHealing(json.RootElement, ReceivedAt));

        Assert.Equal(NormalizedEventKind.Healing, healing.Kind);
        Assert.Equal("Raven", healing.Target!.DisplayName);
        Assert.Equal((uint)4, healing.Target.Profession);
        Assert.Equal((uint)55, healing.Target.Elite);
        Assert.Equal("Water Spirit", healing.SkillName);
        Assert.Equal(900, healing.Amount);
        Assert.Equal("HealingStats", healing.Source);
    }

    [Fact]
    public void MalformedSupportedMessageCreatesParseErrorWithoutThrowing()
    {
        using var json = JsonDocument.Parse("""{"type":"CombatEvent","data":"bad"}""");

        var result = Assert.Single(
            new CombatEventNormalizer().NormalizeArc(json.RootElement, ReceivedAt));

        Assert.Equal(NormalizedEventKind.ParseError, result.Kind);
        Assert.Equal("Malformed CombatEvent payload", result.Status);
    }

    [Fact]
    public void UnsupportedMessageIsIgnored()
    {
        using var json = JsonDocument.Parse("""{"type":"BridgeInfo","data":{}}""");

        Assert.Empty(new CombatEventNormalizer().NormalizeArc(json.RootElement, ReceivedAt));
    }

    private static string Combat(
        int value,
        byte stateChange = 0,
        byte activation = 0,
        int buffDamage = 0,
        bool legacy = false)
    {
        string payload = $$"""
            {
              "src":{"id":10,"name":"Semimira","prof":4,"elite":55,"team":1,"self":1},
              "dst":{"id":20,"name":"Veteran Wolf","prof":0,"elite":0,"team":0,"self":0},
              "ev":{"time":1000,"src_instid":1,"dst_instid":2,"value":{{value}},
                    "buff_dmg":{{buffDamage}},"buff":{{(buffDamage > 0 ? 1 : 0)}},"skillid":123,
                    "is_statechange":{{stateChange}},"is_activation":{{activation}}}
            }
            """;
        return legacy
            ? $$"""{"type":"combat","combat":{{payload}}}"""
            : $$"""{"type":"CombatEvent","data":{{payload}}}""";
    }
}
