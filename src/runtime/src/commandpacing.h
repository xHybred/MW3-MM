#pragma once

#include <cstdint>
#include <cstring>

// The game makes one user command per rendered frame, also while a co-op client
// waits for the host and game time stands still. The host refers to a client's
// commands by their slot in a 128-entry ring, so a client that makes them too
// fast overwrites a slot before the host's reference to it is executed. The two
// PCs then run different input and the match splits. Folding the newest command
// into the previous one keeps the rate near what 60 FPS produces.
//
// No game access in here, so it can be tested without the game.
namespace commandpacing {

constexpr int kCommandSize = 64;
constexpr int kRingMask = 127;
// One frame at 60 FPS, rounded up: commands there are 16 or 17 ms apart.
constexpr int kMaxCommandMs = 17;

// Buttons that describe a state (stance, aiming and similar). The newest value
// counts. Every other button is a press that must not get lost.
constexpr uint32_t kStateButtons = 0x300u | 0x800u | 0x1000u | 0x100000u | 0x400000u | 0x1000000u;

template <typename T>
inline T Read(const uint8_t* command, int offset) {
    T value;
    std::memcpy(&value, command + offset, sizeof(value));
    return value;
}

// Pitch and yaw collected from mouse movement since the previous command, used
// for missiles and turrets.
inline int8_t AddMove(uint8_t a, uint8_t b) {
    const int sum = static_cast<int8_t>(a) + static_cast<int8_t>(b);
    return static_cast<int8_t>(sum > 127 ? 127 : (sum < -127 ? -127 : sum));
}

inline void Merge(uint8_t* previous, const uint8_t* newest) {
    const uint32_t buttons =
        Read<uint32_t>(newest, 4) | (Read<uint32_t>(previous, 4) & ~kStateButtons);
    const int8_t pitch = AddMove(previous[0x20], newest[0x20]);
    const int8_t yaw = AddMove(previous[0x21], newest[0x21]);

    // The melee lunge values only come with the command that carries the press.
    uint8_t melee[3];
    const bool newestHasMelee = (newest[0x38] | newest[0x39] | newest[0x3A]) != 0;
    std::memcpy(melee, (newestHasMelee ? newest : previous) + 0x38, sizeof(melee));

    std::memcpy(previous, newest, kCommandSize);
    std::memcpy(previous + 4, &buttons, sizeof(buttons));
    std::memcpy(previous + 0x20, &pitch, 1);
    std::memcpy(previous + 0x21, &yaw, 1);
    std::memcpy(previous + 0x38, melee, sizeof(melee));
}

// `number` is the newest command, `lastSent` the newest one that has already
// been put in a packet. Returns the command number to continue from.
inline int Pace(uint8_t* ring, int number, int lastSent) {
    if (number < 3 || number - 1 <= lastSent) return number;

    uint8_t* newest = ring + (number & kRingMask) * kCommandSize;
    uint8_t* previous = ring + ((number - 1) & kRingMask) * kCommandSize;
    const uint8_t* older = ring + ((number - 2) & kRingMask) * kCommandSize;

    const int newestTime = Read<int>(newest, 0);
    const int previousTime = Read<int>(previous, 0);
    const int olderTime = Read<int>(older, 0);

    // Time only runs backwards when a level has started over.
    if (previousTime < olderTime || newestTime < previousTime) return number;
    if (newestTime - olderTime > kMaxCommandMs) return number;

    Merge(previous, newest);
    return number - 1;
}

}  // namespace commandpacing
