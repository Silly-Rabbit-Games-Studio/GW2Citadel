#pragma once

#include <array>
#include <cstdint>
#include <optional>

#include "arcdps_extension.h"

// Values from the documented EVTC cbtstatechange enumeration.
// Source: https://www.deltaconnected.com/arcdps/evtc/README.txt
// Retrieved: 2026-08-11.
inline constexpr std::uint8_t CBTS_COMBAT = 0;
inline constexpr std::uint8_t CBTS_ENTERCOMBAT = 1;
inline constexpr std::uint8_t CBTS_EXITCOMBAT = 2;
inline constexpr std::uint8_t CBTS_SQCOMBATEND = 10;
inline constexpr std::uint8_t CBTS_BUFFAPPLY = 69;

enum class ConvertedEventKind : std::uint8_t {
    Agent,
    Damage,
    Boon,
    Context,
    // Outgoing healing by the local player, from arcDPS's local combat callback.
    Healing,
    // A boon/buff left an agent: amount = arcDPS is_buffremove kind (1 all, 2 single),
    // duration = time removed.
    BoonRemove,
};

enum class ContextKind : std::uint8_t {
    None,
    EnterCombat,
    ExitCombat,
    SquadCombatEnd,
};

enum class AgentChangeKind : std::uint8_t {
    None,
    Addition,
    Removal,
    TargetChange,
};

struct ActorEvidence {
    std::uint64_t event_agent{0};
    std::uint64_t callback_agent{0};
    std::uint32_t profession{0};
    std::uint32_t elite{0};
    std::uint16_t team{0};
    std::uint16_t subgroup{0};
    std::uint16_t instance{0};
    std::uint16_t master_instance{0};
    bool self{false};
    std::array<char, 64> name{};
    std::array<char, 64> account_name{};
};

struct ConvertedEvent {
    std::uint64_t callback_id{0};
    std::uint64_t callback_revision{0};
    ConvertedEventKind kind{ConvertedEventKind::Context};
    ContextKind context{ContextKind::None};
    AgentChangeKind agent_change{AgentChangeKind::None};
    ActorEvidence source{};
    ActorEvidence target{};
    std::uint64_t context_subgroup{0};
    std::uint32_t skill_id{0};
    std::int64_t amount{0};
    std::int64_t duration_milliseconds{0};
    std::uint32_t barrier_damage{0};
    std::uint8_t state_change{0};
    std::uint64_t provider_time{0};
    std::array<char, 128> skill_name{};
};

std::optional<ConvertedEvent> Convert(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_id = 0,
    std::uint64_t callback_revision = 1) noexcept;

// Converts an event from arcDPS's *local* combat callback (combat_local).
// In that stream a positive value (direct) or buff_dmg (over time) on a strike
// or buff event is healing done; damage is negative. Only healing that the local
// player (source->self) caused is returned; barrier and damage are ignored.
std::optional<ConvertedEvent> ConvertLocalHealing(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_revision = 1) noexcept;

std::optional<ConvertedEvent> ConvertAgent(
    const ag* source,
    const ag* target,
    std::uint64_t callback_id = 0,
    std::uint64_t callback_revision = 1) noexcept;
