#if __has_include("pipe_server.h")

#include <Windows.h>
#include <Aclapi.h>
#include <sddl.h>

#include <array>
#include <atomic>
#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <filesystem>
#include <iostream>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include "pipe_server.h"

namespace {

using namespace std::chrono_literals;

class PipePauseController final {
public:
    void Reset() noexcept {
        std::lock_guard lock(mutex_);
        for (Gate& gate : gates_) gate = Gate{};
    }

    void Arm(PipeServerTestPausePoint point) noexcept {
        std::lock_guard lock(mutex_);
        Gate& gate = GateFor(point);
        gate = Gate{true, false, false};
    }

    void Pause(PipeServerTestPausePoint point) noexcept {
        std::unique_lock lock(mutex_);
        Gate& gate = GateFor(point);
        if (!gate.armed) return;
        gate.reached = true;
        changed_.notify_all();
        changed_.wait(lock, [&gate] { return gate.released; });
    }

    bool Wait(PipeServerTestPausePoint point) noexcept {
        std::unique_lock lock(mutex_);
        return changed_.wait_for(lock, 2s, [&] { return GateFor(point).reached; });
    }

    void Release(PipeServerTestPausePoint point) noexcept {
        std::lock_guard lock(mutex_);
        GateFor(point).released = true;
        changed_.notify_all();
    }

