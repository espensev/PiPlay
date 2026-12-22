namespace PiPlay.Services;

/// <summary>Why the Popout does not show the view that was asked for.</summary>
internal enum PopoutViewProblem
{
    None,
    /// <summary>The page in the Popout is not one that has a Focused view.</summary>
    NoVideoPage,
    /// <summary>The page has a video, and the Focused view did not open on it or went away again.</summary>
    DoesNotWork,
}

/// <summary>
/// The Popout's view as two facts: what was asked for, and what is shown (spec 10.4). YouTube's page decides
/// whether the Focused view opens, so asking for it proves nothing. Everything that names the view follows
/// <see cref="Shown"/>, which changes when the page has answered or has had its time; <see cref="Asked"/>
/// only says what the next page tries.
/// </summary>
internal sealed class PopoutViewState(PopoutPresentation asked)
{
    /// <summary>How long a loaded page may take to open the Focused view, or to bring it back.</summary>
    internal const int PatienceMs = 5_000;

    private bool _videoPage;
    private long _waitingSince;

    internal PopoutPresentation Asked { get; private set; } = asked;
    internal PopoutPresentation Shown { get; private set; } = PopoutPresentation.Standard;
    internal PopoutViewProblem Problem { get; private set; }

    /// <summary>How often it was given up, so that a second time in a row is told as well.</summary>
    internal int TimesGivenUp { get; private set; }

    internal bool IsPageLoading { get; private set; } = true;

    /// <summary>The Focused view is there and works.</summary>
    internal bool IsOpen { get; private set; }

    /// <summary>The Focused view was asked for, and this page has not failed to open it.</summary>
    internal bool IsWanted => Asked == PopoutPresentation.Focused && Problem == PopoutViewProblem.None;

    /// <summary>
    /// The Focused controls belong in the page: it opens them now, or it keeps them until the next page takes
    /// its place. At any other time they must go.
    /// </summary>
    internal bool BelongsInPage => IsWanted && (!IsPageLoading || Shown == PopoutPresentation.Focused);

    /// <summary>Someone, or a profile, asks for this view. Asking for Focused again is another try.</summary>
    internal void Ask(PopoutPresentation view, long now)
    {
        Asked = view;
        if (view == PopoutPresentation.Focused)
        {
            TryAgain(now);
            return;
        }
        IsOpen = false;
        Problem = PopoutViewProblem.None;
        Shown = PopoutPresentation.Standard;
    }

    /// <summary>
    /// Another page loads, which takes the Focused view away for a moment. What is shown stays what it was
    /// until that page has answered, so nothing flickers from one video to the next.
    /// </summary>
    internal void PageLoading()
    {
        IsPageLoading = true;
        IsOpen = false;
        Problem = PopoutViewProblem.None;
    }

    internal void PageLoaded(bool videoPage, long now)
    {
        IsPageLoading = false;
        _videoPage = videoPage;
        TryAgain(now);
    }

    /// <summary>YouTube went to another page inside the loaded one. An open Focused view may well survive that.</summary>
    internal void PageMoved(bool videoPage, long now)
    {
        if (IsPageLoading) return;
        _videoPage = videoPage;
        if (!IsOpen) TryAgain(now);
    }

    /// <summary>The page did not load, or is gone. That is told in its own words; the next page tries again.</summary>
    internal void PageLost()
    {
        PageLoading();
        Shown = PopoutPresentation.Standard;
    }

    /// <summary>
    /// The page says that its Focused controls are there, or gone. Without them the bar is back, and that is
    /// Standard at once. The page still has its time to bring them back.
    /// </summary>
    internal void Report(bool open, long now)
    {
        if (IsOpen && !open)
        {
            _waitingSince = now;
            Shown = PopoutPresentation.Standard;
        }
        IsOpen = open;
        Settle(now);
    }

    /// <summary>This page cannot open it, however long one waits.</summary>
    internal void Refuse()
    {
        if (!IsWanted || IsPageLoading) return;
        IsOpen = false;
        GiveUp(PopoutViewProblem.DoesNotWork);
    }

    /// <summary>Time has passed.</summary>
    internal void Settle(long now)
    {
        if (!IsWanted) return;
        if (IsOpen) Shown = PopoutPresentation.Focused;
        else if (IsPageLoading) return;
        else if (!_videoPage) GiveUp(PopoutViewProblem.NoVideoPage);
        else if (now - _waitingSince >= PatienceMs) GiveUp(PopoutViewProblem.DoesNotWork);
    }

    private void TryAgain(long now)
    {
        _waitingSince = now;
        Problem = PopoutViewProblem.None;
        Settle(now);
    }

    private void GiveUp(PopoutViewProblem problem)
    {
        Problem = problem;
        Shown = PopoutPresentation.Standard;
        TimesGivenUp++;
    }
}
