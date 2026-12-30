#include "flinch.h"

#include "dvar.h"
#include "log.h"

namespace flinch {
namespace {

ScaledDvar g_scale;
ScaledDvar g_min;
ScaledDvar g_max;
ScaledDvar g_random;
bool g_resolved = false;

void Scale(float strength) {
    g_scale.Apply(strength, L"bg_viewKickScale");
    g_min.Apply(strength, L"bg_viewKickMin");
    g_max.Apply(strength, L"bg_viewKickMax");
    g_random.Apply(strength, L"bg_viewKickRandom");
}

}  // namespace

bool Resolve() {
    if (!FindDvar("bg_viewKickScale", g_scale.ref)) return false;
    if (!FindDvar("bg_viewKickMin", g_min.ref)) return false;
    if (!FindDvar("bg_viewKickMax", g_max.ref)) return false;
    if (!FindDvar("bg_viewKickRandom", g_random.ref)) return false;

    g_scale.Capture();
    g_min.Capture();
    g_max.Capture();
    g_random.Capture();
    g_resolved = true;

    LogF(L"flinch: %.2f scale, %.1f..%.1f deg, %.2f random", g_scale.vanilla, g_min.vanilla,
         g_max.vanilla, g_random.vanilla);
    return true;
}

bool Valid() {
    if (!g_resolved) return false;

    // A level change can rebuild the dvar table under us.
    if (!StillValid(g_scale.ref, "bg_viewKickScale") || !StillValid(g_min.ref, "bg_viewKickMin") ||
        !StillValid(g_max.ref, "bg_viewKickMax") || !StillValid(g_random.ref, "bg_viewKickRandom")) {
        g_resolved = false;
        g_scale.ref = DvarRef{};
        g_min.ref = DvarRef{};
        g_max.ref = DvarRef{};
        g_random.ref = DvarRef{};
        return false;
    }
    return true;
}

void Apply(const ModSettings& settings) {
    if (Valid()) Scale(settings.flinchStrength);
}

void Restore() {
    if (Valid()) Scale(1.0f);
}

}  // namespace flinch
