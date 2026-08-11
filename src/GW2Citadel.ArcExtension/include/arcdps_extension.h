#pragma once

// ABI declarations derived from the documented arcDPS extension API.
// Source: https://www.deltaconnected.com/arcdps/api/README.txt
// Event layout source: https://www.deltaconnected.com/arcdps/evtc/README.txt
// Retrieved: 2026-08-11. These declarations contain no arcDPS implementation code.

#include <cstddef>
#include <cstdint>

struct cbtevent {
    std::uint64_t time;
    std::uint64_t src_agent;
    std::uint64_t dst_agent;
    std::int32_t value;
    std::int32_t buff_dmg;
    std::uint32_t overstack_value;
    std::uint32_t skillid;
    std::uint16_t src_instid;
    std::uint16_t dst_instid;
    std::uint16_t src_master_instid;
    std::uint16_t dst_master_instid;
    std::uint8_t iff;
    std::uint8_t buff;
    std::uint8_t result;
    std::uint8_t is_activation;
    std::uint8_t is_buffremove;
    std::uint8_t is_ninety;
    std::uint8_t is_fifty;
    std::uint8_t is_moving;
    std::uint8_t is_statechange;
    std::uint8_t is_flanking;
    std::uint8_t is_shields;
    std::uint8_t is_offcycle;
    std::uint8_t pad61;
    std::uint8_t pad62;
    std::uint8_t pad63;
    std::uint8_t pad64;
};

struct ag {
    const char* name;
    std::uintptr_t id;
    std::uint32_t prof;
    std::uint32_t elite;
    std::uint32_t self;
    std::uint16_t team;
};

struct arcdps_exports {
    std::uint64_t size;
    std::uint32_t sig;
    std::uint32_t imguivers;
    const char* out_name;
    const char* out_build;
    void* wnd_nofilter;
    void* combat;
    void* imgui;
    void* options_tab;
    void* combat_local;
    void* wnd_filter;
    void* options_windows;
};

enum arcdps_extension_removal_reason : std::uint32_t {
    ARCDPS_EXTENSION_REMOVE_VIA_EXPORT = 11
};

using arcdps_init_fn = arcdps_exports* (*)();
using arcdps_release_fn = void (*)();
using arcdps_combat_fn = void (*)(cbtevent*, ag*, ag*, const char*, std::uint64_t, std::uint64_t);

extern "C" __declspec(dllexport) void* get_init_addr(
    char* arc_version,
    void* imgui_context,
    void* id3d_ptr,
    void* arcdps_module,
    void* malloc_fn,
    void* free_fn,
    std::uint32_t imgui_version);

extern "C" __declspec(dllexport) void* get_release_addr(std::uint32_t reason);
