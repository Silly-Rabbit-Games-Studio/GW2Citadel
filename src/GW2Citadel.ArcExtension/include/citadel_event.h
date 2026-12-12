#pragma once

#include <array>
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <mutex>
#include <optional>

#include "arcdps_extension.h"
#include "event_converter.h"

#if defined(GW2CITADEL_EXTENSION_TESTING)
enum class ExtensionTestPausePoint {
    BeforeCallbackEntry,
    BeforeTryPush,
    AfterProducerFlagClear,
    AfterCallbackEntry,
    AfterCallbackCounted,
    OrderingLockHeld,
    ShutdownEntryLockHeld,
    Count,
};

void CitadelTestPause(ExtensionTestPausePoint point) noexcept;
void CitadelTestSignalShutdownEntered() noexcept;
void CitadelTestSignalReleaseStopCompleted() noexcept;
std::uint32_t CitadelTestCallbacksInFlight() noexcept;
#endif

using CitadelEvent = ConvertedEvent;

class CitadelPipeServer;

class CitadelEventSink final {
public:
    explicit CitadelEventSink(CitadelPipeServer* pipe_server = nullptr) noexcept;
    class CallbackFlightGuard final {
    public:
        CallbackFlightGuard(const CallbackFlightGuard&) = delete;
        CallbackFlightGuard& operator=(const CallbackFlightGuard&) = delete;
        CallbackFlightGuard(CallbackFlightGuard&& other) noexcept;
        CallbackFlightGuard& operator=(CallbackFlightGuard&& other) = delete;
        ~CallbackFlightGuard();

        explicit operator bool() const noexcept;

    private:
        friend class CitadelEventSink;
        CallbackFlightGuard(CitadelEventSink* sink, bool admitted) noexcept;

        CitadelEventSink* sink_{nullptr};
        bool admitted_{false};
    };

    bool Start() noexcept;
    void Stop() noexcept;
    CallbackFlightGuard EnterCallback() noexcept;
    bool AcceptCombat(
        const cbtevent& event,
        const ag* source = nullptr,
        const ag* target = nullptr,
        const char* skill_name = nullptr,
        std::uint64_t callback_id = 0,
        std::uint64_t callback_revision = 1) noexcept;
    bool AcceptLocalHealing(
        const cbtevent& event,
        const ag* source = nullptr,
        const ag* target = nullptr,
        const char* skill_name = nullptr,
        std::uint64_t callback_revision = 1) noexcept;
    bool AcceptAgent(
        const ag* source,
        const ag* target = nullptr,
        std::uint64_t callback_id = 0,
        std::uint64_t callback_revision = 1) noexcept;
    std::size_t PendingCount() const noexcept;
    std::uint64_t DroppedCount() const noexcept;
#if defined(GW2CITADEL_EXTENSION_TESTING)
    std::uint32_t CallbacksInFlightForTest() const noexcept;
    bool PopPendingForTest(CitadelEvent& event) noexcept;
#endif

private:
    static constexpr std::size_t kCapacity = 256;
    static constexpr std::uint64_t kCallbacksClosed = std::uint64_t{1} << 63;
    static constexpr std::uint64_t kCallbackCountMask = ~kCallbacksClosed;

    struct OrderedCallback {
        std::uint64_t id{0};
        std::optional<CitadelEvent> event{};
        bool occupied{false};
    };

    bool TryPush(const CitadelEvent& event) noexcept;
    bool AcceptOrdered(std::optional<CitadelEvent> event, std::uint64_t callback_id) noexcept;
    void ApplyDroppedAndFlushLocked() noexcept;
    void RaiseDropThrough(std::uint64_t callback_id) noexcept;
    void ResetOrdering() noexcept;
    void ExitCallback() noexcept;

    std::array<CitadelEvent, kCapacity> queue_{};
    std::atomic<bool> running_{false};
    std::atomic_flag producer_lock_ = ATOMIC_FLAG_INIT;
    std::atomic<std::uint64_t> callback_state_{kCallbacksClosed};
    std::atomic<std::size_t> pending_{0};
    std::atomic<std::uint64_t> dropped_{0};
    std::array<OrderedCallback, kCapacity> ordered_callbacks_{};
    std::mutex ordering_mutex_;
    std::atomic<std::uint64_t> drop_through_{0};
    std::uint64_t next_callback_id_{2};
    std::size_t ordered_count_{0};
    CitadelPipeServer* pipe_server_{nullptr};
};
