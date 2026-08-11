#pragma once

#include <array>
#include <atomic>
#include <cstddef>
#include <cstdint>

#include "arcdps_extension.h"
#include "event_converter.h"

#if defined(GW2CITADEL_EXTENSION_TESTING)
enum class ExtensionTestPausePoint {
    BeforeCallbackEntry,
    BeforeTryPush,
    AfterProducerFlagClear,
    AfterCallbackEntry,
    AfterCallbackCounted,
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
        const char* skill_name = nullptr) noexcept;
    bool AcceptAgent(const ag* source, const ag* target = nullptr) noexcept;
    std::size_t PendingCount() const noexcept;
    std::uint64_t DroppedCount() const noexcept;
#if defined(GW2CITADEL_EXTENSION_TESTING)
    std::uint32_t CallbacksInFlightForTest() const noexcept;
#endif

private:
    static constexpr std::size_t kCapacity = 256;
    static constexpr std::uint64_t kCallbacksClosed = std::uint64_t{1} << 63;
    static constexpr std::uint64_t kCallbackCountMask = ~kCallbacksClosed;

    bool TryPush(const CitadelEvent& event) noexcept;
    void ExitCallback() noexcept;

    std::array<CitadelEvent, kCapacity> queue_{};
    std::atomic<bool> running_{false};
    std::atomic_flag producer_lock_ = ATOMIC_FLAG_INIT;
    std::atomic<std::uint64_t> callback_state_{kCallbacksClosed};
    std::atomic<std::size_t> pending_{0};
    std::atomic<std::uint64_t> dropped_{0};
    CitadelPipeServer* pipe_server_{nullptr};
};
