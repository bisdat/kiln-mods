namespace Bisdat.SurvivorWarehouseDiagnostic;

internal static class PrimarySurvivor
{
    internal static bool Eligible(bool rescued, Guid? home, uint workshop, bool assistant, string? template) =>
        rescued && home.HasValue && home.Value != Guid.Empty && workshop != 0 && !assistant &&
        !string.IsNullOrWhiteSpace(template) &&
        !template.Equals("NPC_Workshop_Barber01", StringComparison.OrdinalIgnoreCase);
}
