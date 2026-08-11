#if __has_include("citadel_event.h")

#include <array>
#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <iostream>
#include <mutex>
#include <thread>

#include "arcdps_extension.h"
#include "citadel_event.h"

namespace {

class CallbackPauseController final {
public:
    void Reset() noexcept {
        std::lock_guard lock(mutex_);
        for (Gate& gate : gates_) gate = Gate{};
        shutdown_entered_ = false;
        release_stop_completed_ = false;
    }

    void ArmPause(ExtensionTestPausePoint point) noexcept {
        std::lock_guard lock(mutex_);
        Gate& gate = GateFor(point);
        gate = Gate{true, false, false};
    }

    void Pause(ExtensionTestPausePoint point) noexcept {
        std::unique_lock lock(mutex_);
        Gate& gate = GateFor(point);
        if (!gate.armed) return;
        gate.reached = true;
        condition_.notify_all();
        condition_.wait(lock, [&gate] { return gate.released; });
    }

    bool WaitForPause(ExtensionTestPausePoint point) noexcept {
        std::unique_lock lock(mutex_);
        return condition_.wait_for(lock, std::chrono::seconds(2), [&] { return GateFor(point).reached; });
    }

    void ReleasePause(ExtensionTestPausePoint point) noexcept {
        std::lock_guard lock(mutex_);
        GateFor(point).released = true;
        condition_.notify_all();
    }

    void SignalShutdownEntered() noexcept {
        std::lock_guard lock(mutex_);
        shutdown_entered_ = true;
        condition_.notify_all();
    }

    bool WaitForShutdownEntered() noexcept {
        std::unique_lock lock(mutex_);
        return condition_.wait_for(lock, std::chrono::seconds(2), [this] { return shutdown_entered_; });
    }

    void SignalReleaseStopCompleted() noexcept {
        std::lock_guard lock(mutex_);
        release_stop_completed_ = true;
        condition_.notify_all();
    }

    bool WaitForReleaseStopCompleted(std::chrono::milliseconds timeout) noexcept {
        std::unique_lock lock(mutex_);
        return condition_.wait_for(lock, timeout, [this] { return release_stop_completed_; });
    }

private:
    struct Gate {
        bool armed{false};
        bool reached{false};
        bool released{false};
    };

    Gate& GateFor(ExtensionTestPausePoint point) noexcept {
        return gates_[static_cast<std::size_t>(point)];
    }

    std::mutex mutex_;
    std::condition_variable condition_;
    std::array<Gate, static_cast<std::size_t>(ExtensionTestPausePoint::Count)> gates_{};
    bool shutdown_entered_{false};
    bool release_stop_completed_{false};
};

CallbackPauseController g_callback_pause;

} // namespace

void CitadelTestPause(ExtensionTestPausePoint point) noexcept {
    g_callback_pause.Pause(point);
}

void CitadelTestSignalShutdownEntered() noexcept {
    g_callback_pause.SignalShutdownEntered();
}

void CitadelTestSignalReleaseStopCompleted() noexcept {
    g_callback_pause.SignalReleaseStopCompleted();
}

