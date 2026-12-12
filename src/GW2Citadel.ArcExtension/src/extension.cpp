#include "arcdps_extension.h"
#include "citadel_event.h"
#include "pipe_server.h"

namespace {

constexpr std::uint32_t kCitadelSignature = 0xC17ADE12u;

CitadelPipeServer g_pipe_server;
CitadelEventSink g_sink(&g_pipe_server);
std::uint32_t g_imgui_version = 0;

void CombatCallback(
    cbtevent* event,
    ag* source,
    ag* target,
    const char* skill_name,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestPause(ExtensionTestPausePoint::BeforeCallbackEntry);
#endif
    auto callback = g_sink.EnterCallback();
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestPause(ExtensionTestPausePoint::AfterCallbackEntry);
#endif
    if (!callback) return;

    if (event != nullptr) {
        (void)g_sink.AcceptCombat(
            *event, source, target, skill_name, callback_id, callback_revision);
        return;
    }

    (void)g_sink.AcceptAgent(source, target, callback_id, callback_revision);
}

void LocalCombatCallback(
    cbtevent* event,
    ag* source,
    ag* target,
    const char* skill_name,
    std::uint64_t /*callback_id*/,
    std::uint64_t callback_revision) noexcept {
    auto callback = g_sink.EnterCallback();
    if (!callback || event == nullptr) return;
    (void)g_sink.AcceptLocalHealing(*event, source, target, skill_name, callback_revision);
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
        reinterpret_cast<void*>(&LocalCombatCallback),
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

CitadelEventSink::CitadelEventSink(CitadelPipeServer* pipe_server) noexcept
    : pipe_server_(pipe_server) {}

bool CitadelEventSink::Start() noexcept {
    bool expected = false;
    if (!running_.compare_exchange_strong(expected, true, std::memory_order_acq_rel)) {
        return true;
    }

    pending_.store(0, std::memory_order_release);
    dropped_.store(0, std::memory_order_release);
    ResetOrdering();
    if (pipe_server_ != nullptr && !pipe_server_->Start()) {
        running_.store(false, std::memory_order_release);
        return false;
    }
    callback_state_.store(0, std::memory_order_release);
    return true;
}

void CitadelEventSink::Stop() noexcept {
    if (!running_.exchange(false, std::memory_order_acq_rel)) return;
    std::uint64_t callbacks = callback_state_.fetch_or(kCallbacksClosed, std::memory_order_acq_rel) |
        kCallbacksClosed;
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestSignalShutdownEntered();
    CitadelTestPause(ExtensionTestPausePoint::ShutdownEntryLockHeld);
#endif
    while ((callbacks & kCallbackCountMask) != 0) {
        callback_state_.wait(callbacks, std::memory_order_acquire);
        callbacks = callback_state_.load(std::memory_order_acquire);
    }

    while (producer_lock_.test_and_set(std::memory_order_acquire)) {
    }
    pending_.store(0, std::memory_order_release);
    producer_lock_.clear(std::memory_order_release);
    ResetOrdering();
    if (pipe_server_ != nullptr) pipe_server_->Stop();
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
    std::uint64_t state = callback_state_.load(std::memory_order_acquire);
    while ((state & kCallbacksClosed) == 0) {
        if (callback_state_.compare_exchange_weak(
                state, state + 1, std::memory_order_acq_rel, std::memory_order_acquire)) {
#if defined(GW2CITADEL_EXTENSION_TESTING)
            CitadelTestPause(ExtensionTestPausePoint::AfterCallbackCounted);
#endif
            return CallbackFlightGuard(this, running_.load(std::memory_order_acquire));
        }
    }
    return CallbackFlightGuard(nullptr, false);
}

bool CitadelEventSink::AcceptCombat(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
    if (!running_.load(std::memory_order_acquire)) {
        return false;
    }

#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestPause(ExtensionTestPausePoint::BeforeTryPush);
#endif
    auto converted = Convert(
        event, source, target, skill_name, callback_id, callback_revision);
    return AcceptOrdered(std::move(converted), callback_id);
}

bool CitadelEventSink::AcceptLocalHealing(
    const cbtevent& event,
    const ag* source,
    const ag* target,
    const char* skill_name,
    std::uint64_t callback_revision) noexcept {
    if (!running_.load(std::memory_order_acquire)) {
        return false;
    }
    // Local-callback ids are not part of the area callback's ordered sequence,
    // so healing is queued directly (callback id 0) without reordering.
    auto converted = ConvertLocalHealing(event, source, target, skill_name, callback_revision);
    return AcceptOrdered(std::move(converted), 0);
}

bool CitadelEventSink::AcceptAgent(
    const ag* source,
    const ag* target,
    std::uint64_t callback_id,
    std::uint64_t callback_revision) noexcept {
    if (!running_.load(std::memory_order_acquire)) {
        return false;
    }

    auto converted = ConvertAgent(source, target, callback_id, callback_revision);
    return AcceptOrdered(std::move(converted), callback_id);
}

std::size_t CitadelEventSink::PendingCount() const noexcept {
    if (pipe_server_ != nullptr) return pipe_server_->PendingCount();
    return pending_.load(std::memory_order_acquire);
}

std::uint64_t CitadelEventSink::DroppedCount() const noexcept {
    return dropped_.load(std::memory_order_acquire);
}

#if defined(GW2CITADEL_EXTENSION_TESTING)
std::uint32_t CitadelEventSink::CallbacksInFlightForTest() const noexcept {
    return static_cast<std::uint32_t>(
        callback_state_.load(std::memory_order_acquire) & kCallbackCountMask);
}

bool CitadelEventSink::PopPendingForTest(CitadelEvent& event) noexcept {
    if (producer_lock_.test_and_set(std::memory_order_acquire)) return false;
    const std::size_t count = pending_.load(std::memory_order_acquire);
    if (count == 0) {
        producer_lock_.clear(std::memory_order_release);
        return false;
    }
    event = queue_[0];
    for (std::size_t index = 1; index < count; ++index) {
        queue_[index - 1] = queue_[index];
    }
    pending_.store(count - 1, std::memory_order_release);
    producer_lock_.clear(std::memory_order_release);
    return true;
}

std::uint32_t CitadelTestCallbacksInFlight() noexcept {
    return g_sink.CallbacksInFlightForTest();
}
#endif

bool CitadelEventSink::AcceptOrdered(
    std::optional<CitadelEvent> event,
    std::uint64_t callback_id) noexcept {
    if (callback_id == 0) {
        return event.has_value() && TryPush(*event);
    }

    const bool contains_event = event.has_value();
    std::unique_lock lock(ordering_mutex_, std::try_to_lock);
    if (!lock.owns_lock()) {
        RaiseDropThrough(callback_id);
        return false;
    }
#if defined(GW2CITADEL_EXTENSION_TESTING)
    CitadelTestPause(ExtensionTestPausePoint::OrderingLockHeld);
#endif

    ApplyDroppedAndFlushLocked();
    if (callback_id < next_callback_id_) {
        dropped_.fetch_add(1, std::memory_order_relaxed);
        return false;
    }
    for (const OrderedCallback& pending : ordered_callbacks_) {
        if (pending.occupied && pending.id == callback_id) {
            dropped_.fetch_add(1, std::memory_order_relaxed);
            return false;
        }
    }
    if (ordered_count_ == ordered_callbacks_.size()) {
        RaiseDropThrough(callback_id);
        ApplyDroppedAndFlushLocked();
        return false;
    }
    for (OrderedCallback& pending : ordered_callbacks_) {
        if (pending.occupied) continue;
        pending.id = callback_id;
        pending.event = std::move(event);
        pending.occupied = true;
        ++ordered_count_;
        break;
    }
    ApplyDroppedAndFlushLocked();
    return contains_event;
}

void CitadelEventSink::ApplyDroppedAndFlushLocked() noexcept {
    for (;;) {
        const std::uint64_t drop_through = drop_through_.exchange(0, std::memory_order_acq_rel);
        if (drop_through >= next_callback_id_) {
            for (OrderedCallback& pending : ordered_callbacks_) {
                if (!pending.occupied || pending.id > drop_through) continue;
                pending = OrderedCallback{};
                --ordered_count_;
            }
            next_callback_id_ = drop_through + 1;
        }

        for (;;) {
            OrderedCallback* next = nullptr;
            for (OrderedCallback& pending : ordered_callbacks_) {
                if (pending.occupied && pending.id == next_callback_id_) {
                    next = &pending;
                    break;
                }
            }
            if (next == nullptr) break;
            std::optional<CitadelEvent> ready = std::move(next->event);
            *next = OrderedCallback{};
            --ordered_count_;
            ++next_callback_id_;
            if (ready.has_value()) (void)TryPush(*ready);
        }

        if (drop_through_.load(std::memory_order_acquire) == 0) break;
    }
}

void CitadelEventSink::RaiseDropThrough(std::uint64_t callback_id) noexcept {
    std::uint64_t observed = drop_through_.load(std::memory_order_relaxed);
    while (observed < callback_id &&
        !drop_through_.compare_exchange_weak(
            observed, callback_id, std::memory_order_release, std::memory_order_relaxed)) {
    }
    dropped_.fetch_add(1, std::memory_order_relaxed);
}

void CitadelEventSink::ResetOrdering() noexcept {
    std::lock_guard lock(ordering_mutex_);
    for (OrderedCallback& pending : ordered_callbacks_) pending = OrderedCallback{};
    ordered_count_ = 0;
    next_callback_id_ = 2;
    drop_through_.store(0, std::memory_order_release);
}

bool CitadelEventSink::TryPush(const CitadelEvent& event) noexcept {
    if (pipe_server_ != nullptr) {
        const bool enqueued = pipe_server_->Enqueue(event);
#if defined(GW2CITADEL_EXTENSION_TESTING)
        CitadelTestPause(ExtensionTestPausePoint::AfterProducerFlagClear);
#endif
        if (enqueued) return true;
        dropped_.fetch_add(1, std::memory_order_relaxed);
        return false;
    }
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
    const std::uint64_t previous = callback_state_.fetch_sub(1, std::memory_order_acq_rel);
    if ((previous & kCallbackCountMask) == 1) {
        callback_state_.notify_all();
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
