#include "pipe_server.h"

#include <Windows.h>
#include <bcrypt.h>
#include <sddl.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <condition_variable>
#include <cstring>
#include <filesystem>
#include <mutex>
#include <string_view>
#include <thread>
#include <utility>
#include <vector>

namespace {

constexpr std::uint8_t kProtocolVersion = 2;
constexpr std::size_t kFrameHeaderBytes = 18;
constexpr std::size_t kQueueCapacity = 256;
constexpr std::size_t kRosterCapacity = 80;

struct SecurityDescriptor final {
    PSECURITY_DESCRIPTOR value{nullptr};
    ~SecurityDescriptor() { if (value != nullptr) LocalFree(value); }
};

bool BuildUserAndSystemSecurity(SecurityDescriptor& descriptor, SECURITY_ATTRIBUTES& attributes) {
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return false;

    DWORD required = 0;
    GetTokenInformation(token, TokenUser, nullptr, 0, &required);
    std::vector<std::uint8_t> token_data(required);
    if (required == 0 ||
        !GetTokenInformation(token, TokenUser, token_data.data(), required, &required)) {
        CloseHandle(token);
        return false;
    }
    CloseHandle(token);

    const auto* token_user = reinterpret_cast<const TOKEN_USER*>(token_data.data());
    LPWSTR sid_text = nullptr;
    if (!ConvertSidToStringSidW(token_user->User.Sid, &sid_text)) return false;
    const std::wstring sddl = L"D:P(A;;GA;;;SY)(A;;GA;;;" + std::wstring(sid_text) + L")";
    LocalFree(sid_text);

    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(
            sddl.c_str(), SDDL_REVISION_1, &descriptor.value, nullptr)) return false;
    attributes.nLength = sizeof(attributes);
    attributes.lpSecurityDescriptor = descriptor.value;
    attributes.bInheritHandle = FALSE;
    return true;
}

std::wstring SessionSuffix() {
    DWORD session = 0;
    if (!ProcessIdToSessionId(GetCurrentProcessId(), &session)) session = 0;
    return std::to_wstring(session);
}

std::wstring DefaultPipeName() {
    return L"GW2Citadel.Combat.v2." + SessionSuffix();
}

std::wstring DefaultNoncePath() {
    DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", nullptr, 0);
    std::wstring root;
    if (length > 1) {
        root.resize(length);
        const DWORD copied = GetEnvironmentVariableW(L"LOCALAPPDATA", root.data(), length);
        root.resize(copied);
    } else {
        wchar_t temporary[MAX_PATH]{};
        GetTempPathW(MAX_PATH, temporary);
        root = temporary;
    }
    return (std::filesystem::path(root) / L"GW2Citadel" /
        (L"combat-v2." + SessionSuffix() + L".nonce")).wstring();
}

void AppendUInt16(std::vector<std::uint8_t>& output, std::uint16_t value) {
    output.push_back(static_cast<std::uint8_t>(value));
    output.push_back(static_cast<std::uint8_t>(value >> 8));
}

void AppendUInt32(std::vector<std::uint8_t>& output, std::uint32_t value) {
    for (unsigned offset = 0; offset < 32; offset += 8)
        output.push_back(static_cast<std::uint8_t>(value >> offset));
}

void AppendUInt64(std::vector<std::uint8_t>& output, std::uint64_t value) {
    for (unsigned offset = 0; offset < 64; offset += 8)
        output.push_back(static_cast<std::uint8_t>(value >> offset));
}

template<std::size_t Size>
void AppendString(std::vector<std::uint8_t>& output, const std::array<char, Size>& value) {
    const auto end = std::find(value.begin(), value.end(), '\0');
    const auto length = static_cast<std::uint16_t>(std::distance(value.begin(), end));
    AppendUInt16(output, length);
    output.insert(output.end(), value.begin(), end);
}

void AppendActor(std::vector<std::uint8_t>& output, const ActorEvidence& actor) {
    AppendUInt64(output, actor.event_agent);
    AppendUInt64(output, actor.callback_agent);
    AppendUInt32(output, actor.profession);
    AppendUInt32(output, actor.elite);
    AppendUInt16(output, actor.team);
    AppendUInt16(output, actor.subgroup);
    AppendUInt16(output, actor.instance);
    AppendUInt16(output, actor.master_instance);
    output.push_back(actor.self ? 1 : 0);
    AppendString(output, actor.name);
    AppendUInt16(output, 0);
}

