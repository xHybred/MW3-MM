#pragma once

struct ModSettings;

namespace netdiag {

// Logs the game's Steam P2P and Winsock traffic every 5 seconds while
// [Debug] Network=1. Nothing is hooked before that. Diagnostic only: it never
// changes a packet or a return value.
void Tick(const ModSettings& settings);

}  // namespace netdiag
