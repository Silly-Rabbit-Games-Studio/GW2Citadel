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

    bool WaitForPause(
        ExtensionTestPausePoint point,
        std::chrono::milliseconds timeout = std::chrono::seconds(2)) noexcept {
        std::unique_lock lock(mutex_);
        return condition_.wait_for(lock, timeout, [&] { return GateFor(point).reached; });
    }

    void ReleasePause(ExtensionTestPausePoint point) noexcept {
        std::lock_guard lock(mutex_);
        GateFor(point).released = true;
        condition_.notify_all();
    }

    void ReleaseAllPauses() noexcept {
        std::lock_guard lock(mutex_);
        for (Gate& gate : gates_) gate.released = true;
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
    event.value = 1;
    return event;
}

void ReleaseAllPausesThenJoin(std::thread& first, std::thread* second = nullptr) {
    g_callback_pause.ReleaseAllPauses();
    if (first.joinable()) first.join();
    if (second != nullptr && second->joinable()) second->join();
}

bool StopIsIdempotentAndRejectsPostStopEvents() {
    CitadelEventSink sink;
    if (!sink.Start()) return false;
    sink.Stop();
    sink.Stop();
    return !sink.AcceptCombat(FakeCombatEvent()) && sink.PendingCount() == 0;
}

bool OutOfOrderCallbacksAreEmittedInDocumentedNonzeroIdOrder() {
    CitadelEventSink sink;
    if (!sink.Start()) return false;
    cbtevent second = FakeCombatEvent();
    second.value = 2;
    cbtevent third = FakeCombatEvent();
    third.value = 3;
    const bool accepted_third = sink.AcceptCombat(third, nullptr, nullptr, nullptr, 3, 1);
    const bool waited_for_second = sink.PendingCount() == 0;
    const bool accepted_second = sink.AcceptCombat(second, nullptr, nullptr, nullptr, 2, 1);

    CitadelEvent first{};
    CitadelEvent next{};
    const bool ordered = sink.PopPendingForTest(first) &&
        sink.PopPendingForTest(next) &&
        first.callback_id == 2 && first.amount == 2 &&
        next.callback_id == 3 && next.amount == 3;
    sink.Stop();
    return accepted_third && waited_for_second && accepted_second && ordered;
}

bool ConcurrentOrderingContentionDropsWithoutPublishingOutOfOrder() {
    CitadelEventSink sink;
    if (!sink.Start()) return false;
    cbtevent second = FakeCombatEvent();
    second.value = 2;
    cbtevent third = FakeCombatEvent();
    third.value = 3;
    cbtevent fourth = FakeCombatEvent();
    fourth.value = 4;
    g_callback_pause.Reset();
    g_callback_pause.ArmPause(ExtensionTestPausePoint::OrderingLockHeld);
    std::thread earlier([&] {
        sink.AcceptCombat(second, nullptr, nullptr, nullptr, 2, 1);
    });
    if (!g_callback_pause.WaitForPause(ExtensionTestPausePoint::OrderingLockHeld)) {
        ReleaseAllPausesThenJoin(earlier);
        sink.Stop();
        return false;
    }

    const bool rejected_contended = !sink.AcceptCombat(third, nullptr, nullptr, nullptr, 3, 1);
    g_callback_pause.ReleasePause(ExtensionTestPausePoint::OrderingLockHeld);
    earlier.join();
    const bool accepted_after_gap = sink.AcceptCombat(fourth, nullptr, nullptr, nullptr, 4, 1);
    CitadelEvent observed{};
    CitadelEvent unexpected{};
    const bool only_next_safe_id = sink.PopPendingForTest(observed) &&
        observed.callback_id == 4 && observed.amount == 4 &&
        !sink.PopPendingForTest(unexpected);
    const bool drops_counted = sink.DroppedCount() >= 2;
    sink.Stop();
    return rejected_contended && accepted_after_gap && only_next_safe_id && drops_counted;
}