    void ReleaseAll() noexcept {
        std::lock_guard lock(mutex_);
        for (Gate& gate : gates_) gate.released = true;
        changed_.notify_all();
    }

private:
    struct Gate { bool armed{false}; bool reached{false}; bool released{false}; };
    Gate& GateFor(PipeServerTestPausePoint point) noexcept {
        return gates_[static_cast<std::size_t>(point)];
    }
    std::mutex mutex_;
    std::condition_variable changed_;
    std::array<Gate, static_cast<std::size_t>(PipeServerTestPausePoint::Count)> gates_{};
};

PipePauseController g_pipe_pause;

int Fail(const char* message) {
    std::cerr << message << '\n';
    return 1;
}

std::wstring UniqueStem() {
    return L"GW2Citadel.Combat.v2.test." + std::to_wstring(GetCurrentProcessId()) + L"." +
        std::to_wstring(GetTickCount64());
}

HANDLE Connect(const std::wstring& pipe_name) {
    const std::wstring full_name = L"\\\\.\\pipe\\" + pipe_name;
    const auto deadline = std::chrono::steady_clock::now() + 2s;
    do {
        HANDLE pipe = CreateFileW(
            full_name.c_str(), GENERIC_READ | GENERIC_WRITE | READ_CONTROL, 0, nullptr, OPEN_EXISTING, 0, nullptr);
        if (pipe != INVALID_HANDLE_VALUE) {
            DWORD mode = PIPE_READMODE_MESSAGE;
            if (SetNamedPipeHandleState(pipe, &mode, nullptr, nullptr)) return pipe;
            CloseHandle(pipe);
            return INVALID_HANDLE_VALUE;
        }
        std::this_thread::sleep_for(10ms);
    } while (std::chrono::steady_clock::now() < deadline);
    return INVALID_HANDLE_VALUE;
}

bool WriteMessage(HANDLE pipe, const std::vector<std::uint8_t>& bytes) {
    DWORD written = 0;
    return WriteFile(pipe, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr) &&
        written == bytes.size();
}

std::vector<std::uint8_t> ReadMessage(HANDLE pipe) {
    std::vector<std::uint8_t> result;
    std::array<std::uint8_t, 4096> chunk{};
    for (;;) {
        DWORD read = 0;
        if (ReadFile(pipe, chunk.data(), static_cast<DWORD>(chunk.size()), &read, nullptr)) {
            result.insert(result.end(), chunk.begin(), chunk.begin() + read);
            return result;
        }
        if (GetLastError() != ERROR_MORE_DATA) return {};
        result.insert(result.end(), chunk.begin(), chunk.begin() + read);
    }
}

std::vector<std::uint8_t> Frame(
    std::uint8_t protocol,
    CombatPipeMessageKind kind,
    const std::vector<std::uint8_t>& payload,
    std::uint64_t sequence = 0) {
    std::vector<std::uint8_t> frame(18 + payload.size());
    frame[0] = 'G'; frame[1] = 'W'; frame[2] = 'C'; frame[3] = '2';
    frame[4] = protocol;
    frame[5] = static_cast<std::uint8_t>(kind);
    for (unsigned i = 0; i < 8; ++i) frame[6 + i] = static_cast<std::uint8_t>(sequence >> (i * 8));
    const auto payload_size = static_cast<std::uint32_t>(payload.size());
    for (unsigned i = 0; i < 4; ++i) frame[14 + i] = static_cast<std::uint8_t>(payload_size >> (i * 8));
    std::copy(payload.begin(), payload.end(), frame.begin() + 18);
    return frame;
}

bool ReadNonce(const std::wstring& path, std::vector<std::uint8_t>& nonce) {
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    nonce.resize(CitadelPipeServer::NonceBytes);
    DWORD read = 0;
    const bool ok = ReadFile(file, nonce.data(), static_cast<DWORD>(nonce.size()), &read, nullptr) &&
        read == nonce.size();
    CloseHandle(file);
    return ok;
}

bool EnqueueWithin(CitadelPipeServer& server, const CitadelEvent& event) {
    const auto deadline = std::chrono::steady_clock::now() + 500ms;
    do {
        if (server.Enqueue(event)) return true;
        std::this_thread::yield();
    } while (std::chrono::steady_clock::now() < deadline);
    return false;
}

bool WaitForConnectionState(CitadelPipeServer& server, bool connected) {
    const auto deadline = std::chrono::steady_clock::now() + 2s;
    do {
        if (server.ConnectedForTest() == connected) return true;
        std::this_thread::sleep_for(5ms);
    } while (std::chrono::steady_clock::now() < deadline);
    return false;
}

std::int64_t EventAmount(const std::vector<std::uint8_t>& frame) {
    constexpr std::size_t amount_offset = 18 + 25;
    if (frame.size() < amount_offset + 8) return -1;
    std::uint64_t value = 0;
    for (unsigned offset = 0; offset < 64; offset += 8)
        value |= static_cast<std::uint64_t>(frame[amount_offset + offset / 8]) << offset;
    return static_cast<std::int64_t>(value);
}

std::uint64_t FrameSequence(const std::vector<std::uint8_t>& frame) {
    if (frame.size() < 14) return UINT64_MAX;
    std::uint64_t value = 0;
    for (unsigned offset = 0; offset < 64; offset += 8)
        value |= static_cast<std::uint64_t>(frame[6 + offset / 8]) << offset;
    return value;
}

bool DaclContainsOnlyCurrentUserAndSystem(const std::wstring& path, SE_OBJECT_TYPE type) {
    PACL dacl = nullptr;
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    const DWORD security_error = GetNamedSecurityInfoW(
            const_cast<wchar_t*>(path.c_str()), type, DACL_SECURITY_INFORMATION,
            nullptr, nullptr, &dacl, nullptr, &descriptor);
    if (security_error != ERROR_SUCCESS || dacl == nullptr) {
        std::cerr << "GetNamedSecurityInfo failed error=" << security_error << " type=" << type << "\n";
        if (descriptor != nullptr) LocalFree(descriptor);
        return false;
    }

    HANDLE token = nullptr;
    DWORD token_size = 0;
    OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token);
    GetTokenInformation(token, TokenUser, nullptr, 0, &token_size);
    std::vector<std::uint8_t> token_buffer(token_size);
    const bool token_ok = GetTokenInformation(token, TokenUser, token_buffer.data(), token_size, &token_size) != FALSE;
    CloseHandle(token);
    if (!token_ok) {
        LocalFree(descriptor);
        return false;
    }
    const auto* token_user = reinterpret_cast<const TOKEN_USER*>(token_buffer.data());
    BYTE system_sid_buffer[SECURITY_MAX_SID_SIZE]{};
    DWORD system_sid_size = sizeof(system_sid_buffer);
    CreateWellKnownSid(WinLocalSystemSid, nullptr, system_sid_buffer, &system_sid_size);

