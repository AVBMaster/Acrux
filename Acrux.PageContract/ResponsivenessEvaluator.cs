namespace Acrux.PageContract;

/// <summary>
/// Decides whether a page host is keeping up, from nothing but the age of its last
/// heartbeat and whether the shell is waiting on it. A host that holds the pipe open
/// while its own loop is wedged still degrades Healthy → Suspect → Unresponsive,
/// because a wedged loop simply stops beating.
/// </summary>
public static class ResponsivenessEvaluator
{
    /// <summary>Silence that makes a host suspect while the shell is waiting on it.</summary>
    public const int SuspectAfterMs = 750;

    /// <summary>Silence that makes a host unresponsive while the shell is waiting on it.</summary>
    public const int UnresponsiveAfterMs = 3000;

    /// <summary>Silence that makes a rendered page suspect, even without an outstanding request.</summary>
    public const int RenderedSuspectAfterMs = 1500;

    /// <summary>Silence that makes a rendered page unresponsive, even without an outstanding request.</summary>
    public const int RenderedUnresponsiveAfterMs = 5000;

    /// <summary>Silence that makes an initial load with no frame suspect.</summary>
    public const int InitialLoadSuspectAfterMs = 5000;

    /// <summary>Silence that makes an initial load with no frame unresponsive.</summary>
    public const int InitialLoadUnresponsiveAfterMs = 15000;

    /// <summary>
    /// <paramref name="silentMs"/> is the time since the last heartbeat;
    /// <paramref name="awaitingPage"/> is true while the shell has input, a navigation or a
    /// load outstanding. A host nobody is waiting on is reported Healthy even if silent, so a
    /// background tab running a long script cannot steal the front page with a modal.
    /// </summary>
    public static PageResponsiveness Evaluate(long silentMs, bool awaitingPage, bool isDead)
    {
        if (isDead) return PageResponsiveness.Dead;
        if (!awaitingPage) return PageResponsiveness.Healthy;
        if (silentMs >= UnresponsiveAfterMs) return PageResponsiveness.Unresponsive;
        if (silentMs >= SuspectAfterMs) return PageResponsiveness.Suspect;
        return PageResponsiveness.Healthy;
    }

    /// <summary>
    /// Evaluates the foreground page using both request and frame state. A rendered page can
    /// wedge without an outstanding request, so silence alone eventually escalates. Initial
    /// loads get extra time for a single pipeline stage to finish before the first frame.
    /// </summary>
    public static PageResponsiveness Evaluate(long silentMs, bool awaitingPage, bool isDead,
        bool loading, bool hasFrame)
    {
        if (isDead) return PageResponsiveness.Dead;

        if (loading && !hasFrame)
        {
            if (silentMs >= InitialLoadUnresponsiveAfterMs) return PageResponsiveness.Unresponsive;
            if (silentMs >= InitialLoadSuspectAfterMs) return PageResponsiveness.Suspect;
            return PageResponsiveness.Healthy;
        }

        if (hasFrame)
        {
            if (silentMs >= RenderedUnresponsiveAfterMs) return PageResponsiveness.Unresponsive;
            if (silentMs >= RenderedSuspectAfterMs) return PageResponsiveness.Suspect;
            return PageResponsiveness.Healthy;
        }

        if (!awaitingPage) return PageResponsiveness.Healthy;
        if (silentMs >= RenderedUnresponsiveAfterMs) return PageResponsiveness.Unresponsive;
        if (silentMs >= RenderedSuspectAfterMs) return PageResponsiveness.Suspect;
        return PageResponsiveness.Healthy;
    }
}
