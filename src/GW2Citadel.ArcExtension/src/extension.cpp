#include "arcdps_extension.h"
#include "citadel_event.h"

namespace {

constexpr std::uint32_t kCitadelSignature = 0xC17ADE12u;

CitadelEventSink g_sink;
std::uint32_t g_imgui_version = 0;

void CombatCallback(
    cbtevent* event,
    ag* source,
    ag* target,
    const char* skill_name,
    std::uint64_t,
    std::uint64_t) noexcept {
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestPause(ExtensionTestPausePoint::BeforeCallbackEntry);
#endif
    auto callback = g_sink.EnterCallback();
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestPause(ExtensionTestPausePoint::AfterCallbackEntry);
#endif
    if (!callback) return;

    if (event != nullptr) {
        (void)g_sink.AcceptCombat(*event, source, target, skill_name);
        return;
    }

    (void)g_sink.AcceptAgent(source, target);
}

arcdps_exports* InitializeExtension() noexcept {
    g_sink.Start();

    static arcdps_exports exports{
        sizeof(arcdps_exports),
        kCitadelSignature,
        0,
        "GW2Citadel",
        "0.1.0",
        nullptr,
        reinterpret_cast<void*>(&CombatCallback),
        nullptr,
        nullptr,
        nullptr,
        nullptr,
        nullptr,
    };
    exports.imguivers = g_imgui_version;
    return &exports;
}

void ReleaseExtension() noexcept {
    g_sink.Stop();
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestSignalReleaseStopCompleted();
#endif
}

} // namespace

bool CitadelEventSink::Start() noexcept {
    bool expected = false;
    if (!running_.compare_exchange_strong(expected, true, std::memory_order_acq_rel)) {
        return true;
    }

    pending_.store(0, std::memory_order_release);
    dropped_.store(0, std::memory_order_release);
    return true;
}

void CitadelEventSink::Stop() noexcept {
    running_.store(false, std::memory_order_release);
    while (callback_entry_lock_.test_and_set(std::memory_order_acquire)) {
    }
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestSignalShutdownEntered();
    CitadelTestPause(ExtensionTestPausePoint::ShutdownEntryLockHeld);
#endif
    while (producer_lock_.test_and_set(std::memory_order_acquire)) {
    }
    pending_.store(0, std::memory_order_release);
    producer_lock_.clear(std::memory_order_release);

    callback_entry_lock_.clear(std::memory_order_release);
    std::uint32_t callbacks = callbacks_in_flight_.load(std::memory_order_acquire);
    while (callbacks != 0) {
        callbacks_in_flight_.wait(callbacks, std::memory_order_acquire);
        callbacks = callbacks_in_flight_.load(std::memory_order_acquire);
    }
}

CitadelEventSink::CallbackFlightGuard::CallbackFlightGuard(CitadelEventSink* sink, bool admitted) noexcept
    : sink_(sink), admitted_(admitted) {}

CitadelEventSink::CallbackFlightGuard::CallbackFlightGuard(CallbackFlightGuard&& other) noexcept
    : sink_(other.sink_), admitted_(other.admitted_) {
    other.sink_ = nullptr;
    other.admitted_ = false;
}

CitadelEventSink::CallbackFlightGuard::~CallbackFlightGuard() {
    if (sink_ != nullptr) sink_->ExitCallback();
}

CitadelEventSink::CallbackFlightGuard::operator bool() const noexcept {
    return admitted_;
}

CitadelEventSink::CallbackFlightGuard CitadelEventSink::EnterCallback() noexcept {
    callbacks_in_flight_.fetch_add(1, std::memory_order_acq_rel);

    if (callback_entry_lock_.test_and_set(std::memory_order_acquire)) {
        dropped_.fetch_add(1, std::memory_order_relaxed);
        return CallbackFlightGuard(this, false);
    }

    if (!running_.load(std::memory_order_acquire)) {
        callback_entry_lock_.clear(std::memory_order_release);
        return CallbackFlightGuard(this, false);
    }

    callback_entry_lock_.clear(std::memory_order_release);
    return CallbackFlightGuard(this, true);
}

bool CitadelEventSink::AcceptCombat(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name) noexcept {
    if (!running_.load(std::memory_order_acquire)) {
        return false;
    }

#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestPause(ExtensionTestPausePoint::BeforeTryPush);
#endif
    const auto converted = Convert(event, source, target, skill_name);
    return converted.has_value() && TryPush(*converted);
}

bool CitadelEventSink::AcceptAgent(const ag* source, const ag* target) noexcept {
    if (!running_.load(std::memory_order_acquire)) {
        return false;
    }

    const auto converted = ConvertAgent(source, target);
    return converted.has_value() && TryPush(*converted);
}

std::size_t CitadelEventSink::PendingCount() const noexcept {
    return pending_.load(std::memory_order_acquire);
}

std::uint64_t CitadelEventSink::DroppedCount() const noexcept {
    return dropped_.load(std::memory_order_acquire);
}

bool CitadelEventSink::TryPush(const CitadelEvent& event) noexcept {
    if (producer_lock_.test_and_set(std::memory_order_acquire)) {
        dropped_.fetch_add(1, std::memory_order_relaxed);
        return false;
    }

    if (!running_.load(std::memory_order_acquire)) {
        producer_lock_.clear(std::memory_order_release);
        return false;
    }

    const std::size_t index = pending_.load(std::memory_order_relaxed);
    if (index >= kCapacity) {
        dropped_.fetch_add(1, std::memory_order_relaxed);
        producer_lock_.clear(std::memory_order_release);
        return false;
    }

    queue_[index] = event;
    pending_.store(index + 1, std::memory_order_release);
    producer_lock_.clear(std::memory_order_release);
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestPause(ExtensionTestPausePoint::AfterProducerFlagClear);
#endif
    return true;
}

void CitadelEventSink::ExitCallback() noexcept {
    if (callbacks_in_flight_.fetch_sub(1, std::memory_order_acq_rel) == 1) {
        callbacks_in_flight_.notify_all();
    }
}

extern "C" void* get_init_addr(
    char*,
    void*,
    void*,
    void*,
    void*,
    void*,
    const std::uint32_t imgui_version) {
    g_imgui_version = imgui_version;
    return reinterpret_cast<void*>(&InitializeExtension);
}

extern "C" void* get_release_addr(std::uint32_t) {
    return reinterpret_cast<void*>(&ReleaseExtension);
}
