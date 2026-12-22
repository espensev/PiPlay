using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>What was asked for, and what the Popout shows (spec 10.4).</summary>
[Trait(TestCategories.Key, TestCategories.Logic)]
public class PopoutViewStateTests
{
    private const PopoutPresentation Standard = PopoutPresentation.Standard;
    private const PopoutPresentation Focused = PopoutPresentation.Focused;
    private const int Patience = PopoutViewState.PatienceMs;

    private static PopoutViewState Loaded(PopoutPresentation asked, long now = 0)
    {
        var view = new PopoutViewState(asked);
        view.PageLoaded(videoPage: true, now);
        return view;
    }

    private static PopoutViewState Opened()
    {
        var view = Loaded(Focused);
        view.Report(open: true, 0);
        return view;
    }

    [Fact]
    public void Asking_for_the_Focused_view_shows_nothing_yet()
    {
        var view = Loaded(Standard);
        view.Ask(Focused, 100);
        Assert.Equal((Focused, Standard, PopoutViewProblem.None), (view.Asked, view.Shown, view.Problem));

        view.Report(open: true, 200);
        Assert.Equal((Focused, Focused, PopoutViewProblem.None), (view.Asked, view.Shown, view.Problem));
    }

    [Fact]
    public void It_has_five_seconds_from_when_the_page_has_loaded()
    {
        var view = new PopoutViewState(Focused);
        view.Settle(60_000);
        Assert.Equal(PopoutViewProblem.None, view.Problem);   // a slow page is not a failed view

        view.PageLoaded(videoPage: true, 60_000);
        view.Settle(60_000 + Patience - 1);
        Assert.Equal(PopoutViewProblem.None, view.Problem);
        view.Settle(60_000 + Patience);
        Assert.Equal((Standard, PopoutViewProblem.DoesNotWork, 1), (view.Shown, view.Problem, view.TimesGivenUp));

        view.Settle(60_000 + (3 * Patience));
        Assert.Equal(1, view.TimesGivenUp);   // told once
        Assert.Equal(Focused, view.Asked);    // and still what the next page tries
    }

    [Fact]
    public void Asking_again_is_another_try_with_its_own_time()
    {
        var view = Loaded(Focused);
        view.Settle(Patience);
        view.Ask(Focused, 20_000);
        Assert.True(view.IsWanted);
        view.Settle(20_000 + Patience - 1);
        Assert.Equal(PopoutViewProblem.None, view.Problem);
        view.Settle(20_000 + Patience);
        Assert.Equal(2, view.TimesGivenUp);
    }

    [Fact]
    public void From_one_video_to_the_next_the_shown_view_stays()
    {
        var view = Opened();
        view.PageLoading();
        view.Report(open: false, 1_000);
        view.Settle(30_000);
        Assert.Equal((Focused, false), (view.Shown, view.IsOpen));

        view.PageLoaded(videoPage: true, 40_000);
        Assert.Equal(Focused, view.Shown);
        view.Report(open: true, 41_000);
        Assert.Equal((Focused, PopoutViewProblem.None), (view.Shown, view.Problem));
    }

    [Fact]
    public void A_page_that_does_not_bring_it_back_ends_in_Standard()
    {
        var view = Opened();
        view.PageLoading();
        view.PageLoaded(videoPage: true, 10_000);
        Assert.Equal(Focused, view.Shown);   // so that nothing flickers from one video to the next
        view.Settle(10_000 + Patience);
        Assert.Equal((Standard, PopoutViewProblem.DoesNotWork), (view.Shown, view.Problem));
    }

    [Fact]
    public void A_loss_is_Standard_at_once_and_a_lasting_one_is_told()
    {
        var view = Opened();
        view.Report(open: false, 50_000);   // the bar is back, and that is the Standard view
        Assert.Equal((Standard, PopoutViewProblem.None, true), (view.Shown, view.Problem, view.IsWanted));
        view.Report(open: true, 52_000);
        Assert.Equal((Focused, 0), (view.Shown, view.TimesGivenUp));

        view.Report(open: false, 90_000);
        view.Report(open: false, 93_000);   // saying it again does not start the time again
        view.Settle(90_000 + Patience - 1);
        Assert.Equal(PopoutViewProblem.None, view.Problem);
        view.Settle(90_000 + Patience);
        Assert.Equal((Standard, PopoutViewProblem.DoesNotWork), (view.Shown, view.Problem));
    }