    bool saw_user = false;
    bool saw_system = false;
    bool only_expected = dacl->AceCount == 2;
    if (!only_expected) std::cerr << "unexpected ACE count=" << dacl->AceCount << "\n";
    for (DWORD index = 0; index < dacl->AceCount; ++index) {
        void* ace = nullptr;
        if (!GetAce(dacl, index, &ace)) {
            only_expected = false;
            break;
        }
        const auto* header = static_cast<const ACE_HEADER*>(ace);
        if (header->AceType != ACCESS_ALLOWED_ACE_TYPE) {
            only_expected = false;
            break;
        }
        const auto* allowed = static_cast<const ACCESS_ALLOWED_ACE*>(ace);
        PSID sid = const_cast<DWORD*>(&allowed->SidStart);
        if (EqualSid(sid, token_user->User.Sid)) saw_user = true;
        else if (EqualSid(sid, system_sid_buffer)) saw_system = true;
        else only_expected = false;
    }
    LocalFree(descriptor);
    return only_expected && saw_user && saw_system;
}

bool PipeDaclContainsOnlyCurrentUserAndSystem(HANDLE pipe) {
    PACL dacl = nullptr;
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    const DWORD security_error = GetSecurityInfo(
        pipe, SE_KERNEL_OBJECT, DACL_SECURITY_INFORMATION,
        nullptr, nullptr, &dacl, nullptr, &descriptor);
    if (security_error != ERROR_SUCCESS || dacl == nullptr) {
        if (descriptor != nullptr) LocalFree(descriptor);
        std::cerr << "GetSecurityInfo failed error=" << security_error << "\n";
        return false;
    }

    HANDLE token = nullptr;
    DWORD token_size = 0;
    OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token);
    GetTokenInformation(token, TokenUser, nullptr, 0, &token_size);
    std::vector<std::uint8_t> token_buffer(token_size);
    const bool token_ok = GetTokenInformation(token, TokenUser, token_buffer.data(), token_size, &token_size) != FALSE;
    CloseHandle(token);
    if (!token_ok) { LocalFree(descriptor); return false; }
    const auto* token_user = reinterpret_cast<const TOKEN_USER*>(token_buffer.data());
    BYTE system_sid_buffer[SECURITY_MAX_SID_SIZE]{};
    DWORD system_sid_size = sizeof(system_sid_buffer);
    CreateWellKnownSid(WinLocalSystemSid, nullptr, system_sid_buffer, &system_sid_size);

    bool saw_user = false;
    bool saw_system = false;
    bool only_expected = dacl->AceCount == 2;
    for (DWORD index = 0; index < dacl->AceCount; ++index) {
        void* ace = nullptr;
        if (!GetAce(dacl, index, &ace)) { only_expected = false; break; }
        const auto* header = static_cast<const ACE_HEADER*>(ace);
        if (header->AceType != ACCESS_ALLOWED_ACE_TYPE) { only_expected = false; break; }
        const auto* allowed = static_cast<const ACCESS_ALLOWED_ACE*>(ace);
        PSID sid = const_cast<DWORD*>(&allowed->SidStart);
        if (EqualSid(sid, token_user->User.Sid)) saw_user = true;
        else if (EqualSid(sid, system_sid_buffer)) saw_system = true;
        else only_expected = false;
    }
    LocalFree(descriptor);
    return only_expected && saw_user && saw_system;
}

