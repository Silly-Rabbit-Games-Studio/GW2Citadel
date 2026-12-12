#include "event_converter.h"

#include <algorithm>
#include <string_view>

namespace {

template <std::size_t Size>
void CopyText(std::array<char, Size>& destination, const char* source) noexcept {
    if (source == nullptr || Size == 0) return;
    const std::string_view value(source);
    const std::size_t length = std::min(value.size(), Size - 1);
    std::copy_n(value.begin(), length, destination.begin());
    destination[length] = '\0';
}

ActorEvidence MakeActor(
    std::uint64_t event_agent,
    std::uint16_t instance,
    std::uint16_t master_instance,
    const ag* metadata) noexcept {
    ActorEvidence result{};
    result.event_agent = event_agent;
    result.instance = instance;
    result.master_instance = master_instance;
    if (metadata == nullptr) return result;
    result.callback_agent = static_cast<std::uint64_t>(metadata->id);
    result.profession = metadata->prof;
    result.elite = metadata->elite;
    result.team = metadata->team;
    result.self = metadata->self != 0;
    CopyText(result.name, metadata->name);
    return result;
}

ConvertedEvent MakeBase(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
    ConvertedEvent result{};
    result.callback_id = callback_id;
    result.callback_revision = callback_revision;
    result.source = MakeActor(
        event.src_agent,
        event.src_instid,
        event.src_master_instid,
        source);
    result.target = MakeActor(
        event.dst_agent,
        event.dst_instid,
        event.dst_master_instid,
        target);
    result.skill_id = event.skillid;
    result.state_change = event.is_statechange;
    result.provider_time = event.time;
    CopyText(result.skill_name, skill_name);
    return result;
}

std::optional<ConvertedEvent> ConvertBoon(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
    if (event.value <= 0 || event.dst_agent == 0) return std::nullopt;
    ConvertedEvent result = MakeBase(event, source, target, skill_name, callback_id, callback_revision);
    result.kind = ConvertedEventKind::Boon;
    // Only count time the boon actually added; overstack beyond the cap is wasted.
    const std::int64_t applied = static_cast<std::int64_t>(event.value) -
        static_cast<std::int64_t>(event.overstack_value);
    if (applied <= 0) return std::nullopt;
    result.duration_milliseconds = applied;
    return result;
}

std::optional<ConvertedEvent> ConvertCombat(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
    if (event.is_activation != 0) return std::nullopt;
    if (event.is_buffremove != 0) {
        // Manual (3) removals are arcDPS bookkeeping; only all-stacks and single-stack count.
        if (event.buff == 0 || event.is_buffremove > 2 || event.dst_agent == 0) return std::nullopt;
        ConvertedEvent removed = MakeBase(event, source, target, skill_name, callback_id, callback_revision);
        removed.kind = ConvertedEventKind::BoonRemove;
        removed.amount = event.is_buffremove;
        removed.duration_milliseconds = event.value > 0 ? event.value : 0;
        return removed;
    }
    // Live arcDPS reports a buff/boon application as a combat event with buff set,
    // buff_dmg 0 and the applied duration in value (not as a separate state change).
    if (event.buff != 0 && event.buff_dmg == 0 && event.value > 0)
        return ConvertBoon(event, source, target, skill_name, callback_id, callback_revision);

    const std::int64_t raw_amount = event.buff != 0 ? event.buff_dmg : event.value;
    if (raw_amount <= 0) return std::nullopt;

    ConvertedEvent result = MakeBase(event, source, target, skill_name, callback_id, callback_revision);
    result.barrier_damage = event.overstack_value;
    result.kind = ConvertedEventKind::Damage;
    result.amount = raw_amount;
    return result;
}

ConvertedEvent MakeContext(
    ContextKind context,
    const cbtevent& event,
    const ag* source,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
    ConvertedEvent result{};
    result.callback_id = callback_id;
    result.callback_revision = callback_revision;
    result.kind = ConvertedEventKind::Context;
    result.context = context;
    result.state_change = event.is_statechange;
    result.provider_time = event.time;
    result.context_subgroup = event.dst_agent;
    result.source = MakeActor(
        event.src_agent,
        event.src_instid,
        event.src_master_instid,
        source);
    result.source.profession = static_cast<std::uint32_t>(event.value);
    result.source.elite = static_cast<std::uint32_t>(event.buff_dmg);
    return result;
}

} // namespace

std::optional<ConvertedEvent> Convert(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
    if (callback_revision != 1) return std::nullopt;
    switch (event.is_statechange) {
    case CBTS_COMBAT:
        return ConvertCombat(event, source, target, skill_name, callback_id, callback_revision);
    case CBTS_ENTERCOMBAT:
        return MakeContext(ContextKind::EnterCombat, event, source, callback_id, callback_revision);
    case CBTS_EXITCOMBAT:
        return MakeContext(ContextKind::ExitCombat, event, source, callback_id, callback_revision);
    case CBTS_SQCOMBATEND:
        return MakeContext(ContextKind::SquadCombatEnd, event, source, callback_id, callback_revision);
    case CBTS_BUFFAPPLY:
        return ConvertBoon(event, source, target, skill_name, callback_id, callback_revision);
    default:
        return std::nullopt;
    }
}

std::optional<ConvertedEvent> ConvertLocalHealing(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_revision) noexcept {
    if (callback_revision != 1) return std::nullopt;
    if (event.is_statechange != CBTS_COMBAT || event.is_activation != 0 || event.is_buffremove != 0) return std::nullopt;
    if (event.is_shields != 0) return std::nullopt;
    // Only heals that involve the local player: ones they give, and ones they receive.
    // arcDPS does not report heals between two other players.
    if (source == nullptr) return std::nullopt;
    const bool by_me = source->self != 0;
    const bool on_me = target != nullptr && target->self != 0;
    if (!by_me && !on_me) return std::nullopt;

    std::int64_t healed = 0;
    if (event.buff == 0) {
        // Strike results 0-2 are normal, critical and glancing hits.
        if (event.result > 2 || event.value <= 0) return std::nullopt;
        healed = event.value;
    } else {
        if (event.buff_dmg <= 0) return std::nullopt;
        healed = event.buff_dmg;
    }

    ConvertedEvent result = MakeBase(event, source, target, skill_name, 0, callback_revision);
    result.kind = ConvertedEventKind::Healing;
    result.amount = healed;
    return result;
}

std::optional<ConvertedEvent> ConvertAgent(
    const ag* source,
    const ag* target,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
    if (callback_revision != 1) return std::nullopt;
    if (source == nullptr || source->id == 0) return std::nullopt;

    ConvertedEvent result{};
    result.callback_id = callback_id;
    result.callback_revision = callback_revision;
    result.kind = ConvertedEventKind::Agent;
    result.agent_change = source->elite == 1
        ? AgentChangeKind::TargetChange
        : source->prof != 0
            ? AgentChangeKind::Addition
            : AgentChangeKind::Removal;
    result.source.callback_agent = static_cast<std::uint64_t>(source->id);
    result.source.team = source->team;
    CopyText(result.source.name, source->name);
    if (result.agent_change == AgentChangeKind::Addition && target != nullptr) {
        result.source.instance = static_cast<std::uint16_t>(target->id);
        result.source.profession = target->prof;
        result.source.elite = target->elite;
        result.source.subgroup = target->team;
        result.source.self = target->self != 0;
        CopyText(result.source.account_name, target->name);
    }
    return result;
}