    [Fact]
    public void A_page_without_a_video_player_is_told_at_once_and_the_next_video_tries_again()
    {
        var view = Opened();
        view.PageMoved(videoPage: false, 1_000);
        view.Report(open: false, 1_000);
        Assert.Equal((Standard, PopoutViewProblem.NoVideoPage), (view.Shown, view.Problem));

        view.PageMoved(videoPage: true, 2_000);
        Assert.Equal((Standard, true), (view.Shown, view.IsWanted));
        view.Report(open: true, 2_500);
        Assert.Equal(Focused, view.Shown);
    }

    [Fact]
    public void A_refusal_ends_the_wait()
    {
        var view = Loaded(Focused);
        view.Refuse();
        Assert.Equal((Standard, PopoutViewProblem.DoesNotWork), (view.Shown, view.Problem));

        view.Refuse();
        Assert.Equal(1, view.TimesGivenUp);

        // Nobody waits for it while the next page loads, or in Standard.
        view.PageLoading();
        view.Refuse();
        Assert.True(view.IsWanted);
        view.Ask(Standard, 0);
        view.PageLoaded(videoPage: true, 0);
        view.Refuse();
        Assert.Equal((Standard, PopoutViewProblem.None, 1), (view.Shown, view.Problem, view.TimesGivenUp));
    }

    [Fact]
    public void A_page_that_refuses_after_it_had_said_yes_has_refused()
    {
        var view = Opened();
        view.Refuse();
        Assert.Equal((Standard, false, PopoutViewProblem.DoesNotWork), (view.Shown, view.IsOpen, view.Problem));
    }

    [Fact]
    public void The_buttons_belong_in_the_page_only_while_it_opens_them_or_until_the_next_one_comes()
    {
        var view = new PopoutViewState(Focused);
        Assert.False(view.BelongsInPage);   // the first page has not loaded
        view.PageLoaded(videoPage: true, 0);
        Assert.True(view.BelongsInPage);
        view.Report(open: true, 0);
        view.PageLoading();
        Assert.True(view.BelongsInPage);    // or the page before would jump back to its own layout
        view.PageLost();
        Assert.False(view.BelongsInPage);

        view = Opened();
        view.Report(open: false, 0);
        Assert.True(view.BelongsInPage);    // it may bring them back
        view.PageLoading();
        Assert.False(view.BelongsInPage);
        view.PageLoaded(videoPage: true, 0);
        view.Refuse();
        Assert.False(view.BelongsInPage);
        view.Ask(Standard, 0);
        Assert.False(view.BelongsInPage);
    }

    [Fact]
    public void Standard_is_there_at_once_in_every_state()
    {
        var waiting = Loaded(Focused);
        var failed = Loaded(Focused);
        failed.Refuse();
        var loading = Opened();
        loading.PageLoading();
        foreach (var view in new[] { waiting, failed, loading, Opened() })
        {
            view.Ask(Standard, 0);
            view.Settle(100_000);
            Assert.Equal((Standard, Standard, PopoutViewProblem.None, false), (view.Asked, view.Shown, view.Problem, view.IsOpen));
        }
    }

    [Fact]
    public void A_page_that_is_lost_shows_no_Focused_view_and_the_next_one_tries_again()
    {
        var view = Opened();
        view.PageLost();
        Assert.Equal((Standard, PopoutViewProblem.None), (view.Shown, view.Problem));   // told in the page's own words
        view.Settle(100_000);
        Assert.Equal(0, view.TimesGivenUp);

        view.PageLoaded(videoPage: true, 100_000);
        view.Report(open: true, 100_100);
        Assert.Equal(Focused, view.Shown);
    }
}
