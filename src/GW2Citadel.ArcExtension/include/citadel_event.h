#pragma once

#include <array>
#include <atomic>
#include <cstddef>
#include <cstdint>

#include "arcdps_extension.h"

struct CitadelEvent {
    std::uint64_t time;
    std::uint64_t source;
    std::uint64_t target;
    std::uint32_t skill_id;
    std::int32_t value;
    std::uint8_t state_change;
};

class CitadelEventSink final {
public:
    bool Start() noexcept;
    void Stop() noexcept;
    bool AcceptCombat(const cbtevent& event) noexcept;
    bool AcceptAgent(const ag* agent, const char* skill_name) noexcept;
    std::size_t PendingCount() const noexcept;
    std::uint64_t DroppedCount() const noexcept;

private:
    static constexpr std::size_t kCapacity = 256;

    bool TryPush(const CitadelEvent& event) noexcept;

    std::array<CitadelEvent, kCapacity> queue_{};
    std::atomic<bool> running_{false};
    std::atomic_flag producer_lock_ = ATOMIC_FLAG_INIT;
    std::atomic<std::size_t> pending_{0};
    std::atomic<std::uint64_t> dropped_{0};
};