std::vector<std::uint8_t> SerializeEvent(const CitadelEvent& event) {
    std::vector<std::uint8_t> output;
    output.reserve(384);
    output.push_back(2);
    output.push_back(static_cast<std::uint8_t>(event.kind));
    output.push_back(static_cast<std::uint8_t>(event.context));
    output.push_back(static_cast<std::uint8_t>(event.agent_change));
    output.push_back(event.state_change);
    AppendUInt64(output, event.provider_time);
    AppendUInt64(output, event.context_subgroup);
    AppendUInt32(output, event.skill_id);
    AppendUInt64(output, static_cast<std::uint64_t>(event.amount));
    AppendUInt64(output, static_cast<std::uint64_t>(event.duration_milliseconds));
    AppendUInt32(output, event.barrier_damage);
    AppendUInt64(output, event.callback_id);
    AppendUInt64(output, event.callback_revision);
    AppendActor(output, event.source);
    AppendActor(output, event.target);
    AppendString(output, event.skill_name);
    return output;
}

std::vector<std::uint8_t> BuildFrame(
    CombatPipeMessageKind kind,
    std::uint64_t sequence,
    const std::vector<std::uint8_t>& payload) {
    if (payload.size() > CitadelPipeServer::MaximumFrameBytes - kFrameHeaderBytes) return {};
    std::vector<std::uint8_t> frame(kFrameHeaderBytes + payload.size());
    frame[0] = 'G'; frame[1] = 'W'; frame[2] = 'C'; frame[3] = '2';
    frame[4] = kProtocolVersion;
    frame[5] = static_cast<std::uint8_t>(kind);
    for (unsigned offset = 0; offset < 64; offset += 8)
        frame[6 + offset / 8] = static_cast<std::uint8_t>(sequence >> offset);
    const auto payload_size = static_cast<std::uint32_t>(payload.size());
    for (unsigned offset = 0; offset < 32; offset += 8)
        frame[14 + offset / 8] = static_cast<std::uint8_t>(payload_size >> offset);
    std::copy(payload.begin(), payload.end(), frame.begin() + kFrameHeaderBytes);
    return frame;
}

enum class ReadResult { Ok, Closed, Oversized };

DWORD AwaitOverlapped(
    HANDLE pipe,
    OVERLAPPED& overlapped,
    DWORD initial_error,
    DWORD timeout,
    DWORD& transferred) {
    if (initial_error != ERROR_IO_PENDING) return initial_error;
    const DWORD wait = WaitForSingleObject(overlapped.hEvent, timeout);
    if (wait != WAIT_OBJECT_0) {
        CancelIoEx(pipe, &overlapped);
        WaitForSingleObject(overlapped.hEvent, INFINITE);
    }
    if (GetOverlappedResult(pipe, &overlapped, &transferred, FALSE)) return ERROR_SUCCESS;
    return GetLastError();
}

bool WriteBytes(HANDLE pipe, const std::vector<std::uint8_t>& bytes, DWORD timeout) {
    OVERLAPPED overlapped{};
    overlapped.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (overlapped.hEvent == nullptr) return false;
    DWORD written = 0;
    const BOOL immediate = WriteFile(
        pipe, bytes.data(), static_cast<DWORD>(bytes.size()), &written, &overlapped);
    const DWORD error = immediate
        ? ERROR_SUCCESS
        : AwaitOverlapped(pipe, overlapped, GetLastError(), timeout, written);
    CloseHandle(overlapped.hEvent);
    return error == ERROR_SUCCESS && written == bytes.size();
}

void WaitForPeerClose(HANDLE pipe, DWORD timeout) {
    std::uint8_t ignored = 0;
    OVERLAPPED overlapped{};
    overlapped.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (overlapped.hEvent == nullptr) return;
    DWORD read = 0;
    const BOOL immediate = ReadFile(pipe, &ignored, 1, &read, &overlapped);
    if (!immediate) {
        (void)AwaitOverlapped(pipe, overlapped, GetLastError(), timeout, read);
    }
    CloseHandle(overlapped.hEvent);
}