bool SecureNonceAndPipeRejectInvalidClientsAndServeEvents() {
    const std::wstring stem = UniqueStem();
    const std::wstring nonce_path =
        (std::filesystem::temp_directory_path() / (stem + L".nonce")).wstring();
    CitadelPipeServer server(stem, nonce_path, "test-4.0");
    if (!server.Start()) { std::cerr << "start failed\n"; return false; }

    std::vector<std::uint8_t> nonce;
    if (!ReadNonce(nonce_path, nonce) || nonce.size() != CitadelPipeServer::NonceBytes ||
        !DaclContainsOnlyCurrentUserAndSystem(nonce_path, SE_FILE_OBJECT)) {
        std::cerr << "nonce read or ACL failed\n";
        server.Stop();
        return false;
    }

    HANDLE rejected = Connect(stem);
    if (rejected == INVALID_HANDLE_VALUE) { std::cerr << "rejected connect failed\n"; server.Stop(); return false; }
    std::vector<std::uint8_t> wrong_nonce(nonce.size(), 0);
    if (!WriteMessage(rejected, Frame(2, CombatPipeMessageKind::Hello, wrong_nonce))) {
        std::cerr << "rejected write failed\n"; CloseHandle(rejected); server.Stop(); return false;
    }
    const bool rejected_closed = ReadMessage(rejected).empty();
    CloseHandle(rejected);

    HANDLE oversized = Connect(stem);
    if (oversized == INVALID_HANDLE_VALUE) { std::cerr << "oversized connect failed\n"; server.Stop(); return false; }
    std::vector<std::uint8_t> too_large(CitadelPipeServer::MaximumFrameBytes + 1, 7);
    WriteMessage(oversized, too_large);
    const bool oversized_closed = ReadMessage(oversized).empty();
    CloseHandle(oversized);

    HANDLE healthy = Connect(stem);
    if (healthy == INVALID_HANDLE_VALUE) { std::cerr << "healthy connect failed\n"; server.Stop(); return false; }
    const bool pipe_acl_ok = PipeDaclContainsOnlyCurrentUserAndSystem(healthy);
    const bool hello_write_ok = WriteMessage(healthy, Frame(2, CombatPipeMessageKind::Hello, nonce));
    if (!pipe_acl_ok || !hello_write_ok) {
        std::cerr << "pipe ACL=" << pipe_acl_ok << " hello write=" << hello_write_ok << "\n";
        CloseHandle(healthy); server.Stop(); return false;
    }
    const auto hello = ReadMessage(healthy);
    if (hello.size() < 19 || hello[4] != 2 || hello[5] != static_cast<std::uint8_t>(CombatPipeMessageKind::Hello)) {
        std::cerr << "hello response failed size=" << hello.size() << "\n"; CloseHandle(healthy); server.Stop(); return false;
    }

    CitadelEvent event{};
    event.kind = ConvertedEventKind::Damage;
    event.source.event_agent = 11;
    event.source.callback_agent = 12;
    event.source.profession = 4;
    event.source.subgroup = 2;
    event.target.event_agent = 21;
    event.skill_id = 1234;
    event.amount = 9001;
    event.provider_time = 42;
    event.source.name[0] = 'A';
    std::copy_n("Account.1234", 12, event.source.account_name.begin());
    event.skill_name[0] = 'S';
    if (!EnqueueWithin(server, event)) { std::cerr << "enqueue failed\n"; CloseHandle(healthy); server.Stop(); return false; }
    const auto event_frame = ReadMessage(healthy);
    const bool event_ok = event_frame.size() > 18 && event_frame[4] == 2 &&
        event_frame[5] == static_cast<std::uint8_t>(CombatPipeMessageKind::CombatEvent);
    const std::string serialized_event(event_frame.begin(), event_frame.end());
    const bool account_name_absent = serialized_event.find("Account.1234") == std::string::npos;

    std::thread stop([&] { server.Stop(); });
    const auto closing = ReadMessage(healthy);
    stop.join();
    CloseHandle(healthy);
    const bool normal_close = closing.size() == 18 &&
        closing[5] == static_cast<std::uint8_t>(CombatPipeMessageKind::Closing);
    const bool post_stop_rejected = !server.Enqueue(event);
    if (!rejected_closed) std::cerr << "wrong nonce was not closed\n";
    if (!oversized_closed) std::cerr << "oversized was not closed\n";
    if (!event_ok) std::cerr << "event frame failed size=" << event_frame.size() << "\n";
    if (!account_name_absent) std::cerr << "account name crossed the pipe\n";
    if (!normal_close) std::cerr << "normal close failed size=" << closing.size() << "\n";
    if (!post_stop_rejected) std::cerr << "post stop enqueue accepted\n";
    if (std::filesystem::exists(nonce_path)) std::cerr << "nonce not removed\n";
    return rejected_closed && oversized_closed && event_ok && account_name_absent &&
        normal_close && post_stop_rejected &&
        !std::filesystem::exists(nonce_path);
}

