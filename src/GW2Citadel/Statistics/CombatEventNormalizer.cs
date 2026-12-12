using System;
using System.Collections.Generic;
using System.Text.Json;

namespace GW2Citadel.Statistics;

public sealed class CombatEventNormalizer
{
    public IReadOnlyList<NormalizedCombatEvent> NormalizeArc(
        JsonElement message,
        DateTimeOffset receivedAt)
    {
        if (!TryString(message, "type", out string type))
            return Array.Empty<NormalizedCombatEvent>();

        JsonElement payload;
        if (type.Equals("CombatEvent", StringComparison.OrdinalIgnoreCase))
        {
            if (!message.TryGetProperty("data", out payload) || payload.ValueKind != JsonValueKind.Object)
                return ParseError("ArcDPS", receivedAt, "Malformed CombatEvent payload");
        }
        else if (type.Equals("combat", StringComparison.OrdinalIgnoreCase))
        {
            if (!message.TryGetProperty("combat", out payload) || payload.ValueKind != JsonValueKind.Object)
                return ParseError("ArcDPS", receivedAt, "Malformed combat payload");
        }
        else
        {
            return Array.Empty<NormalizedCombatEvent>();
        }

        try
        {
            payload.TryGetProperty("src", out JsonElement sourceElement);
            payload.TryGetProperty("dst", out JsonElement targetElement);
            if (!payload.TryGetProperty("ev", out JsonElement eventElement) ||
                eventElement.ValueKind != JsonValueKind.Object)
            {
                return ParseError("ArcDPS", receivedAt, "Malformed combat event body");
            }

            ushort sourceInstance = GetUInt16(eventElement, "src_instid");
            ushort targetInstance = GetUInt16(eventElement, "dst_instid");
            var actor = ParseActor(sourceElement, sourceInstance, GetUInt16(eventElement, "src_master_instid"));
            var target = ParseActor(targetElement, targetInstance, GetUInt16(eventElement, "dst_master_instid"));
            long providerTime = GetInt64(eventElement, "time");
            uint skillId = GetUInt32(eventElement, "skillid");
            bool isStateChange = GetByte(eventElement, "is_statechange") != 0;
            bool isActivation = GetByte(eventElement, "is_activation") != 0;
            bool isBuff = GetByte(eventElement, "buff") != 0;
            int value = GetInt32(eventElement, "value");
            int buffDamage = GetInt32(eventElement, "buff_dmg");

            var result = new List<NormalizedCombatEvent>(3);
            if (actor is not null)
                result.Add(new(NormalizedEventKind.Agent, "ArcDPS", receivedAt, providerTime, Actor: actor));
            if (target is not null)
                result.Add(new(NormalizedEventKind.Agent, "ArcDPS", receivedAt, providerTime, Actor: target));

            if (isStateChange || isActivation)
                return result;

            long damage = isBuff ? Math.Max(0, buffDamage) : Math.Max(0, value);
            long healing = isBuff ? Math.Max(0, -buffDamage) : Math.Max(0, -value);
            if (damage > 0)
            {
                result.Add(new(
                    NormalizedEventKind.Damage,
                    "ArcDPS",
                    receivedAt,
                    providerTime,
                    actor,
                    target,
                    skillId,
                    Amount: damage));
            }
            else if (healing > 0)
            {
                result.Add(new(
                    NormalizedEventKind.Healing,
                    "ArcDPS",
                    receivedAt,
                    providerTime,
                    actor,
                    target,
                    skillId,
                    Amount: healing));
            }

            return result;
        }
        catch (InvalidOperationException)
        {
            return ParseError("ArcDPS", receivedAt, "Malformed combat values");
        }
        catch (FormatException)
        {
            return ParseError("ArcDPS", receivedAt, "Malformed combat values");
        }
        catch (OverflowException)
        {
            return ParseError("ArcDPS", receivedAt, "Malformed combat values");
        }
    }

    public IReadOnlyList<NormalizedCombatEvent> NormalizeHealing(
        JsonElement message,
        DateTimeOffset receivedAt)
    {
        if (!TryString(message, "type", out string type) ||
            !type.Equals("HealingEvent", StringComparison.OrdinalIgnoreCase))
            return Array.Empty<NormalizedCombatEvent>();

        try
        {
            long amount = GetInt64(message, "amount");
            ulong targetId = GetUInt64(message, "targetId");
            if (amount <= 0 || targetId == 0)
                return ParseError("HealingStats", receivedAt, "Malformed HealingEvent payload");

            var target = new NormalizedActor(
                targetId,
                GetString(message, "targetName", "Healing recipient"),
                GetUInt32(message, "targetProfession"),
                GetUInt32(message, "targetElite"),
                0,
                false,
                0,
                0);
            return new[]
            {
                new NormalizedCombatEvent(
                    NormalizedEventKind.Healing,
                    "HealingStats",
                    receivedAt,
                    GetInt64(message, "time"),
                    Target: target,
                    SkillName: GetString(message, "skillName", "Healing effect"),
                    Amount: amount)
            };
        }
        catch (InvalidOperationException)
        {
            return ParseError("HealingStats", receivedAt, "Malformed HealingEvent payload");
        }
        catch (FormatException)
        {
            return ParseError("HealingStats", receivedAt, "Malformed HealingEvent payload");
        }
        catch (OverflowException)
        {
            return ParseError("HealingStats", receivedAt, "Malformed HealingEvent payload");
        }
    }

    private static NormalizedActor? ParseActor(
        JsonElement element,
        ushort instanceId,
        ushort masterInstanceId)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;
        ulong id = GetUInt64(element, "id");
        if (id == 0)
            return null;
        return new NormalizedActor(
            id,
            GetString(element, "name", "Unknown"),
            GetUInt32(element, "prof"),
            GetUInt32(element, "elite"),
            GetUInt32(element, "team"),
            GetByte(element, "self") != 0,
            instanceId,
            masterInstanceId);
    }

    private static IReadOnlyList<NormalizedCombatEvent> ParseError(
        string source,
        DateTimeOffset receivedAt,
        string status) =>
        new[] { new NormalizedCombatEvent(NormalizedEventKind.ParseError, source, receivedAt, 0, Status: status) };

    private static bool TryString(JsonElement element, string property, out string value)
    {
        value = string.Empty;
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(property, out JsonElement item) ||
            item.ValueKind != JsonValueKind.String)
            return false;
        value = item.GetString() ?? string.Empty;
        return value.Length > 0;
    }

    private static string GetString(JsonElement element, string property, string fallback) =>
        TryString(element, property, out string value) ? value : fallback;

    private static byte GetByte(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetByte(out byte result) ? result : (byte)0;

    private static int GetInt32(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;

    private static long GetInt64(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetInt64(out long result) ? result : 0;

    private static ushort GetUInt16(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetUInt16(out ushort result) ? result : (ushort)0;

    private static uint GetUInt32(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetUInt32(out uint result) ? result : 0;

    private static ulong GetUInt64(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetUInt64(out ulong result) ? result : 0;
}
