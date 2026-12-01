using Acrux.PageContract;

internal static class WatchdogSmoke
{
    public static int Run()
    {
        int passed = 0, failed = 0;
        Check("initial load at 12s stays below Unresponsive",
            ResponsivenessEvaluator.Evaluate(12_000, awaitingPage: true, isDead: false,
                loading: true, hasFrame: false) == PageResponsiveness.Suspect, ref passed, ref failed);
        Check("initial load at 16s is Unresponsive",
            ResponsivenessEvaluator.Evaluate(16_000, awaitingPage: true, isDead: false,
                loading: true, hasFrame: false) == PageResponsiveness.Unresponsive, ref passed, ref failed);
        Check("rendered foreground page at 4s is Suspect but not Unresponsive",
            ResponsivenessEvaluator.Evaluate(4_000, awaitingPage: false, isDead: false,
                loading: false, hasFrame: true) == PageResponsiveness.Suspect, ref passed, ref failed);
        Check("rendered foreground page without a request at 6s is Unresponsive",
            ResponsivenessEvaluator.Evaluate(6_000, awaitingPage: false, isDead: false,
                loading: false, hasFrame: true) == PageResponsiveness.Unresponsive, ref passed, ref failed);
        Check("Dead takes precedence over all state",
            ResponsivenessEvaluator.Evaluate(0, awaitingPage: false, isDead: true,
                loading: true, hasFrame: false) == PageResponsiveness.Dead, ref passed, ref failed);
        Check("rendered page is Suspect at the 1500ms boundary",
            ResponsivenessEvaluator.Evaluate(1_500, awaitingPage: false, isDead: false,
                loading: true, hasFrame: true) == PageResponsiveness.Suspect, ref passed, ref failed);
        Check("initial load remains Suspect immediately before its 15000ms limit",
            ResponsivenessEvaluator.Evaluate(14_999, awaitingPage: false, isDead: false,
                loading: true, hasFrame: false) == PageResponsiveness.Suspect, ref passed, ref failed);
        Check("idle host without a frame or request remains Healthy",
            ResponsivenessEvaluator.Evaluate(20_000, awaitingPage: false, isDead: false,
                loading: false, hasFrame: false) == PageResponsiveness.Healthy, ref passed, ref failed);
        Check("legacy overload keeps its original awaiting thresholds",
            ResponsivenessEvaluator.Evaluate(750, awaitingPage: true, isDead: false) == PageResponsiveness.Suspect
            && ResponsivenessEvaluator.Evaluate(3_000, awaitingPage: true, isDead: false) == PageResponsiveness.Unresponsive,
            ref passed, ref failed);

        Console.WriteLine($"=== Watchdog smoke: {passed} passed, {failed} failed ===");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string name, bool condition, ref int passed, ref int failed)
    {
        Console.WriteLine(condition ? $"  PASS  {name}" : $"  FAIL  {name}");
        if (condition) passed++;
        else failed++;
    }
}
