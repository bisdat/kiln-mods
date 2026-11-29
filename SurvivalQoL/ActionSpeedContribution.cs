// SPDX-License-Identifier: MIT
namespace Bisdat.SurvivalQoL;

/// <summary>One mod-owned category, reconciled only on the authoritative tick.</summary>
internal sealed class ActionSpeedContribution(string category)
{
    private double _applied = 1;
    private int? _configured;
    private string? _restriction;

    public void Sync(int configured, string? missing, double ceiling,
        Action<double> set, Action clear, Action<string> info, Action<string> warn)
    {
        int bounded = Math.Clamp(configured, 1, 10);
        double desired = missing is null ? Math.Min(bounded, ceiling) : 1;
        string? restriction = missing ?? (bounded > ceiling
            ? "combat.melee_sampling unavailable; limiting Survival QoL to 2x" : null);

        // Clear even when capabilities disappear: remove only our managed default.
        // Never mark an unsuccessful API call as applied.
        if (desired != _applied)
        {
            if (desired > 1) set(desired);
            else clear();
        }
        bool changed = _configured != configured || _restriction != restriction || _applied != desired;
        if (changed)
        {
            string message = $"Action speed {category}: configured {configured}x, Survival QoL contribution {desired}x";
            if (_applied > 1 && desired == 1) message += " (cleared)";
            if (_restriction is not null && restriction is null) message += "; capability recovered";
            if (restriction is not null) warn(message + "; " + restriction);
            else info(message + ".");
        }
        _applied = desired;
        _configured = configured;
        _restriction = restriction;
    }
}
