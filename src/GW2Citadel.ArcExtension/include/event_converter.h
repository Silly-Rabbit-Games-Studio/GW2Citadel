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
inline constexpr std::uint8_t CBTS_BUFFAPPLY = 69;

enum class ConvertedEventKind : std::uint8_t {
    Agent,
    Damage,
    Healing,
    Boon,
    Context,
};

enum class ContextKind : std::uint8_t {
    None,
    EnterCombat,
    ExitCombat,
};

struct ActorEvidence {
    std::uint64_t agent{0};
    std::uint32_t profession{0};
    std::uint32_t elite{0};
    std::uint16_t team{0};
    std::uint16_t instance{0};
    std::uint16_t master_instance{0};
    bool self{false};
    std::array<char, 64> name{};
};

struct ConvertedEvent {
    ConvertedEventKind kind{ConvertedEventKind::Context};
    ContextKind context{ContextKind::None};
    ActorEvidence source{};
    ActorEvidence target{};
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
    const char* skill_name) noexcept;

std::optional<ConvertedEvent> ConvertAgent(const ag* source, const ag* target) noexcept;
