namespace KMHPatch.Features
{
    // Backed by last-known-good KmhDashboardState so a hello that omits the field can't wipe capabilities.
    internal static class KmhFeatures
    {
        public static void SetDisabled(string csv) => UI.KmhDashboardState.ApplyDisabled(csv, present: csv != null);

        public static bool IsEnabled(string feature) => UI.KmhDashboardState.IsEnabled(feature);
    }
}
