#include "coop.h"

#include <windows.h>

#include <atomic>
#include <cstdint>
#include <cstring>

#include "MinHook.h"
#include "commandpacing.h"
#include "log.h"
#include "settings.h"

namespace coop {
namespace {

// All offsets are for the 2026-09-03 x64 build.
//
// FUN_14007D500 adds one user command to the ring, once per rendered frame.
constexpr uintptr_t kCreateCommandOffset = 0x7D500;
// The bytes include two global addresses, so another build cannot match and
// leave the data offsets below pointing at something else.
constexpr unsigned char kCreateCommandCode[] = {0x48, 0x83, 0xEC, 0x68, 0x48, 0x8B, 0x05, 0x75,
                                                0xE2, 0xE7, 0x01, 0x80, 0x78, 0x10, 0x00, 0x74};

constexpr uintptr_t kInCoopOffset = 0x6446AC;    // byte
constexpr uintptr_t kIsHostOffset = 0x247ADD3;   // byte
constexpr uintptr_t kCommandRing = 0x6E2750;     // 128 commands of 64 bytes
constexpr uintptr_t kCommandNumber = 0x6E4750;
constexpr uintptr_t kCommandOverride = 0x6E4758; // next command has its angles set by the game
constexpr uintptr_t kPacketSequence = 0x6479F0;
constexpr uintptr_t kSentCommands = 0x6EF4BC;    // newest command per sent packet
constexpr int kSentMask = 15;
constexpr size_t kSentStride = 8;

constexpr uintptr_t kPlayerState = 0x647A00;
constexpr size_t kPlayerStateStride = 0x2670;
constexpr int kLocalPlayer = 2;
constexpr int kMaxPlayers = 2;

constexpr uintptr_t kEntities = 0xF57CF0;
constexpr size_t kEntityStride = 0x2A0;
constexpr size_t kEntityClient = 0x110;
constexpr size_t kEntityHealth = 0x16C;

constexpr ULONGLONG kMinAliveMs = 2000;
constexpr ULONGLONG kCloseDelayMs = 2000;

using CreateCommandFn = void (*)();
CreateCommandFn g_createCommand = nullptr;

uintptr_t g_base = 0;
bool g_knownBuild = false;
std::atomic<bool> g_syncFix{true};

template <typename T>
T& Game(uintptr_t offset) {
    return *reinterpret_cast<T*>(g_base + offset);
}

void HookedCreateCommand() {
    static bool lastWasOverride = false;

    int& number = Game<int>(kCommandNumber);
    const int before = number;
    const bool isOverride = Game<int>(kCommandOverride) != 0;

    g_createCommand();

    if (number != before + 1) return;
    const bool mergeable = !isOverride && !lastWasOverride;
    lastWasOverride = isOverride;
    if (!mergeable || !g_syncFix.load(std::memory_order_relaxed) || !InMatch()) return;

    const int packet = (Game<int>(kPacketSequence) - 1) & kSentMask;
    const int lastSent = Game<int>(kSentCommands + static_cast<size_t>(packet) * kSentStride);
    number = commandpacing::Pace(&Game<uint8_t>(kCommandRing), number, lastSent);
}

bool LocalPlayerAlive() {
    for (int i = 0; i < kMaxPlayers; ++i) {
        if (Game<int>(kPlayerState + i * kPlayerStateStride) != kLocalPlayer) continue;
        const uintptr_t entity = kEntities + i * kEntityStride;
        return Game<void*>(entity + kEntityClient) != nullptr &&
               Game<int>(entity + kEntityHealth) > 0;
    }
    return false;
}

bool AnyPlayerPresent() {
    for (int i = 0; i < kMaxPlayers; ++i) {
        if (Game<void*>(kEntities + i * kEntityStride + kEntityClient) != nullptr) return true;
    }
    return false;
}

BOOL CALLBACK FindGameWindow(HWND window, LPARAM parameter) {
    DWORD pid = 0;
    GetWindowThreadProcessId(window, &pid);
    if (pid != GetCurrentProcessId() || !IsWindowVisible(window)) return TRUE;
    if (GetWindow(window, GW_OWNER) != nullptr || GetWindowTextLengthW(window) <= 0) return TRUE;
    *reinterpret_cast<HWND*>(parameter) = window;
    return FALSE;
}

void CloseGame() {
    HWND window = nullptr;
    EnumWindows(FindGameWindow, reinterpret_cast<LPARAM>(&window));
    if (!window) {
        LogF(L"co-op: couldn't find the game window to close");
        return;
    }
    LogF(L"co-op: match over for this player, closing the game");
    PostMessageW(window, WM_CLOSE, 0, 0);
}

void TickEndOnDeath(bool enabled) {
    static ULONGLONG aliveSince = 0;
    static ULONGLONG closeAt = 0;

    if (!enabled) {
        aliveSince = 0;
        closeAt = 0;
        return;
    }

    const ULONGLONG now = GetTickCount64();
    if (InMatch() && !IsHost() && LocalPlayerAlive()) {
        if (aliveSince == 0) aliveSince = now;
        closeAt = 0;
        return;
    }
    if (InMatch() && AnyPlayerPresent()) return;

    if (aliveSince != 0 && now - aliveSince >= kMinAliveMs) closeAt = now + kCloseDelayMs;
    aliveSince = 0;
    if (closeAt != 0 && now >= closeAt) {
        closeAt = 0;
        CloseGame();
    }
}

}  // namespace

bool Install() {
    g_base = reinterpret_cast<uintptr_t>(GetModuleHandleW(nullptr));
    if (!g_base) return false;

    void* target = reinterpret_cast<void*>(g_base + kCreateCommandOffset);
    if (std::memcmp(target, kCreateCommandCode, sizeof(kCreateCommandCode)) != 0) {
        LogF(L"co-op: unexpected code at module+0x%zx, co-op features off", kCreateCommandOffset);
        return false;
    }
    g_knownBuild = true;

    const MH_STATUS init = MH_Initialize();
    if ((init != MH_OK && init != MH_ERROR_ALREADY_INITIALIZED) ||
        MH_CreateHook(target, reinterpret_cast<void*>(&HookedCreateCommand),
                      reinterpret_cast<void**>(&g_createCommand)) != MH_OK ||
        MH_EnableHook(target) != MH_OK) {
        LogF(L"co-op: hook at module+0x%zx failed", kCreateCommandOffset);
        return false;
    }
    LogF(L"co-op: hook at module+0x%zx", kCreateCommandOffset);
    return true;
}

bool InMatch() {
    return g_knownBuild && Game<uint8_t>(kInCoopOffset) != 0;
}

bool IsHost() {
    return g_knownBuild && Game<uint8_t>(kIsHostOffset) != 0;
}

void Update(const ModSettings& settings) {
    g_syncFix.store(settings.coopSyncFix, std::memory_order_relaxed);
    if (!g_knownBuild) return;

    static bool wasInMatch = false;
    const bool inMatch = InMatch();
    if (inMatch != wasInMatch) {
        wasInMatch = inMatch;
        if (inMatch) {
            LogF(L"co-op: match started as %s, sync fix %s", IsHost() ? L"host" : L"guest",
                 settings.coopSyncFix ? L"on" : L"off");
        } else {
            LogF(L"co-op: match ended");
        }
    }
    TickEndOnDeath(settings.coopEndOnDeath);
}

}  // namespace coop