bool DisconnectedSessionEventsAreNotReplayedAfterReconnect() {
    const std::wstring stem = UniqueStem() + L".reconnect";
    const std::wstring nonce_path =
        (std::filesystem::temp_directory_path() / (stem + L".nonce")).wstring();
    CitadelPipeServer server(stem, nonce_path, "test-4.0");
    if (!server.Start()) return false;
    std::vector<std::uint8_t> nonce;
    if (!ReadNonce(nonce_path, nonce)) { server.Stop(); return false; }

    HANDLE first = Connect(stem);
    const bool first_connected = first != INVALID_HANDLE_VALUE &&
        WriteMessage(first, Frame(2, CombatPipeMessageKind::Hello, nonce));
    const auto first_hello = first_connected ? ReadMessage(first) : std::vector<std::uint8_t>{};
    if (!first_connected || FrameSequence(first_hello) != 0 || !WaitForConnectionState(server, true)) {
        if (first != INVALID_HANDLE_VALUE) CloseHandle(first);
        server.Stop();
        return false;
    }
    CloseHandle(first);
    if (!WaitForConnectionState(server, false)) { server.Stop(); return false; }

    CitadelEvent stale{};
    stale.kind = ConvertedEventKind::Damage;
    stale.amount = 111;
    const bool disconnected_rejected = !server.Enqueue(stale);

    HANDLE second = Connect(stem);
    const bool second_connected = second != INVALID_HANDLE_VALUE &&
        WriteMessage(second, Frame(2, CombatPipeMessageKind::Hello, nonce));
    const auto second_hello = second_connected ? ReadMessage(second) : std::vector<std::uint8_t>{};
    if (!second_connected || FrameSequence(second_hello) != 0 || !WaitForConnectionState(server, true)) {
        if (second != INVALID_HANDLE_VALUE) CloseHandle(second);
        server.Stop();
        return false;
    }
    CitadelEvent current = stale;
    current.amount = 222;
    if (!EnqueueWithin(server, current)) { CloseHandle(second); server.Stop(); return false; }
    const auto frame = ReadMessage(second);
    const bool only_current_session = EventAmount(frame) == 222;
    CloseHandle(second);
    server.Stop();
    return disconnected_rejected && only_current_session;
}

bool SquadRosterIsSentWhenTheAppConnectsLate() {
    const std::wstring stem = UniqueStem() + L".roster";
    const std::wstring nonce_path =
        (std::filesystem::temp_directory_path() / (stem + L".nonce")).wstring();
    CitadelPipeServer server(stem, nonce_path, "test-4.0");
    if (!server.Start()) return false;
    std::vector<std::uint8_t> nonce;
    if (!ReadNonce(nonce_path, nonce)) { server.Stop(); return false; }

    // Squad changes arrive before the app is open.
    CitadelEvent stays{};
    stays.kind = ConvertedEventKind::Agent;
    stays.agent_change = AgentChangeKind::Addition;
    stays.source.callback_agent = 501;
    CitadelEvent left = stays;
    left.source.callback_agent = 502;
    CitadelEvent leaves = left;
    leaves.agent_change = AgentChangeKind::Removal;
    server.Enqueue(stays);
    server.Enqueue(left);
    server.Enqueue(leaves);

    HANDLE client = Connect(stem);
    if (client == INVALID_HANDLE_VALUE ||
        !WriteMessage(client, Frame(2, CombatPipeMessageKind::Hello, nonce)) ||
        ReadMessage(client).empty() || !WaitForConnectionState(server, true)) {
        if (client != INVALID_HANDLE_VALUE) CloseHandle(client);
        server.Stop();
        return false;
    }
    const auto roster = ReadMessage(client);
    CitadelEvent live{};
    live.kind = ConvertedEventKind::Damage;
    live.amount = 333;
    const bool enqueued = EnqueueWithin(server, live);
    const auto next = enqueued ? ReadMessage(client) : std::vector<std::uint8_t>{};
    CloseHandle(client);
    server.Stop();
    // Only the member still in the squad is replayed; then live events follow.
    return roster.size() >= 6 &&
        roster[5] == static_cast<std::uint8_t>(CombatPipeMessageKind::Agent) &&
        EventAmount(next) == 333;
}