ReadResult ReadMessage(HANDLE pipe, std::vector<std::uint8_t>& output) {
    output.clear();
    std::array<std::uint8_t, 4096> chunk{};
    for (;;) {
        OVERLAPPED overlapped{};
        overlapped.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        if (overlapped.hEvent == nullptr) return ReadResult::Closed;
        DWORD read = 0;
        const BOOL immediate = ReadFile(
            pipe, chunk.data(), static_cast<DWORD>(chunk.size()), &read, &overlapped);
        const DWORD error = immediate
            ? ERROR_SUCCESS
            : AwaitOverlapped(pipe, overlapped, GetLastError(), 5'000, read);
        CloseHandle(overlapped.hEvent);
        if (output.size() + read > CitadelPipeServer::MaximumFrameBytes)
            return ReadResult::Oversized;
        output.insert(output.end(), chunk.begin(), chunk.begin() + read);
        if (error == ERROR_SUCCESS) return ReadResult::Ok;
        if (error != ERROR_MORE_DATA) return ReadResult::Closed;
    }
}

bool IsValidHello(
    const std::vector<std::uint8_t>& frame,
    const std::array<std::uint8_t, CitadelPipeServer::NonceBytes>& nonce) {
    if (frame.size() != kFrameHeaderBytes + nonce.size() ||
        !std::equal(frame.begin(), frame.begin() + 4, "GWC2") ||
        frame[4] != kProtocolVersion ||
        frame[5] != static_cast<std::uint8_t>(CombatPipeMessageKind::Hello)) return false;
    std::uint32_t payload_size = 0;
    for (unsigned offset = 0; offset < 32; offset += 8)
        payload_size |= static_cast<std::uint32_t>(frame[14 + offset / 8]) << offset;
    return payload_size == nonce.size() &&
        std::equal(nonce.begin(), nonce.end(), frame.begin() + kFrameHeaderBytes);
}

} // namespace

struct CitadelPipeServer::Impl final {
    Impl(std::wstring name, std::wstring nonce_file, std::string version)
        : pipe_name(std::move(name)), nonce_path(std::move(nonce_file)), extension_version(std::move(version)) {}

    std::wstring pipe_name;
    std::wstring nonce_path;
    std::string extension_version;
    std::array<std::uint8_t, NonceBytes> nonce{};
    std::atomic<bool> running{false};
    std::atomic<bool> connected{false};
    std::atomic<HANDLE> active_pipe{INVALID_HANDLE_VALUE};
    std::thread worker;
    std::mutex lifecycle_mutex;
    std::mutex connect_mutex;
    std::condition_variable connect_changed;
    bool connect_pending{false};
    mutable std::mutex queue_mutex;
    std::condition_variable queue_changed;
    std::array<CitadelEvent, kQueueCapacity> queue{};
    std::size_t head{0};
    std::size_t tail{0};
    std::size_t count{0};
    std::mutex write_mutex;
    std::uint64_t sequence{0};
    // The current party/squad (arcDPS agent additions), kept while the app is not connected and
    // sent first on every connection, so a Citadel opened after joining a squad still knows it.
    std::mutex roster_mutex;
    std::array<CitadelEvent, kRosterCapacity> roster{};
    std::size_t roster_count{0};

    void Remember(const CitadelEvent& event) noexcept {
        if (event.kind != ConvertedEventKind::Agent ||
            (event.agent_change != AgentChangeKind::Addition && event.agent_change != AgentChangeKind::Removal)) return;
        std::lock_guard lock(roster_mutex);
        std::size_t i = 0;
        while (i < roster_count && roster[i].source.callback_agent != event.source.callback_agent) ++i;
        if (event.agent_change == AgentChangeKind::Removal) {
            if (i < roster_count) { roster[i] = roster[roster_count - 1]; --roster_count; }
        } else if (i < roster_count) {
            roster[i] = event;
        } else if (roster_count < roster.size()) {
            roster[roster_count++] = event;
        }
    }