bool ZeroIdsRemainUnorderedAndRevisionValidationFailsClosed() {
    CitadelEventSink sink;
    if (!sink.Start()) return false;
    cbtevent first = FakeCombatEvent();
    first.value = 10;
    cbtevent second = FakeCombatEvent();
    second.value = 20;
    const bool accepted_first = sink.AcceptCombat(first, nullptr, nullptr, nullptr, 0, 1);
    const bool accepted_second = sink.AcceptCombat(second, nullptr, nullptr, nullptr, 0, 1);
    const bool rejected_revision = !sink.AcceptCombat(second, nullptr, nullptr, nullptr, 4, 2);
    CitadelEvent observed_first{};
    CitadelEvent observed_second{};
    const bool arrival_order_only = sink.PopPendingForTest(observed_first) &&
        sink.PopPendingForTest(observed_second) &&
        observed_first.callback_id == 0 && observed_first.amount == 10 &&
        observed_second.callback_id == 0 && observed_second.amount == 20;
    sink.Stop();
    return accepted_first && accepted_second && rejected_revision && arrival_order_only;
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
        ReleaseAllPausesThenJoin(callback);
        release();
        return false;
    }

    std::thread release_thread([release] { release(); });
    if (!g_callback_pause.WaitForShutdownEntered()) {
        ReleaseAllPausesThenJoin(callback, &release_thread);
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
    g_callback_pause.ArmPause(ExtensionTestPausePoint::AfterCallbackCounted);
    cbtevent event = FakeCombatEvent();
    std::thread callback([&] { combat(&event, nullptr, nullptr, nullptr, 0, 1); });
    if (!g_callback_pause.WaitForPause(ExtensionTestPausePoint::AfterCallbackCounted)) {
        ReleaseAllPausesThenJoin(callback);
        release();
        return false;
    }

    std::thread release_thread([release] { release(); });
    if (!g_callback_pause.WaitForShutdownEntered()) {
        ReleaseAllPausesThenJoin(callback, &release_thread);
        return false;
    }
    const bool stop_completed_while_rejected_callback_was_paused =
        g_callback_pause.WaitForReleaseStopCompleted(std::chrono::milliseconds(250));

    g_callback_pause.ReleasePause(ExtensionTestPausePoint::AfterCallbackCounted);
    callback.join();
    release_thread.join();

    return !stop_completed_while_rejected_callback_was_paused &&
        g_callback_pause.WaitForReleaseStopCompleted(std::chrono::seconds(2));
}

bool LateCallbackCannotIncrementAfterReleaseObservesTerminalZero() {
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
    g_callback_pause.ArmPause(ExtensionTestPausePoint::BeforeCallbackEntry);
    cbtevent event = FakeCombatEvent();
    std::thread callback([&] { combat(&event, nullptr, nullptr, nullptr, 0, 1); });
    if (!g_callback_pause.WaitForPause(ExtensionTestPausePoint::BeforeCallbackEntry)) {
        ReleaseAllPausesThenJoin(callback);
        release();
        return false;
    }

    release();
    g_callback_pause.ArmPause(ExtensionTestPausePoint::AfterCallbackEntry);
    g_callback_pause.ReleasePause(ExtensionTestPausePoint::BeforeCallbackEntry);
    if (!g_callback_pause.WaitForPause(ExtensionTestPausePoint::AfterCallbackEntry)) {
        ReleaseAllPausesThenJoin(callback);
        return false;
    }
    const bool terminal_zero_remained_terminal = CitadelTestCallbacksInFlight() == 0;
    g_callback_pause.ReleasePause(ExtensionTestPausePoint::AfterCallbackEntry);
    callback.join();
    return terminal_zero_remained_terminal;
}

bool TimeoutCleanupReleasesEveryArmedGate() {
    g_callback_pause.Reset();
    g_callback_pause.ArmPause(ExtensionTestPausePoint::BeforeCallbackEntry);
    cbtevent event = FakeCombatEvent();
    std::thread callback([&] {
        const auto initialize = reinterpret_cast<arcdps_init_fn>(
            get_init_addr(nullptr, nullptr, nullptr, nullptr, nullptr, nullptr, 0));
        if (initialize == nullptr) return;
        const arcdps_exports* exports = initialize();
        if (exports == nullptr || exports->combat == nullptr) return;
        const auto combat = reinterpret_cast<arcdps_combat_fn>(exports->combat);
        combat(&event, nullptr, nullptr, nullptr, 0, 1);
    });

    if (!g_callback_pause.WaitForPause(ExtensionTestPausePoint::BeforeCallbackEntry)) {
        ReleaseAllPausesThenJoin(callback);
        return false;
    }

    const bool unexpected_callback_entry = g_callback_pause.WaitForPause(
        ExtensionTestPausePoint::AfterCallbackEntry,
        std::chrono::milliseconds(100));
    ReleaseAllPausesThenJoin(callback);
    return !unexpected_callback_entry;
}

} // namespace

int main() {
    if (!StopIsIdempotentAndRejectsPostStopEvents()) {
        return Fail("Stop must be idempotent and reject events after shutdown.");
    }
    if (!OutOfOrderCallbacksAreEmittedInDocumentedNonzeroIdOrder()) {
        return Fail("Out-of-order nonzero callback IDs must be restored to documented order.");
    }
    if (!ConcurrentOrderingContentionDropsWithoutPublishingOutOfOrder()) {
        return Fail("Contended callbacks must drop bounded work without publishing out of order.");
    }
    if (!ZeroIdsRemainUnorderedAndRevisionValidationFailsClosed()) {
        return Fail("Zero IDs must keep callback arrival behavior and unsupported revisions must be rejected.");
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
    if (!LateCallbackCannotIncrementAfterReleaseObservesTerminalZero()) {
        return Fail("Callbacks must not increment after release observes terminal zero.");
    }
    if (!TimeoutCleanupReleasesEveryArmedGate()) {
        return Fail("Timeout cleanup must release every armed callback gate.");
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
