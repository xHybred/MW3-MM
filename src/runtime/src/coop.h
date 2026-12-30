#pragma once

struct ModSettings;

// Online co-op runs the whole match on both PCs from the same player input, so
// anything that differs between them splits the match for good.
namespace coop {

bool Install();
void Update(const ModSettings& settings);

// Settings that change where bullets go have to stay at the game's own values
// while this is true: the other PC cannot see them.
bool InMatch();
bool IsHost();

}  // namespace coop