    bool WriteNonce() noexcept {
        try {
            std::filesystem::create_directories(std::filesystem::path(nonce_path).parent_path());
        } catch (...) {
            return false;
        }
        if (BCryptGenRandom(
                nullptr, nonce.data(), static_cast<ULONG>(nonce.size()), BCRYPT_USE_SYSTEM_PREFERRED_RNG) != 0)
            return false;

        SecurityDescriptor descriptor;
        SECURITY_ATTRIBUTES security{};
        if (!BuildUserAndSystemSecurity(descriptor, security)) return false;
        HANDLE file = CreateFileW(
            nonce_path.c_str(),
            GENERIC_WRITE,
            0,
            &security,
            CREATE_ALWAYS,
            FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_TEMPORARY,
            nullptr);
        if (file == INVALID_HANDLE_VALUE) return false;
        DWORD written = 0;
        const bool ok = WriteFile(file, nonce.data(), static_cast<DWORD>(nonce.size()), &written, nullptr) &&
            written == nonce.size() && FlushFileBuffers(file);
        CloseHandle(file);
        if (!ok) DeleteFileW(nonce_path.c_str());
        return ok;
    }

    HANDLE CreatePipe() noexcept {
        SecurityDescriptor descriptor;
        SECURITY_ATTRIBUTES security{};
        if (!BuildUserAndSystemSecurity(descriptor, security)) return INVALID_HANDLE_VALUE;
        const std::wstring full_name = L"\\\\.\\pipe\\" + pipe_name;
        return CreateNamedPipeW(
            full_name.c_str(),
            PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE | FILE_FLAG_OVERLAPPED,
            PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS,
            1,
            static_cast<DWORD>(MaximumFrameBytes),
            static_cast<DWORD>(MaximumFrameBytes),
            0,
            &security);
    }

    bool WriteFrame(
        HANDLE pipe,
        CombatPipeMessageKind kind,
        const std::vector<std::uint8_t>& payload) noexcept {
        std::lock_guard lock(write_mutex);
        if (active_pipe.load(std::memory_order_acquire) != pipe) return false;
        const auto frame = BuildFrame(kind, sequence++, payload);
        if (frame.empty() && !payload.empty()) return false;
        return WriteBytes(pipe, frame, 500);
    }

    bool Pop(CitadelEvent& event) noexcept {
        std::lock_guard lock(queue_mutex);
        if (count == 0) return false;
        event = queue[head];
        head = (head + 1) % queue.size();
        --count;
        return true;
    }

    void ClearQueue() noexcept {
        std::lock_guard lock(queue_mutex);
        head = 0;
        tail = 0;
        count = 0;
    }

    void ReleasePipe(HANDLE pipe) noexcept {
        HANDLE expected = pipe;
        if (active_pipe.compare_exchange_strong(expected, INVALID_HANDLE_VALUE, std::memory_order_acq_rel)) {
            DisconnectNamedPipe(pipe);
            CloseHandle(pipe);
        }
    }

    void Serve(HANDLE pipe) noexcept {
        std::vector<std::uint8_t> input;
        if (ReadMessage(pipe, input) != ReadResult::Ok || !IsValidHello(input, nonce)) return;

        {
            std::lock_guard lock(write_mutex);
            if (active_pipe.load(std::memory_order_acquire) != pipe) return;
            sequence = 0;
        }

        const std::vector<std::uint8_t> version(extension_version.begin(), extension_version.end());
        if (version.empty() || !WriteFrame(pipe, CombatPipeMessageKind::Hello, version)) return;
        connected.store(true, std::memory_order_release);

        std::array<CitadelEvent, kRosterCapacity> members{};
        std::size_t member_count = 0;
        {
            std::lock_guard lock(roster_mutex);
            member_count = roster_count;
            std::copy_n(roster.begin(), roster_count, members.begin());
        }
        for (std::size_t i = 0; i < member_count; ++i) {
            if (!WriteFrame(pipe, CombatPipeMessageKind::Agent, SerializeEvent(members[i]))) {
                connected.store(false, std::memory_order_release);
                ClearQueue();
                return;
            }
        }

        while (running.load(std::memory_order_acquire)) {
            CitadelEvent event{};
            if (Pop(event)) {
                CombatPipeMessageKind kind = CombatPipeMessageKind::CombatEvent;
                if (event.kind == ConvertedEventKind::Agent) kind = CombatPipeMessageKind::Agent;
                else if (event.kind == ConvertedEventKind::Context && event.context == ContextKind::SquadCombatEnd)
                    kind = CombatPipeMessageKind::Reset;
                if (!WriteFrame(pipe, kind, SerializeEvent(event))) break;
                continue;
            }

            DWORD available = 0;
            if (!PeekNamedPipe(pipe, nullptr, 0, nullptr, &available, nullptr)) break;
            if (available > 0 && ReadMessage(pipe, input) != ReadResult::Ok) break;
            std::unique_lock lock(queue_mutex);
            queue_changed.wait_for(lock, std::chrono::milliseconds(10), [this] {
                return count != 0 || !running.load(std::memory_order_acquire);
            });
        }
        connected.store(false, std::memory_order_release);
        ClearQueue();
    }

