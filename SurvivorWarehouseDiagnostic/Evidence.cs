namespace Bisdat.SurvivorWarehouseDiagnostic;

internal readonly record struct CraftKey(uint Operator, uint Station, uint Recipe, ulong Step);

internal readonly record struct Readiness(bool PreObserver, bool PostObserver, bool? Running,
    bool? Intercept, bool? CraftHook, bool PreCapability, bool PostCapability)
{
    public bool Ready => PreObserver && PostObserver && Running == true && Intercept == true &&
        CraftHook == true && PreCapability && PostCapability;
}

internal sealed class Coverage(Readiness start, ulong startStep)
{
    private ulong last = startStep;
    public int Samples { get; private set; }
    private bool intact = start.Ready && startStep != 0;
    public void Sample(ulong step, Readiness state)
    {
        intact &= step == last + 1 && state.Ready;
        last = step;
        Samples++;
    }

    public bool Through(ulong step, Readiness end) => intact && Samples > 0 && last == step && end.Ready;
}

internal sealed class Evidence
{
    public int Requests, Cancelled, Successes, Failures, OtherStationEvents;

    private readonly Dictionary<CraftKey, long> remaining = new();
    public int UnpairedResults { get; private set; }
    public int UnconfirmedIdentity { get; private set; }

    public static string Identity(uint initial, uint? rosterEntity, uint station, uint? originalGeneration,
        uint? currentGeneration, bool templateMatches)
    {
        if (rosterEntity is null or 0) return "missing-server-entity";
        if (initial != rosterEntity) return "entity-replaced";
        if (station != initial) return "different-station";
        if (originalGeneration == null || currentGeneration == null) return "generation-unverified";
        if (originalGeneration != currentGeneration) return "entity-replaced";
        return templateMatches ? "match" : "template-unconfirmed";
    }

    public bool Accept(string identity)
    {
        if (identity == "match") return true;
        if (identity == "different-station") OtherStationEvents++;
        else UnconfirmedIdentity++;
        return false;
    }

    public void Request(CraftKey key, int amount, bool cancelled)
    {
        Requests++;
        if (cancelled) Cancelled++;
        else if (amount > 0) remaining[key] = remaining.GetValueOrDefault(key) + amount;
    }

    public string Result(CraftKey key, bool success)
    {
        if (success) Successes++; else Failures++;
        if (remaining.TryGetValue(key, out long units))
        {
            if (units == 1) remaining.Remove(key);
            else remaining[key] = units - 1;
            return "same-step-request";
        }
        UnpairedResults++;
        return "without-observed-matching-request";
    }

    public string Outcome(bool testerSawDisabled, bool requestObserver, bool resultObserver)
    {
        if (Successes > 0 && Failures > 0) return "mixed-authoritative-results";
        if (Failures > 0) return "server-rejection";
        if (Successes > 0) return "successful-craft";
        if (!requestObserver || !resultObserver)
            return testerSawDisabled ? "ui-blocked (tester observation), event-coverage-incomplete" : "event-coverage-incomplete";
        if (Requests > 0 && Cancelled == Requests) return "request-cancelled-by-other-handler";
        if (Requests > 0) return "request-without-authoritative-result";
        if (UnconfirmedIdentity > 0) return "selected-identity-unconfirmed";
        if (OtherStationEvents > 0) return "different-station-events, selected-station-unconfirmed";
        return testerSawDisabled ? "ui-blocked (tester observation), absent-events" : "absent-events";
    }

    public string Summary(bool blocked, bool continuous) => Outcome(blocked, continuous, continuous) switch
    {
        "successful-craft" => "The server confirmed the craft.",
        "server-rejection" => "The server rejected the craft.",
        "mixed-authoritative-results" => "The server accepted some crafts and rejected others.",
        "event-coverage-incomplete" => "Observation was incomplete. The craft outcome is unknown.",
        "ui-blocked (tester observation), event-coverage-incomplete" => "You reported Craft was disabled. Server observation was incomplete.",
        "request-cancelled-by-other-handler" => "Another handler cancelled the craft request.",
        "request-without-authoritative-result" => "The server saw a craft request. Its result is unknown.",
        "selected-identity-unconfirmed" => "The server could not confirm the survivor’s identity during the craft.",
        "different-station-events, selected-station-unconfirmed" => "The server observed crafting at another station only.",
        "ui-blocked (tester observation), absent-events" => "You reported Craft was disabled. No craft event was observed.",
        _ => "No craft event was observed for this survivor."
    };
}