namespace {

int Fail(const char* message) {
    std::cerr << message << '\n';
    return 1;
}

cbtevent FakeCombatEvent() {
    cbtevent event{};
    event.time = 42;
    event.skillid = 1234;
    return event;
}

bool StopIsIdempotentAndRejectsPostStopEvents() {
    CitadelEventSink sink;
    if (!sink.Start()) return false;
    sink.Stop();
    sink.Stop();
    return !sink.AcceptCombat(FakeCombatEvent()) && sink.PendingCount() == 0;
}

bool LifecycleExportsStartAndReleaseTheSink() {
    const auto initAddress = get_init_addr(nullptr, nullptr, nullptr, nullptr, nullptr, nullptr, 0);
    if (initAddress == nullptr) return false;

    const auto initialize = reinterpret_cast<arcdps_init_fn>(initAddress);
    const arcdps_exports* exports = initialize();
    if (exports == nullptr || exports->combat == nullptr) return false;

    const auto combat = reinterpret_cast<arcdps_combat_fn>(exports->combat);
    cbtevent event = FakeCombatEvent();
    combat(&event, nullptr, nullptr, nullptr, 0, 1);

    const auto releaseAddress = get_release_addr(ARCDPS_EXTENSION_REMOVE_VIA_EXPORT);
    if (releaseAddress == nullptr) return false;
    reinterpret_cast<arcdps_release_fn>(releaseAddress)();

    return get_release_addr(ARCDPS_EXTENSION_REMOVE_VIA_EXPORT) != nullptr;
}

bool ReleaseWaitsForAPausedCallback(ExtensionTestPausePoint point) {
    const auto initialize = reinterpret_cast<arcdps_init_fn>(
        get_init_addr(nullptr, nullptr, nullptr, nullptr, nullptr, nullptr, 0));
    if (initialize == nullptr) return false;

    const arcdps_exports* exports = initialize();
    if (exports == nullptr || exports->combat == nullptr) return false;
    const auto combat = reinterpret_cast<arcdps_combat_fn>(exports->combat);
    const auto release = reinterpret_cast<arcdps_release_fn>(
        get_release_addr(ARCDPS_EXTENSION_REMOVE_VIA_EXPORT));
    if (release == nullptr) return false;

    g_callback_pause.Reset();
    g_callback_pause.ArmPause(point);
    cbtevent event = FakeCombatEvent();
    std::thread callback([&] { combat(&event, nullptr, nullptr, nullptr, 0, 1); });
    if (!g_callback_pause.WaitForPause(point)) {
        g_callback_pause.ReleasePause(point);
        callback.join();
        release();
        return false;
    }

    std::thread release_thread([release] { release(); });
    if (!g_callback_pause.WaitForShutdownEntered()) {
        g_callback_pause.ReleasePause(point);
        callback.join();
        release_thread.join();
        return false;
    }
    const bool stop_completed_while_callback_was_paused =
        g_callback_pause.WaitForReleaseStopCompleted(std::chrono::milliseconds(250));

    g_callback_pause.ReleasePause(point);
    callback.join();
    release_thread.join();

    return !stop_completed_while_callback_was_paused &&
        g_callback_pause.WaitForReleaseStopCompleted(std::chrono::seconds(2));
}

bool ReleaseWaitsForARejectedCallbackToExit() {
    const auto initialize = reinterpret_cast<arcdps_init_fn>(
        get_init_addr(nullptr, nullptr, nullptr, nullptr, nullptr, nullptr, 0));
    if (initialize == nullptr) return false;

    const arcdps_exports* exports = initialize();
    if (exports == nullptr || exports->combat == nullptr) return false;
    const auto combat = reinterpret_cast<arcdps_combat_fn>(exports->combat);
    const auto release = reinterpret_cast<arcdps_release_fn>(
        get_release_addr(ARCDPS_EXTENSION_REMOVE_VIA_EXPORT));
    if (release == nullptr) return false;

    g_callback_pause.Reset();
    g_callback_pause.ArmPause(ExtensionTestPausePoint::ShutdownEntryLockHeld);
    std::thread release_thread([release] { release(); });
    if (!g_callback_pause.WaitForPause(ExtensionTestPausePoint::ShutdownEntryLockHeld)) {
        g_callback_pause.ReleasePause(ExtensionTestPausePoint::ShutdownEntryLockHeld);
        release_thread.join();
        return false;
    }

    g_callback_pause.ArmPause(ExtensionTestPausePoint::AfterCallbackEntry);
    cbtevent event = FakeCombatEvent();
    std::thread callback([&] { combat(&event, nullptr, nullptr, nullptr, 0, 1); });
    if (!g_callback_pause.WaitForPause(ExtensionTestPausePoint::AfterCallbackEntry)) {
        g_callback_pause.ReleasePause(ExtensionTestPausePoint::ShutdownEntryLockHeld);
        callback.join();
        release_thread.join();
        return false;
    }

    g_callback_pause.ReleasePause(ExtensionTestPausePoint::ShutdownEntryLockHeld);
    const bool stop_completed_while_rejected_callback_was_paused =
        g_callback_pause.WaitForReleaseStopCompleted(std::chrono::milliseconds(250));

    g_callback_pause.ReleasePause(ExtensionTestPausePoint::AfterCallbackEntry);
    callback.join();
    release_thread.join();

    return !stop_completed_while_rejected_callback_was_paused &&
        g_callback_pause.WaitForReleaseStopCompleted(std::chrono::seconds(2));
}

} // namespace

int main() {
    if (!StopIsIdempotentAndRejectsPostStopEvents()) {
        return Fail("Stop must be idempotent and reject events after shutdown.");
    }
    if (!LifecycleExportsStartAndReleaseTheSink()) {
        return Fail("Lifecycle exports must initialize and release the event sink.");
    }
    if (!ReleaseWaitsForAPausedCallback(ExtensionTestPausePoint::BeforeTryPush)) {
        return Fail("Release must wait for a callback paused before TryPush.");
    }
    if (!ReleaseWaitsForAPausedCallback(ExtensionTestPausePoint::AfterProducerFlagClear)) {
        return Fail("Release must wait for a callback paused after producer flag clear.");
    }
    if (!ReleaseWaitsForARejectedCallbackToExit()) {
        return Fail("Release must wait for a rejected callback to exit.");
    }
    return 0;
}

#else

#include <iostream>

int main() {
    std::cerr << "CitadelEventSink is not implemented.\n";
    return 1;
}

#endif