    void Run(HANDLE pipe) noexcept {
        while (running.load(std::memory_order_acquire)) {
            if (pipe == INVALID_HANDLE_VALUE) {
                pipe = CreatePipe();
                if (pipe == INVALID_HANDLE_VALUE) {
                    std::this_thread::sleep_for(std::chrono::milliseconds(25));
                    continue;
                }
                active_pipe.store(pipe, std::memory_order_release);
            }
            OVERLAPPED overlapped{};
            overlapped.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
            BOOL connected_now = FALSE;
            if (overlapped.hEvent != nullptr) {
                bool pending = false;
                {
                    std::lock_guard connect_lock(connect_mutex);
                    if (running.load(std::memory_order_acquire)) {
                        connected_now = ConnectNamedPipe(pipe, &overlapped);
                        const DWORD error = connected_now ? ERROR_SUCCESS : GetLastError();
                        if (!connected_now && error == ERROR_PIPE_CONNECTED) {
                            connected_now = TRUE;
                        } else if (!connected_now && error == ERROR_IO_PENDING) {
                            connect_pending = true;
                            pending = true;
                        }
                    }
                }
                if (pending) {
#if defined(GW2CITADEL_PIPE_TESTING)
                    CitadelPipeTestPause(PipeServerTestPausePoint::ConnectPending);
#endif
                    for (;;) {
                        const DWORD wait = WaitForSingleObject(overlapped.hEvent, 50);
                        if (wait == WAIT_TIMEOUT && running.load(std::memory_order_acquire)) continue;
                        if (wait == WAIT_TIMEOUT) {
                            CancelIoEx(pipe, &overlapped);
                            WaitForSingleObject(overlapped.hEvent, INFINITE);
                        }
                        DWORD transferred = 0;
                        connected_now = GetOverlappedResult(
                            pipe, &overlapped, &transferred, TRUE);
                        break;
                    }
                    {
                        std::lock_guard connect_lock(connect_mutex);
                        connect_pending = false;
                    }
                    connect_changed.notify_all();
#if defined(GW2CITADEL_PIPE_TESTING)
                    if (!running.load(std::memory_order_acquire)) {
                        CitadelPipeTestPause(PipeServerTestPausePoint::AfterConnectCancellationCompleted);
                    }
#endif
                }
                CloseHandle(overlapped.hEvent);
            }
            if (running.load(std::memory_order_acquire) && connected_now) {
                Serve(pipe);
            }
            ReleasePipe(pipe);
            pipe = INVALID_HANDLE_VALUE;
        }
    }

    void CloseBeforeJoin(HANDLE pipe, bool was_connected) noexcept {
        if (pipe == INVALID_HANDLE_VALUE) return;
        connected.store(false, std::memory_order_release);
        CancelIoEx(pipe, nullptr);
        std::lock_guard lock(write_mutex);
        if (was_connected) {
            const auto closing = BuildFrame(CombatPipeMessageKind::Closing, sequence++, {});
            if (WriteBytes(pipe, closing, 250)) WaitForPeerClose(pipe, 200);
        }
        DisconnectNamedPipe(pipe);
        CloseHandle(pipe);
    }
};

