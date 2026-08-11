#if __has_include("citadel_event.h")

#include <cstdint>
#include <iostream>

#include "arcdps_extension.h"
#include "citadel_event.h"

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

} // namespace

int main() {
    if (!StopIsIdempotentAndRejectsPostStopEvents()) {
        return Fail("Stop must be idempotent and reject events after shutdown.");
    }
    if (!LifecycleExportsStartAndReleaseTheSink()) {
        return Fail("Lifecycle exports must initialize and release the event sink.");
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
