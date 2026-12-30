#include "netdiag.h"

#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

#include <atomic>
#include <cstdint>

#include "MinHook.h"
#include "coop.h"
#include "dvar.h"
#include "log.h"
#include "settings.h"

// Steamworks' old flat interface. The game imports SteamNetworking() and calls
// SendP2PPacket / IsP2PPacketAvailable / ReadP2PPacket / GetP2PSessionState
// through its vtable. Watching those calls tells us whether the two players are
// still exchanging packets when their game state diverges. Nothing here changes
// a packet, a return value or game memory.
namespace netdiag {
namespace {

using SendP2PFn = bool (*)(void* self, uint64_t remote, const void* data, uint32_t size,
                           int sendType, int channel);
using AvailableP2PFn = bool (*)(void* self, uint32_t* size, int channel);
using ReadP2PFn = bool (*)(void* self, void* dest, uint32_t destSize, uint32_t* size,
                           uint64_t* remote, int channel);
using SessionStateFn = bool (*)(void* self, uint64_t remote, void* state);

struct P2PSessionState {
    uint8_t active;
    uint8_t connecting;
    uint8_t error;
    uint8_t relay;
    int32_t bytesQueued;
    int32_t packetsQueued;
    uint32_t remoteIp;
    uint16_t remotePort;
};

SendP2PFn g_sendOriginal = nullptr;
AvailableP2PFn g_availableOriginal = nullptr;
ReadP2PFn g_readOriginal = nullptr;
SessionStateFn g_stateOriginal = nullptr;
void* g_interface = nullptr;

std::atomic<uint64_t> g_sentPackets{0};
std::atomic<uint64_t> g_sentBytes{0};
std::atomic<uint64_t> g_sendFailures{0};
std::atomic<uint64_t> g_sendTypes[4]{};
std::atomic<uint64_t> g_sendChannels[8]{};
std::atomic<uint64_t> g_receiveChannels[8]{};
std::atomic<uint64_t> g_receivedPackets{0};
std::atomic<uint64_t> g_receivedBytes{0};
std::atomic<uint64_t> g_availablePolls{0};
std::atomic<uint64_t> g_availableHits{0};
std::atomic<uint64_t> g_lastSendAt{0};
std::atomic<uint64_t> g_lastReceiveAt{0};
std::atomic<uint64_t> g_maxSendGap{0};
std::atomic<uint64_t> g_maxReceiveGap{0};
std::atomic<uint64_t> g_lastRemote{0};
std::atomic<uint32_t> g_lastReceivedSize{0};
std::atomic<uint32_t> g_lastReceivedChannel{0};

std::atomic<bool> g_enabled{false};
std::atomic<bool> g_installed{false};
ULONGLONG g_nextInstallTry = 0;
ULONGLONG g_nextSummary = 0;
ULONGLONG g_nextDvarRefresh = 0;
bool g_reportedMissing = false;

struct Watch {
    const char* name;
    unsigned char type;
    DvarRef ref;
    int attempts = 0;
    bool everFound = false;
};

Watch g_watches[] = {
    {"sv_running", 0, {}},
    {"cl_maxpackets", 5, {}},
    {"com_maxfps", 5, {}},
    {"r_vsync", 5, {}},
    {"cl_packetdup", 5, {}},
    {"net_lagPingMax", 1, {}},
    {"net_lagPingPeak", 1, {}},
    {"net_lagPingMin", 1, {}},
    {"net_lagPacketLoss", 1, {}},
    {"net_lagPacketDup", 1, {}},
    {"net_lagPacketWindow", 1, {}},
    {"hud_missionFailed", 0, {}},
};

void RaiseGap(std::atomic<uint64_t>& target, uint64_t gap) {
    uint64_t current = target.load(std::memory_order_relaxed);
    while (gap > current &&
           !target.compare_exchange_weak(current, gap, std::memory_order_relaxed)) {
    }
}

void NoteSend(uint64_t remote, uint32_t size, int sendType, int channel) {
    const uint64_t now = GetTickCount64();
    const uint64_t previous = g_lastSendAt.exchange(now, std::memory_order_relaxed);
    if (previous != 0) RaiseGap(g_maxSendGap, now - previous);
    g_lastRemote.store(remote, std::memory_order_relaxed);
    g_sentPackets.fetch_add(1, std::memory_order_relaxed);
    g_sentBytes.fetch_add(size, std::memory_order_relaxed);
    if (sendType >= 0 && sendType < 4) g_sendTypes[sendType].fetch_add(1, std::memory_order_relaxed);
    if (channel >= 0 && channel < 8) g_sendChannels[channel].fetch_add(1, std::memory_order_relaxed);
}

void NoteReceive(uint64_t remote, uint32_t size, int channel) {
    const uint64_t now = GetTickCount64();
    const uint64_t previous = g_lastReceiveAt.exchange(now, std::memory_order_relaxed);
    if (previous != 0) RaiseGap(g_maxReceiveGap, now - previous);
    g_lastRemote.store(remote, std::memory_order_relaxed);
    g_lastReceivedSize.store(size, std::memory_order_relaxed);
    g_lastReceivedChannel.store(static_cast<uint32_t>(channel), std::memory_order_relaxed);
    g_receivedPackets.fetch_add(1, std::memory_order_relaxed);
    g_receivedBytes.fetch_add(size, std::memory_order_relaxed);
    if (channel >= 0 && channel < 8) g_receiveChannels[channel].fetch_add(1, std::memory_order_relaxed);
}

bool __fastcall HookedSend(void* self, uint64_t remote, const void* data, uint32_t size,
                           int sendType, int channel) {
    if (!g_sendOriginal) return false;
    const bool result = g_sendOriginal(self, remote, data, size, sendType, channel);
    if (result) {
        NoteSend(remote, size, sendType, channel);
    } else {
        g_sendFailures.fetch_add(1, std::memory_order_relaxed);
    }
    return result;
}

bool __fastcall HookedAvailable(void* self, uint32_t* size, int channel) {
    if (!g_availableOriginal) return false;
    g_availablePolls.fetch_add(1, std::memory_order_relaxed);
    const bool result = g_availableOriginal(self, size, channel);
    if (result) g_availableHits.fetch_add(1, std::memory_order_relaxed);
    return result;
}

bool __fastcall HookedRead(void* self, void* dest, uint32_t destSize, uint32_t* size,
                           uint64_t* remote, int channel) {
    if (!g_readOriginal) return false;
    const bool result = g_readOriginal(self, dest, destSize, size, remote, channel);
    if (result) {
        const uint64_t from = remote ? *remote : 0;
        NoteReceive(from, size ? *size : 0, channel);
    }
    return result;
}

// The game also talks over plain Winsock UDP (Demonware and the peer host).
// These are the sockets behind the traffic that never appears in the Steam P2P
// counters above. Count only; every byte still goes to the original function.
using SocketSendToFn = int(WSAAPI*)(SOCKET, const char*, int, int, const sockaddr*, int);
using SocketRecvFromFn = int(WSAAPI*)(SOCKET, char*, int, int, sockaddr*, int*);
using SocketSendFn = int(WSAAPI*)(SOCKET, const char*, int, int);
using SocketRecvFn = int(WSAAPI*)(SOCKET, char*, int, int);

SocketSendToFn g_socketSendToOriginal = nullptr;
SocketRecvFromFn g_socketRecvFromOriginal = nullptr;
SocketSendFn g_socketSendOriginal = nullptr;
SocketRecvFn g_socketRecvOriginal = nullptr;
bool g_socketInstalled = false;
bool g_socketReportedMissing = false;

constexpr int kMaxSocketEndpoints = 12;
struct SocketEndpoint {
    uint16_t localPort;
    uint32_t remoteIp;
    uint16_t remotePort;
    uint64_t sentPackets;
    uint64_t sentBytes;
    uint64_t receivedPackets;
    uint64_t receivedBytes;
    uint64_t lastReceiveAt;
};

SRWLOCK g_socketLock = SRWLOCK_INIT;
SocketEndpoint g_socketEndpoints[kMaxSocketEndpoints]{};
int g_socketEndpointCount = 0;
uint64_t g_socketSentPackets = 0;
uint64_t g_socketSentBytes = 0;
uint64_t g_socketReceivedPackets = 0;
uint64_t g_socketReceivedBytes = 0;
uint64_t g_socketErrors = 0;
uint64_t g_socketLastSendAt = 0;
uint64_t g_socketLastReceiveAt = 0;
uint64_t g_socketMaxSendGap = 0;
uint64_t g_socketMaxReceiveGap = 0;

void RaiseSocketGap(uint64_t& target, uint64_t gap) {
    if (gap > target) target = gap;
}

uint16_t SocketLocalPort(SOCKET socket) {
    sockaddr_storage address{};
    int length = sizeof(address);
    if (getsockname(socket, reinterpret_cast<sockaddr*>(&address), &length) != 0) return 0;
    if (address.ss_family == AF_INET) {
        return ntohs(reinterpret_cast<const sockaddr_in*>(&address)->sin_port);
    }
    if (address.ss_family == AF_INET6) {
        return ntohs(reinterpret_cast<const sockaddr_in6*>(&address)->sin6_port);
    }
    return 0;
}

bool EndpointFromAddress(const sockaddr* address, int length, uint32_t& ip, uint16_t& port) {
    if (!address || length < static_cast<int>(sizeof(sockaddr_in))) return false;
    if (address->sa_family != AF_INET) return false;
    const auto* ipv4 = reinterpret_cast<const sockaddr_in*>(address);
    ip = ntohl(ipv4->sin_addr.s_addr);
    port = ntohs(ipv4->sin_port);
    return true;
}

bool SocketPeer(SOCKET socket, uint32_t& ip, uint16_t& port) {
    sockaddr_storage address{};
    int length = sizeof(address);
    if (getpeername(socket, reinterpret_cast<sockaddr*>(&address), &length) != 0) return false;
    return EndpointFromAddress(reinterpret_cast<const sockaddr*>(&address), length, ip, port);
}

void NoteSocket(bool outgoing, SOCKET socket, uint32_t remoteIp, uint16_t remotePort,
                int bytes) {
    if (bytes <= 0 || !g_enabled.load(std::memory_order_relaxed)) return;
    const uint16_t localPort = SocketLocalPort(socket);
    const uint64_t now = GetTickCount64();

    AcquireSRWLockExclusive(&g_socketLock);

    SocketEndpoint* endpoint = nullptr;
    for (int i = 0; i < g_socketEndpointCount; ++i) {
        SocketEndpoint& candidate = g_socketEndpoints[i];
        if (candidate.localPort == localPort && candidate.remoteIp == remoteIp &&
            candidate.remotePort == remotePort) {
            endpoint = &candidate;
            break;
        }
    }
    if (!endpoint && g_socketEndpointCount < kMaxSocketEndpoints) {
        endpoint = &g_socketEndpoints[g_socketEndpointCount++];
        *endpoint = SocketEndpoint{};
        endpoint->localPort = localPort;
        endpoint->remoteIp = remoteIp;
        endpoint->remotePort = remotePort;
    }
    if (!endpoint) {
        // Keep the fixed table bounded. Reuse the oldest receive slot.
        endpoint = &g_socketEndpoints[0];
        for (int i = 1; i < g_socketEndpointCount; ++i) {
            if (g_socketEndpoints[i].lastReceiveAt < endpoint->lastReceiveAt) {
                endpoint = &g_socketEndpoints[i];
            }
        }
        *endpoint = SocketEndpoint{};
        endpoint->localPort = localPort;
        endpoint->remoteIp = remoteIp;
        endpoint->remotePort = remotePort;
    }

    if (outgoing) {
        endpoint->sentPackets += 1;
        endpoint->sentBytes += static_cast<uint64_t>(bytes);
        g_socketSentPackets += 1;
        g_socketSentBytes += static_cast<uint64_t>(bytes);
        if (g_socketLastSendAt != 0) RaiseSocketGap(g_socketMaxSendGap, now - g_socketLastSendAt);
        g_socketLastSendAt = now;
    } else {
        endpoint->receivedPackets += 1;
        endpoint->receivedBytes += static_cast<uint64_t>(bytes);
        endpoint->lastReceiveAt = now;
        g_socketReceivedPackets += 1;
        g_socketReceivedBytes += static_cast<uint64_t>(bytes);
        if (g_socketLastReceiveAt != 0) {
            RaiseSocketGap(g_socketMaxReceiveGap, now - g_socketLastReceiveAt);
        }
        g_socketLastReceiveAt = now;
    }

    ReleaseSRWLockExclusive(&g_socketLock);
}

void NoteSocketError() {
    // A non-blocking socket with nothing to read is the normal case.
    if (WSAGetLastError() == WSAEWOULDBLOCK) return;
    AcquireSRWLockExclusive(&g_socketLock);
    ++g_socketErrors;
    ReleaseSRWLockExclusive(&g_socketLock);
}

int WSAAPI HookedSocketSendTo(SOCKET socket, const char* buffer, int length, int flags,
                              const sockaddr* to, int toLength) {
    if (!g_socketSendToOriginal) return SOCKET_ERROR;
    const int result = g_socketSendToOriginal(socket, buffer, length, flags, to, toLength);
    if (result == SOCKET_ERROR) {
        NoteSocketError();
        return result;
    }
    uint32_t ip = 0;
    uint16_t port = 0;
    if (!EndpointFromAddress(to, toLength, ip, port)) SocketPeer(socket, ip, port);
    NoteSocket(true, socket, ip, port, result);
    return result;
}

int WSAAPI HookedSocketRecvFrom(SOCKET socket, char* buffer, int length, int flags,
                                sockaddr* from, int* fromLength) {
    if (!g_socketRecvFromOriginal) return SOCKET_ERROR;
    const int result = g_socketRecvFromOriginal(socket, buffer, length, flags, from, fromLength);
    if (result == SOCKET_ERROR) {
        NoteSocketError();
        return result;
    }
    uint32_t ip = 0;
    uint16_t port = 0;
    if (from && fromLength) {
        EndpointFromAddress(from, *fromLength, ip, port);
    }
    if (ip == 0 && port == 0) SocketPeer(socket, ip, port);
    NoteSocket(false, socket, ip, port, result);
    return result;
}

int WSAAPI HookedSocketSend(SOCKET socket, const char* buffer, int length, int flags) {
    if (!g_socketSendOriginal) return SOCKET_ERROR;
    const int result = g_socketSendOriginal(socket, buffer, length, flags);
    if (result == SOCKET_ERROR) {
        NoteSocketError();
        return result;
    }
    uint32_t ip = 0;
    uint16_t port = 0;
    SocketPeer(socket, ip, port);
    NoteSocket(true, socket, ip, port, result);
    return result;
}

int WSAAPI HookedSocketRecv(SOCKET socket, char* buffer, int length, int flags) {
    if (!g_socketRecvOriginal) return SOCKET_ERROR;
    const int result = g_socketRecvOriginal(socket, buffer, length, flags);
    if (result == SOCKET_ERROR) {
        NoteSocketError();
        return result;
    }
    uint32_t ip = 0;
    uint16_t port = 0;
    SocketPeer(socket, ip, port);
    NoteSocket(false, socket, ip, port, result);
    return result;
}

void CreateSocketHook(HMODULE winsock, const char* name, void* detour, void** original) {
    void* target = reinterpret_cast<void*>(GetProcAddress(winsock, name));
    if (!target) {
        LogF(L"net: ws2_32 has no %S, that hook is off", name);
        return;
    }
    const MH_STATUS created = MH_CreateHook(target, detour, original);
    if (created != MH_OK) {
        LogF(L"net: could not hook ws2_32 %S (%d)", name, static_cast<int>(created));
        return;
    }
    const MH_STATUS enabled = MH_EnableHook(target);
    if (enabled != MH_OK) {
        LogF(L"net: could not enable ws2_32 %S (%d)", name, static_cast<int>(enabled));
    }
}

void InstallSocketHooks() {
    if (g_socketInstalled) return;
    HMODULE winsock = GetModuleHandleW(L"WS2_32.dll");
    if (!winsock) {
        if (!g_socketReportedMissing) {
            LogF(L"net: WS2_32.dll is not loaded, winsock diagnostics off");
            g_socketReportedMissing = true;
        }
        return;
    }
    const MH_STATUS initialized = MH_Initialize();
    if (initialized != MH_OK && initialized != MH_ERROR_ALREADY_INITIALIZED) {
        LogF(L"net: MinHook init failed for winsock (%d)", static_cast<int>(initialized));
        return;
    }
    CreateSocketHook(winsock, "sendto", reinterpret_cast<void*>(&HookedSocketSendTo),
                     reinterpret_cast<void**>(&g_socketSendToOriginal));
    CreateSocketHook(winsock, "recvfrom", reinterpret_cast<void*>(&HookedSocketRecvFrom),
                     reinterpret_cast<void**>(&g_socketRecvFromOriginal));
    CreateSocketHook(winsock, "send", reinterpret_cast<void*>(&HookedSocketSend),
                     reinterpret_cast<void**>(&g_socketSendOriginal));
    CreateSocketHook(winsock, "recv", reinterpret_cast<void*>(&HookedSocketRecv),
                     reinterpret_cast<void**>(&g_socketRecvOriginal));
    g_socketInstalled = true;
    LogF(L"net: winsock sendto/recvfrom/send/recv hooks active");
}

void LogSocketState(uint64_t now) {
    SocketEndpoint snapshot[kMaxSocketEndpoints]{};
    int count = 0;
    uint64_t sent = 0;
    uint64_t sentBytes = 0;
    uint64_t received = 0;
    uint64_t receivedBytes = 0;
    uint64_t errors = 0;
    uint64_t maxSendGap = 0;
    uint64_t maxReceiveGap = 0;
    uint64_t lastReceiveAt = 0;

    AcquireSRWLockExclusive(&g_socketLock);
    count = g_socketEndpointCount;
    for (int i = 0; i < count; ++i) snapshot[i] = g_socketEndpoints[i];
    sent = g_socketSentPackets;
    sentBytes = g_socketSentBytes;
    received = g_socketReceivedPackets;
    receivedBytes = g_socketReceivedBytes;
    errors = g_socketErrors;
    maxSendGap = g_socketMaxSendGap;
    maxReceiveGap = g_socketMaxReceiveGap;
    lastReceiveAt = g_socketLastReceiveAt;
    for (int i = 0; i < count; ++i) {
        g_socketEndpoints[i].sentPackets = 0;
        g_socketEndpoints[i].sentBytes = 0;
        g_socketEndpoints[i].receivedPackets = 0;
        g_socketEndpoints[i].receivedBytes = 0;
    }
    g_socketSentPackets = 0;
    g_socketSentBytes = 0;
    g_socketReceivedPackets = 0;
    g_socketReceivedBytes = 0;
    g_socketErrors = 0;
    g_socketMaxSendGap = 0;
    g_socketMaxReceiveGap = 0;
    ReleaseSRWLockExclusive(&g_socketLock);

    if (sent == 0 && received == 0 && errors == 0) return;

    LogF(L"net: sock 5s send=%llu pkts/%llu B recv=%llu pkts/%llu B err=%llu maxGap send=%llums recv=%llums lastRecvAge=%llums",
         static_cast<unsigned long long>(sent), static_cast<unsigned long long>(sentBytes),
         static_cast<unsigned long long>(received),
         static_cast<unsigned long long>(receivedBytes),
         static_cast<unsigned long long>(errors),
         static_cast<unsigned long long>(maxSendGap),
         static_cast<unsigned long long>(maxReceiveGap),
         static_cast<unsigned long long>(lastReceiveAt == 0 || lastReceiveAt > now
                                             ? 0
                                             : now - lastReceiveAt));

    int chosen[4] = {-1, -1, -1, -1};
    for (int i = 0; i < count; ++i) {
        const uint64_t total = snapshot[i].sentPackets + snapshot[i].receivedPackets;
        if (total == 0) continue;
        for (int slot = 0; slot < 4; ++slot) {
            if (chosen[slot] < 0 ||
                total > snapshot[chosen[slot]].sentPackets + snapshot[chosen[slot]].receivedPackets) {
                for (int shift = 3; shift > slot; --shift) chosen[shift] = chosen[shift - 1];
                chosen[slot] = i;
                break;
            }
        }
    }

    for (int slot = 0; slot < 4 && chosen[slot] >= 0; ++slot) {
        const SocketEndpoint& endpoint = snapshot[chosen[slot]];
        LogF(L"net: sock ep local=%u remote=%u.%u.%u.%u:%u sent=%llu/%llu recv=%llu/%llu lastRecvAge=%llums",
             static_cast<unsigned>(endpoint.localPort),
             static_cast<unsigned>((endpoint.remoteIp >> 24) & 0xFF),
             static_cast<unsigned>((endpoint.remoteIp >> 16) & 0xFF),
             static_cast<unsigned>((endpoint.remoteIp >> 8) & 0xFF),
             static_cast<unsigned>(endpoint.remoteIp & 0xFF),
             static_cast<unsigned>(endpoint.remotePort),
             static_cast<unsigned long long>(endpoint.sentPackets),
             static_cast<unsigned long long>(endpoint.sentBytes),
             static_cast<unsigned long long>(endpoint.receivedPackets),
             static_cast<unsigned long long>(endpoint.receivedBytes),
             static_cast<unsigned long long>(endpoint.lastReceiveAt == 0 ||
                                                     endpoint.lastReceiveAt > now
                                                 ? 0
                                                 : now - endpoint.lastReceiveAt));
    }
}

void RefreshWatches() {
    for (Watch& watch : g_watches) {
        if (watch.ref.valid()) {
            if (StillValid(watch.ref, watch.name)) continue;

            // A level change tore the old dvar down. Allow a fresh search, but
            // still cap it so a name that does not exist in this build cannot
            // make us scan the image forever.
            watch.ref = DvarRef{};
            watch.attempts = 0;
            watch.everFound = false;
        }

        if (watch.attempts >= 3) continue;
        ++watch.attempts;
        FindDvarTyped(watch.name, watch.type, watch.ref);
        if (watch.ref.valid()) watch.everFound = true;
    }
}

int64_t WatchValue(const Watch& watch) {
    if (!watch.ref.valid()) return -999999;
    if (watch.type == 1) return static_cast<int64_t>(ReadFloat(watch.ref) * 1000.0f);
    return ReadInt(watch.ref);
}

void LogGameState() {
    const int64_t running = WatchValue(g_watches[0]);
    const char* role = !coop::InMatch() ? "not in co-op" : (coop::IsHost() ? "host" : "guest");
    LogF(L"net: game role=%S sv_running=%lld cl_maxpackets=%lld com_maxfps=%lld r_vsync=%lld cl_packetdup=%lld",
         role, static_cast<long long>(running),
         static_cast<long long>(WatchValue(g_watches[1])),
         static_cast<long long>(WatchValue(g_watches[2])),
         static_cast<long long>(WatchValue(g_watches[3])),
         static_cast<long long>(WatchValue(g_watches[4])));
    LogF(L"net: lag ping max=%lld peak=%lld min=%lld loss=%lld dup=%lld window=%lld",
         static_cast<long long>(WatchValue(g_watches[5])),
         static_cast<long long>(WatchValue(g_watches[6])),
         static_cast<long long>(WatchValue(g_watches[7])),
         static_cast<long long>(WatchValue(g_watches[8])),
         static_cast<long long>(WatchValue(g_watches[9])),
         static_cast<long long>(WatchValue(g_watches[10])));
    LogF(L"net: mission hud_missionFailed=%lld",
         static_cast<long long>(WatchValue(g_watches[11])));
}

void LogSessionState(uint64_t remote) {
    if (!g_stateOriginal || remote == 0) return;
    P2PSessionState state{};
    if (!g_stateOriginal(g_interface, remote, &state)) return;
    LogF(L"net: session active=%u connecting=%u error=%u relay=%u queuedBytes=%d queuedPackets=%d remoteIp=0x%08x port=%u",
         static_cast<unsigned>(state.active), static_cast<unsigned>(state.connecting),
         static_cast<unsigned>(state.error), static_cast<unsigned>(state.relay),
         state.bytesQueued, state.packetsQueued, state.remoteIp,
         static_cast<unsigned>(state.remotePort));
}

bool HookVtable(void* iface) {
    if (!iface) return false;
    auto** vtable = *reinterpret_cast<void***>(iface);
    if (!vtable) return false;

    DWORD oldProtect = 0;
    if (!VirtualProtect(vtable, sizeof(void*) * 8, PAGE_READWRITE, &oldProtect)) return false;

    g_sendOriginal = reinterpret_cast<SendP2PFn>(vtable[0]);
    g_availableOriginal = reinterpret_cast<AvailableP2PFn>(vtable[1]);
    g_readOriginal = reinterpret_cast<ReadP2PFn>(vtable[2]);
    g_stateOriginal = reinterpret_cast<SessionStateFn>(vtable[6]);

    vtable[0] = reinterpret_cast<void*>(&HookedSend);
    vtable[1] = reinterpret_cast<void*>(&HookedAvailable);
    vtable[2] = reinterpret_cast<void*>(&HookedRead);

    DWORD ignored = 0;
    VirtualProtect(vtable, sizeof(void*) * 8, oldProtect, &ignored);
    FlushInstructionCache(GetCurrentProcess(), vtable, sizeof(void*) * 8);
    return true;
}

void Install() {
    if (!g_socketInstalled) InstallSocketHooks();

    if (g_installed.load(std::memory_order_relaxed)) return;

    const ULONGLONG now = GetTickCount64();
    if (now < g_nextInstallTry) return;
    g_nextInstallTry = now + 3000;

    HMODULE steam = GetModuleHandleW(L"steam_api64.dll");
    if (!steam) {
        if (!g_reportedMissing) {
            LogF(L"net: steam_api64.dll is not loaded yet, will keep looking");
            g_reportedMissing = true;
        }
        return;
    }

    using GetNetworkingFn = void* (*)();
    auto getNetworking = reinterpret_cast<GetNetworkingFn>(
        GetProcAddress(steam, "SteamNetworking"));
    if (!getNetworking) {
        if (!g_reportedMissing) {
            LogF(L"net: steam_api64.dll has no SteamNetworking export, diagnostics off");
            g_reportedMissing = true;
        }
        return;
    }

    void* iface = getNetworking();
    if (!iface) {
        if (!g_reportedMissing) {
            LogF(L"net: SteamNetworking returned null, will keep looking");
            g_reportedMissing = true;
        }
        return;
    }

    if (!HookVtable(iface)) {
        LogF(L"net: could not hook the Steam networking vtable");
        return;
    }

    g_interface = iface;
    g_installed.store(true, std::memory_order_relaxed);
    LogF(L"net: steam networking interface %p hooked (send/read/available/session)", iface);
}

}  // namespace

void Tick(const ModSettings& settings) {
    g_enabled.store(settings.networkDebug, std::memory_order_relaxed);
    if (!settings.networkDebug) return;

    if (!g_installed.load(std::memory_order_relaxed) || !g_socketInstalled) {
        Install();
        if (!g_installed.load(std::memory_order_relaxed) && !g_socketInstalled) return;
    }

    const ULONGLONG now = GetTickCount64();
    if (now >= g_nextDvarRefresh) {
        g_nextDvarRefresh = now + 10000;
        RefreshWatches();
    }

    if (now < g_nextSummary) return;
    g_nextSummary = now + 5000;

    const uint64_t sent = g_sentPackets.exchange(0, std::memory_order_relaxed);
    const uint64_t sentBytes = g_sentBytes.exchange(0, std::memory_order_relaxed);
    const uint64_t sendFailures = g_sendFailures.exchange(0, std::memory_order_relaxed);
    const uint64_t received = g_receivedPackets.exchange(0, std::memory_order_relaxed);
    const uint64_t receivedBytes = g_receivedBytes.exchange(0, std::memory_order_relaxed);
    const uint64_t polls = g_availablePolls.exchange(0, std::memory_order_relaxed);
    const uint64_t hits = g_availableHits.exchange(0, std::memory_order_relaxed);
    uint64_t sendTypes[4]{};
    uint64_t sendChannels[8]{};
    uint64_t receiveChannels[8]{};
    for (int i = 0; i < 4; ++i) sendTypes[i] = g_sendTypes[i].exchange(0, std::memory_order_relaxed);
    for (int i = 0; i < 8; ++i) sendChannels[i] = g_sendChannels[i].exchange(0, std::memory_order_relaxed);
    for (int i = 0; i < 8; ++i) receiveChannels[i] = g_receiveChannels[i].exchange(0, std::memory_order_relaxed);
    const uint64_t maxSendGap = g_maxSendGap.exchange(0, std::memory_order_relaxed);
    const uint64_t maxReceiveGap = g_maxReceiveGap.exchange(0, std::memory_order_relaxed);
    const uint64_t remote = g_lastRemote.load(std::memory_order_relaxed);

    const uint64_t lastSend = g_lastSendAt.load(std::memory_order_relaxed);
    const uint64_t lastReceive = g_lastReceiveAt.load(std::memory_order_relaxed);
    const uint64_t sendAge = lastSend == 0 ? 0 : now - lastSend;
    const uint64_t receiveAge = lastReceive == 0 ? 0 : now - lastReceive;

    if (sent == 0 && received == 0 && polls == 0 && remote == 0) {
        LogF(L"net: idle, no P2P traffic seen");
    } else {
        LogF(L"net: 5s sent=%llu pkts/%llu B fail=%llu recv=%llu pkts/%llu B polls=%llu hits=%llu maxGap send=%llums recv=%llums lastSendAge=%llums lastRecvAge=%llums remote=%llu",
             static_cast<unsigned long long>(sent), static_cast<unsigned long long>(sentBytes),
             static_cast<unsigned long long>(sendFailures),
             static_cast<unsigned long long>(received), static_cast<unsigned long long>(receivedBytes),
             static_cast<unsigned long long>(polls), static_cast<unsigned long long>(hits),
             static_cast<unsigned long long>(maxSendGap),
             static_cast<unsigned long long>(maxReceiveGap),
             static_cast<unsigned long long>(sendAge),
             static_cast<unsigned long long>(receiveAge),
             static_cast<unsigned long long>(remote));

        LogF(L"net: send types unreliable=%llu unreliableNoDelay=%llu reliable=%llu reliableBuffered=%llu",
             static_cast<unsigned long long>(sendTypes[0]),
             static_cast<unsigned long long>(sendTypes[1]),
             static_cast<unsigned long long>(sendTypes[2]),
             static_cast<unsigned long long>(sendTypes[3]));

        LogF(L"net: sendChannels=%llu/%llu/%llu/%llu/%llu/%llu/%llu/%llu",
             static_cast<unsigned long long>(sendChannels[0]),
             static_cast<unsigned long long>(sendChannels[1]),
             static_cast<unsigned long long>(sendChannels[2]),
             static_cast<unsigned long long>(sendChannels[3]),
             static_cast<unsigned long long>(sendChannels[4]),
             static_cast<unsigned long long>(sendChannels[5]),
             static_cast<unsigned long long>(sendChannels[6]),
             static_cast<unsigned long long>(sendChannels[7]));

        LogF(L"net: last recv size=%u channel=%u recvChannels=%llu/%llu/%llu/%llu/%llu/%llu/%llu/%llu",
             static_cast<unsigned>(g_lastReceivedSize.load(std::memory_order_relaxed)),
             static_cast<unsigned>(g_lastReceivedChannel.load(std::memory_order_relaxed)),
             static_cast<unsigned long long>(receiveChannels[0]),
             static_cast<unsigned long long>(receiveChannels[1]),
             static_cast<unsigned long long>(receiveChannels[2]),
             static_cast<unsigned long long>(receiveChannels[3]),
             static_cast<unsigned long long>(receiveChannels[4]),
             static_cast<unsigned long long>(receiveChannels[5]),
             static_cast<unsigned long long>(receiveChannels[6]),
             static_cast<unsigned long long>(receiveChannels[7]));

        LogSessionState(remote);
    }

    LogGameState();
    if (g_socketInstalled) LogSocketState(now);
}

}  // namespace netdiag