CitadelPipeServer::CitadelPipeServer()
    : CitadelPipeServer(DefaultPipeName(), DefaultNoncePath(), "0.1.0") {}

CitadelPipeServer::CitadelPipeServer(
    std::wstring pipe_name,
    std::wstring nonce_path,
    std::string extension_version)
    : impl_(std::make_unique<Impl>(
        std::move(pipe_name), std::move(nonce_path), std::move(extension_version))) {}

CitadelPipeServer::~CitadelPipeServer() {
    Stop();
}

bool CitadelPipeServer::Start() noexcept {
    std::lock_guard lifecycle_lock(impl_->lifecycle_mutex);
    bool expected = false;
    if (!impl_->running.compare_exchange_strong(expected, true, std::memory_order_acq_rel)) return true;
    impl_->ClearQueue();
    impl_->sequence = 0;
    HANDLE initial_pipe = impl_->CreatePipe();
    if (initial_pipe == INVALID_HANDLE_VALUE) {
        impl_->running.store(false, std::memory_order_release);
        return false;
    }
    impl_->active_pipe.store(initial_pipe, std::memory_order_release);
    if (!impl_->WriteNonce()) {
        impl_->active_pipe.store(INVALID_HANDLE_VALUE, std::memory_order_release);
        CloseHandle(initial_pipe);
        impl_->running.store(false, std::memory_order_release);
        return false;
    }
    try {
        impl_->worker = std::thread([this, initial_pipe] { impl_->Run(initial_pipe); });
    } catch (...) {
        impl_->running.store(false, std::memory_order_release);
        impl_->active_pipe.store(INVALID_HANDLE_VALUE, std::memory_order_release);
        CloseHandle(initial_pipe);
        DeleteFileW(impl_->nonce_path.c_str());
        return false;
    }
    return true;
}

void CitadelPipeServer::Stop() noexcept {
    std::lock_guard lifecycle_lock(impl_->lifecycle_mutex);
    if (!impl_->running.load(std::memory_order_acquire)) return;
    HANDLE pipe = impl_->active_pipe.exchange(INVALID_HANDLE_VALUE, std::memory_order_acq_rel);
    const bool was_connected = impl_->connected.exchange(false, std::memory_order_acq_rel);
    impl_->running.store(false, std::memory_order_release);
    impl_->queue_changed.notify_all();
    if (pipe != INVALID_HANDLE_VALUE) {
        std::unique_lock connect_lock(impl_->connect_mutex);
        CancelIoEx(pipe, nullptr);
        impl_->connect_changed.wait(connect_lock, [this] { return !impl_->connect_pending; });
    }
    impl_->CloseBeforeJoin(pipe, was_connected);
    if (impl_->worker.joinable()) impl_->worker.join();
    impl_->connected.store(false, std::memory_order_release);
    impl_->ClearQueue();
    DeleteFileW(impl_->nonce_path.c_str());
}

bool CitadelPipeServer::Enqueue(const CitadelEvent& event) noexcept {
    impl_->Remember(event);
    if (!impl_->running.load(std::memory_order_acquire) ||
        !impl_->connected.load(std::memory_order_acquire)) return false;
    std::unique_lock lock(impl_->queue_mutex, std::try_to_lock);
    if (!lock.owns_lock() || !impl_->running.load(std::memory_order_acquire) ||
        !impl_->connected.load(std::memory_order_acquire) ||
        impl_->count == impl_->queue.size()) return false;
    impl_->queue[impl_->tail] = event;
    impl_->tail = (impl_->tail + 1) % impl_->queue.size();
    ++impl_->count;
    lock.unlock();
    impl_->queue_changed.notify_one();
    return true;
}

std::size_t CitadelPipeServer::PendingCount() const noexcept {
    std::lock_guard lock(impl_->queue_mutex);
    return impl_->count;
}

const std::wstring& CitadelPipeServer::PipeName() const noexcept { return impl_->pipe_name; }
const std::wstring& CitadelPipeServer::NoncePath() const noexcept { return impl_->nonce_path; }
#if defined(GW2CITADEL_PIPE_TESTING)
bool CitadelPipeServer::ConnectedForTest() const noexcept {
    return impl_->connected.load(std::memory_order_acquire);
}
#endif