bool PerAgentExitDoesNotResetButSquadEndDoes() {
    const std::wstring stem = UniqueStem() + L".reset";
    const std::wstring nonce_path =
        (std::filesystem::temp_directory_path() / (stem + L".nonce")).wstring();
    CitadelPipeServer server(stem, nonce_path, "test-4.0");
    if (!server.Start()) return false;
    std::vector<std::uint8_t> nonce;
    if (!ReadNonce(nonce_path, nonce)) { server.Stop(); return false; }
    HANDLE client = Connect(stem);
    if (client == INVALID_HANDLE_VALUE ||
        !WriteMessage(client, Frame(2, CombatPipeMessageKind::Hello, nonce)) ||
        ReadMessage(client).empty() || !WaitForConnectionState(server, true)) {
        if (client != INVALID_HANDLE_VALUE) CloseHandle(client);
        server.Stop();
        return false;
    }

    CitadelEvent exit{};
    exit.kind = ConvertedEventKind::Context;
    exit.context = ContextKind::ExitCombat;
    CitadelEvent squad_end = exit;
    squad_end.context = ContextKind::SquadCombatEnd;
    const bool enqueued = EnqueueWithin(server, exit) && EnqueueWithin(server, squad_end);
    const auto exit_frame = enqueued ? ReadMessage(client) : std::vector<std::uint8_t>{};
    const auto reset_frame = enqueued ? ReadMessage(client) : std::vector<std::uint8_t>{};
    const bool kinds = exit_frame.size() >= 6 && reset_frame.size() >= 6 &&
        exit_frame[5] == static_cast<std::uint8_t>(CombatPipeMessageKind::CombatEvent) &&
        reset_frame[5] == static_cast<std::uint8_t>(CombatPipeMessageKind::Reset);
    CloseHandle(client);
    server.Stop();
    return enqueued && kinds;
}

bool StopCancelsAWaitingServerWithinBound() {
    const std::wstring stem = UniqueStem() + L".cancel";
    const std::wstring nonce_path =
        (std::filesystem::temp_directory_path() / (stem + L".nonce")).wstring();
    CitadelPipeServer server(stem, nonce_path, "test-4.0");
    if (!server.Start()) return false;
    const auto began = std::chrono::steady_clock::now();
    server.Stop();
    return std::chrono::steady_clock::now() - began < 2s && !std::filesystem::exists(nonce_path);
}

bool StopWaitsForPendingConnectCancellationCompletion() {
    const std::wstring stem = UniqueStem() + L".pending";
    const std::wstring nonce_path =
        (std::filesystem::temp_directory_path() / (stem + L".nonce")).wstring();
    g_pipe_pause.Reset();
    g_pipe_pause.Arm(PipeServerTestPausePoint::ConnectPending);
    g_pipe_pause.Arm(PipeServerTestPausePoint::AfterConnectCancellationCompleted);
    CitadelPipeServer server(stem, nonce_path, "test-4.0");
    if (!server.Start() || !g_pipe_pause.Wait(PipeServerTestPausePoint::ConnectPending)) {
        g_pipe_pause.ReleaseAll();
        server.Stop();
        return false;
    }
    g_pipe_pause.Release(PipeServerTestPausePoint::ConnectPending);

    std::atomic<bool> stopped{false};
    std::thread stop([&] { server.Stop(); stopped.store(true, std::memory_order_release); });
    if (!g_pipe_pause.Wait(PipeServerTestPausePoint::AfterConnectCancellationCompleted)) {
        g_pipe_pause.ReleaseAll();
        stop.join();
        return false;
    }
    const bool waited_before_return = !stopped.load(std::memory_order_acquire);
    g_pipe_pause.Release(PipeServerTestPausePoint::AfterConnectCancellationCompleted);
    stop.join();
    return waited_before_return;
}

