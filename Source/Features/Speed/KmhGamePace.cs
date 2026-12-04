namespace KMHPatch.Features.Speed
{
    // A retry counted in game ticks polls a server that counts real time; fourth speed must not make it poll faster than third.
    internal static class KmhGamePace
    {
        // RimWorld's third speed: 60 ticks a second, six times over.
        internal const float ThirdSpeedTicksPerSecond = 360f;

        internal static float ThirdSpeedSeconds(int ticks) => ticks / ThirdSpeedTicksPerSecond;

        internal static bool Due(int ticksSince, float realSecondsSince, int ticks)
            => ticksSince >= ticks && realSecondsSince >= ThirdSpeedSeconds(ticks);
    }
}
