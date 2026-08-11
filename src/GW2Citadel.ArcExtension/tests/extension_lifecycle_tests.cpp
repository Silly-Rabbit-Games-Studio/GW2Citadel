#if __has_include("citadel_event.h")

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
        pause_reached_ = false;
        pause_released_ = false;
        pause_armed_ = false;
        release_stop_completed_ = false;
    }

    void ArmPause(ExtensionTestPausePoint point) noexcept {
        std::lock_guard lock(mutex_);
        pause_point_ = point;
        pause_reached_ = false;
        pause_released_ = false;
        pause_armed_ = true;
    }

    void Pause(ExtensionTestPausePoint point) noexcept {
        std::unique_lock lock(mutex_);
        if (!pause_armed_ || point != pause_point_) return;
        pause_reached_ = true;
        condition_.notify_all();
        condition_.wait(lock, [this] { return pause_released_; });
    }

    bool WaitForPause() noexcept {
        std::unique_lock lock(mutex_);
        return condition_.wait_for(lock, std::chrono::seconds(2), [this] { return pause_reached_; });
    }

    void ReleasePause() noexcept {
        std::lock_guard lock(mutex_);
        pause_released_ = true;
        condition_.notify_all();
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
    std::mutex mutex_;
    std::condition_variable condition_;
    ExtensionTestPausePoint pause_point_{ExtensionTestPausePoint::BeforeTryPush};
    bool pause_reached_{false};
    bool pause_released_{false};
    bool pause_armed_{false};
    bool release_stop_completed_{false};
};

CallbackPauseController g_callback_pause;

} // namespace

void CitadelTestPause(ExtensionTestPausePoint point) noexcept {
    g_callback_pause.Pause(point);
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
    if (!g_callback_pause.WaitForPause()) {
        g_callback_pause.ReleasePause();
        callback.join();
        release();
        return false;
    }

    std::thread release_thread([release] { release(); });
    const bool stop_completed_while_callback_was_paused =
        g_callback_pause.WaitForReleaseStopCompleted(std::chrono::milliseconds(250));

    g_callback_pause.ReleasePause();
    callback.join();
    release_thread.join();

    return !stop_completed_while_callback_was_paused &&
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
    return 0;
}

#else

#include <iostream>

int main() {
    std::cerr << "CitadelEventSink is not implemented.\n";
    return 1;
}

#endif
