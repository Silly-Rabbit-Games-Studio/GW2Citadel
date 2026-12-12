#pragma once

#include <cstddef>
#include <cstdint>
#include <memory>
#include <string>

#include "citadel_event.h"

#if defined(GW2CITADEL_PIPE_TESTING)
enum class PipeServerTestPausePoint {
    ConnectPending,
    AfterConnectCancellationCompleted,
    Count,
};

void CitadelPipeTestPause(PipeServerTestPausePoint point) noexcept;
#endif

enum class CombatPipeMessageKind : std::uint8_t {
    Hello = 1,
    Agent = 2,
    CombatEvent = 3,
    Reset = 4,
    Closing = 5,
};

class CitadelPipeServer final {
public:
    static constexpr std::size_t NonceBytes = 32;
    static constexpr std::size_t MaximumFrameBytes = 65'536;

    CitadelPipeServer();
    CitadelPipeServer(std::wstring pipe_name, std::wstring nonce_path, std::string extension_version);
    CitadelPipeServer(const CitadelPipeServer&) = delete;
    CitadelPipeServer& operator=(const CitadelPipeServer&) = delete;
    ~CitadelPipeServer();

    bool Start() noexcept;
    void Stop() noexcept;
    bool Enqueue(const CitadelEvent& event) noexcept;
    std::size_t PendingCount() const noexcept;

    const std::wstring& PipeName() const noexcept;
    const std::wstring& NoncePath() const noexcept;
#if defined(GW2CITADEL_PIPE_TESTING)
    bool ConnectedForTest() const noexcept;
#endif

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