bool StopDoesNotBlockOnAClientThatStopsReading() {
    const std::wstring stem = UniqueStem() + L".stalled";
    const std::wstring nonce_path =
        (std::filesystem::temp_directory_path() / (stem + L".nonce")).wstring();
    CitadelPipeServer server(stem, nonce_path, "test-4.0");
    if (!server.Start()) return false;
    std::vector<std::uint8_t> nonce;
    if (!ReadNonce(nonce_path, nonce)) { server.Stop(); return false; }
    HANDLE client = Connect(stem);
    if (client == INVALID_HANDLE_VALUE ||
        !WriteMessage(client, Frame(2, CombatPipeMessageKind::Hello, nonce))) {
        if (client != INVALID_HANDLE_VALUE) CloseHandle(client);
        server.Stop();
        return false;
    }
    if (ReadMessage(client).empty()) { CloseHandle(client); server.Stop(); return false; }

    CitadelEvent event{};
    event.kind = ConvertedEventKind::Damage;
    event.amount = 1;
    event.source.name.fill('A');
    event.source.account_name.fill('B');
    event.target.name.fill('C');
    event.target.account_name.fill('D');
    event.skill_name.fill('S');
    const auto fill_deadline = std::chrono::steady_clock::now() + 1s;
    while (std::chrono::steady_clock::now() < fill_deadline) {
        server.Enqueue(event);
        std::this_thread::yield();
    }

    std::atomic<bool> stopped{false};
    std::thread stop([&] { server.Stop(); stopped.store(true, std::memory_order_release); });
    std::this_thread::sleep_for(500ms);
    const bool bounded = stopped.load(std::memory_order_acquire);
    CloseHandle(client);
    stop.join();
    return bounded;
}

bool ASecondServerCannotReplaceTheActiveNonce() {
    const std::wstring stem = UniqueStem() + L".single";
    const std::wstring nonce_path =
        (std::filesystem::temp_directory_path() / (stem + L".nonce")).wstring();
    CitadelPipeServer first(stem, nonce_path, "test-4.0");
    CitadelPipeServer second(stem, nonce_path, "test-4.0");
    if (!first.Start()) return false;
    std::vector<std::uint8_t> original;
    if (!ReadNonce(nonce_path, original)) { first.Stop(); return false; }
    const bool second_started = second.Start();
    std::vector<std::uint8_t> after;
    const bool nonce_read = ReadNonce(nonce_path, after);
    second.Stop();
    first.Stop();
    return !second_started && nonce_read && after == original;
}

} // namespace

void CitadelPipeTestPause(PipeServerTestPausePoint point) noexcept {
    g_pipe_pause.Pause(point);
}

int main() {
    if (!DisconnectedSessionEventsAreNotReplayedAfterReconnect())
        return Fail("Disconnected-session events must not replay after reconnect.");
    if (!SquadRosterIsSentWhenTheAppConnectsLate())
        return Fail("The squad roster must be sent to an app that connects after the squad formed.");
    if (!PerAgentExitDoesNotResetButSquadEndDoes())
        return Fail("Per-agent ExitCombat must not reset the encounter; SquadCombatEnd must.");
    if (!StopWaitsForPendingConnectCancellationCompletion())
        return Fail("Stop must await terminal ConnectNamedPipe cancellation before event teardown.");
    if (!SecureNonceAndPipeRejectInvalidClientsAndServeEvents())
        return Fail("Pipe ACL, bounds, handshake, event, or normal close contract failed.");
    if (!StopCancelsAWaitingServerWithinBound())
        return Fail("Stop must cancel a waiting pipe server and remove its nonce file.");
    if (!StopDoesNotBlockOnAClientThatStopsReading())
        return Fail("Stop must not block on a connected client that stops reading.");
    if (!ASecondServerCannotReplaceTheActiveNonce())
        return Fail("A second server must not replace the active server nonce.");
    return 0;
}

#else

#include <iostream>
int main() {
    std::cerr << "CitadelPipeServer is not implemented.\n";
    return 1;
}

#endif
